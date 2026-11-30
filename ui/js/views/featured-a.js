// Featured add-on pages: Multiverse-Core, EssentialsX, LuckPerms, WorldGuard.
import { api } from "../api.js";
import { errToast, toast, sound, copy } from "../util.js";
import { confirmBox, promptBox } from "../components.js";
import { LIB, run, runAll, cfgGet, cfgDir, cfgSet, q, isName, isPlayer, running, playerNames, worldNames } from "./featured-lib.js";

const { ref, reactive, computed, onMounted, watch } = Vue;
const wait = ms => new Promise(r => setTimeout(r, ms));
const bool = v => v === true || v === "true";

// ====================================================================== Multiverse-Core

const ENV_ICON = { normal: "grass_block", nether: "netherrack", the_end: "end_stone", custom: "command_block" };
const SPAWN_CATS = [["monster", "Monsters"], ["animal", "Animals"], ["water_animal", "Fish & squid"], ["water_ambient", "Small fish"], ["ambient", "Bats"], ["axolotl", "Axolotls"]];

export const MultiversePage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const worlds = ref([]);
    const loading = ref(true);
    const out = ref("");
    const editing = ref(null);
    const creating = ref(null);
    const importing = ref(null);
    const busy = ref(false);
    const file = computed(() => props.base + "/worlds.yml");
    async function load() {
      loading.value = true;
      try {
        const r = await cfgGet(props.s, file.value);
        worlds.value = Object.entries(r.values || {}).map(([key, w]) => ({ key, name: w?.["read-only"]?.["legacy-world-name"] || key.replace(/^minecraft:/, ""), w: w || {} }));
      } catch (e) { errToast(e); }
      finally { loading.value = false; }
    }
    onMounted(load);
    const names = () => worlds.value.map(w => [w.name, w.w.alias ? `${w.w.alias} (${w.name})` : w.name]);
    const worldFields = w => [
      { h: "Basics" },
      { k: [w.key, "alias"], n: "Display name", t: "text", ph: "Shown instead of " + w.name },
      { k: [w.key, "gamemode"], n: "Game mode", t: "select", o: [["survival", "Survival"], ["creative", "Creative"], ["adventure", "Adventure"], ["spectator", "Spectator"]] },
      { k: [w.key, "difficulty"], n: "Difficulty", t: "select", o: [["peaceful", "Peaceful"], ["easy", "Easy"], ["normal", "Normal"], ["hard", "Hard"]] },
      { k: [w.key, "pvp"], n: "PvP", d: "Players can hurt each other.", t: "bool" },
      { k: [w.key, "allow-flight"], n: "Flying allowed", t: "bool" },
      { k: [w.key, "hunger"], n: "Hunger", t: "bool" },
      { k: [w.key, "auto-heal"], n: "Health comes back by itself", t: "bool" },
      { k: [w.key, "allow-weather"], n: "Weather (rain and storms)", t: "bool" },
      { k: [w.key, "player-limit"], n: "Player limit", d: "-1 = no limit", t: "num", min: -1 },
      { k: [w.key, "hidden"], n: "Hidden from the world list", t: "bool" },
      { h: "Spawning & respawning" },
      { k: [w.key, "spawn-location", "x"], n: "Spawn X", t: "num" },
      { k: [w.key, "spawn-location", "y"], n: "Spawn Y", t: "num" },
      { k: [w.key, "spawn-location", "z"], n: "Spawn Z", t: "num" },
      { k: [w.key, "respawn-world"], n: "Respawn in", d: "Where players go after dying here.", t: "select", o: () => [["", "This world"], ...names()] },
      { k: [w.key, "bed-respawn"], n: "Respawn at beds", t: "bool" },
      { k: [w.key, "anchor-respawn"], n: "Respawn at respawn anchors", t: "bool" },
      ...SPAWN_CATS.map(([c, n]) => ({ k: [w.key, "spawning", c, "spawn"], n: n + " spawn", t: "bool", def: true })),
      { h: "More" },
      { k: [w.key, "scale"], n: "Distance scale", d: "How far one block here counts in other worlds (the Nether uses 8).", t: "num", step: 0.1 },
      { k: [w.key, "portal-form"], n: "Portals that can be made", t: "select", o: [["all", "All"], ["nether", "Nether portals"], ["end", "End portals"], ["none", "None"]] },
      { k: [w.key, "auto-load"], n: "Load when the server starts", t: "bool" },
      { k: [w.key, "keep-spawn-in-memory"], n: "Keep the spawn area loaded", t: "bool" },
      { k: [w.key, "allow-advancement-grant"], n: "Advancements", t: "bool" },
    ];
    async function cmd(c, title) {
      busy.value = true;
      try { out.value = await run(props.s, c); await load(); return out.value; }
      catch (e) { errToast(e); return ""; }
      finally { busy.value = false; }
    }
    async function create() {
      const c = creating.value;
      if (!isName(c.name)) { errToast(new Error("Use letters, numbers, - and _ only."), "Pick another name"); return; }
      let line = `mv create ${c.name} ${c.env}`;
      if (c.seed.trim()) line += " --seed " + q(c.seed.trim());
      if (c.type !== "normal") line += " --world-type " + c.type;
      if (!c.structures) line += " --no-structures";
      if (c.generator.trim()) line += " --generator " + q(c.generator.trim());
      creating.value = null;
      toast("Making the world...", "This can take a few seconds.", "info", "world", 3000);
      const r = await cmd(line);
      if (/created/i.test(r)) { sound.success(); toast("World made!", c.name); }
    }
    async function doImport() {
      const c = importing.value;
      if (!c.name.trim()) return;
      importing.value = null;
      await cmd(`mv import ${q(c.name.trim())} ${c.env}`);
    }
    async function del(w) {
      if (!await confirmBox({ title: `Delete the world "${w.name}"?`, text: "Its folder and everything built in it are deleted for good. Players in it are moved out first.", ok: "Delete world", danger: true })) return;
      busy.value = true;
      try {
        const r = await run(props.s, `mv delete ${w.name} --remove-players`);
        const code = r.match(/mv confirm (\d+)/i)?.[1];
        out.value = code ? await run(props.s, `mv confirm ${code}`) : r;
        await wait(1500);
        await load();
      } catch (e) { errToast(e); }
      finally { busy.value = false; }
    }
    async function tp(w) {
      const p = await promptBox({ title: "Send a player to " + w.name, label: "Player name", ok: "Teleport" });
      if (p && isPlayer(p)) cmd(`mv tp ${p} ${w.name}`);
    }
    async function clone(w) {
      const n = await promptBox({ title: "Copy " + w.name, label: "Name of the copy", ok: "Copy" });
      if (n && isName(n)) cmd(`mv clone ${w.name} ${n}`);
    }
    const env = w => (w.w["read-only"]?.environment || "normal").toLowerCase();
    return { worlds, loading, out, editing, creating, importing, busy, file, load, worldFields, create, doImport, del, tp, clone, cmd, env, ENV_ICON, copy, running,
      globalFields: [
        { h: "Worlds" },
        { k: "world.enforce-gamemode", n: "Use each world's game mode", d: "Players switch to a world's game mode when they go there.", t: "bool" },
        { k: "world.enforce-flight", n: "Use each world's flying rule", t: "bool" },
        { k: "world.enforce-access", n: "Need permission to enter worlds", d: "Players need multiverse.access.<world> to go to a world.", t: "bool" },
        { k: "world.auto-import-default-worlds", n: "Add the server's own worlds by itself", t: "bool" },
        { k: "world.auto-purge-entities", n: "Remove mobs a world doesn't allow", t: "bool" },
        { h: "First join & respawning" },
        { k: "spawn.first-spawn-override", n: "New players start in a chosen world", t: "bool" },
        { k: "spawn.first-spawn-location", n: "New players' world", t: "select", o: () => [["", "(the main world)"], ...names()] },
        { k: "spawn.enable-join-destination", n: "Send players somewhere every time they join", t: "bool" },
        { k: "spawn.join-destination", n: "Where they go when they join", t: "select", o: () => [["", "(nowhere)"], ...names()] },
        { k: "spawn.default-respawn-within-same-world", n: "Respawn in the same world", t: "bool" },
        { k: "spawn.enforce-respawn-at-world-spawn", n: "Always respawn at the world's spawn", t: "bool" },
        { h: "Chat, portals & teleports" },
        { k: "messaging.enable-chat-prefix", n: "Show the world's name in chat", t: "bool" },
        { k: "messaging.chat-prefix-format", n: "Chat format", t: "text" },
        { k: "teleport.teleport-intercept", n: "Check permissions for every teleport", t: "bool" },
        { k: "portal.use-custom-portal-search", n: "Custom portal search", t: "bool" },
        { k: "portal.custom-portal-search-radius", n: "Portal search distance", t: "num", u: "blocks" },
        { k: "command.confirm-timeout", n: "Time to confirm risky commands", t: "num", u: "s" },
      ] };
  },
  template: `
  <div class="col gap16">
    <f-need-run :s="s" what="make, load and delete worlds (settings can be changed any time)"></f-need-run>
    <div class="card">
      <div class="card-title"><ico n="world"></ico><h3>Worlds</h3>
        <button class="btn sm ghost" :disabled="!running(s) || busy" @click="importing = { name: '', env: 'normal' }"><ico n="download"></ico> Add a world folder</button>
        <button class="btn sm primary" :disabled="!running(s) || busy" @click="creating = { name: '', env: 'normal', type: 'normal', seed: '', structures: true, generator: '' }"><ico n="plus"></ico> New world</button></div>
      <div v-if="loading" class="center" style="padding:20px"><spinner></spinner></div>
      <div v-else-if="!worlds.length" class="muted center" style="padding:16px">No worlds yet. Start the server once and Multiverse adds the server's worlds.</div>
      <div class="fgrid2">
        <div class="frow" v-for="w in worlds" :key="w.key">
          <item-icon :id="ENV_ICON[env(w)] || 'grass_block'" :size="36"></item-icon>
          <div class="grow" style="min-width:0">
            <div class="row gap6"><b class="ellipsis">{{ w.w.alias || w.name }}</b><span class="badge" v-if="w.w.alias">{{ w.name }}</span></div>
            <div class="tiny muted">{{ env(w).replace('_', ' ') }} · {{ w.w.gamemode }} · {{ w.w.difficulty }} · PvP {{ w.w.pvp ? 'on' : 'off' }}<span v-if="w.w['player-limit'] > -1"> · max {{ w.w['player-limit'] }}</span></div>
            <div class="tiny faint" v-if="w.w['read-only']?.seed">Seed <button class="linkbtn tiny" @click="copy(String(w.w['read-only'].seed), 'Seed copied')">{{ w.w['read-only'].seed }}</button></div>
          </div>
          <button class="btn sm" @click="editing = w"><ico n="edit"></ico> Edit</button>
          <div class="fmenu">
            <button class="btn sm ghost icon" title="More"><ico n="dots"></ico></button>
            <div class="fmenu-list">
              <button :disabled="!running(s)" @click="tp(w)"><ico n="send"></ico> Send a player here</button>
              <button :disabled="!running(s)" @click="cmd('mv load ' + w.name)"><ico n="play"></ico> Load</button>
              <button :disabled="!running(s)" @click="cmd('mv unload ' + w.name + ' --remove-players')"><ico n="stop"></ico> Unload</button>
              <button :disabled="!running(s)" @click="clone(w)"><ico n="copy"></ico> Make a copy</button>
              <button :disabled="!running(s)" class="bad" @click="del(w)"><ico n="trash"></ico> Delete world</button>
            </div>
          </div>
        </div>
      </div>
      <f-out :text="out" @close="out=''"></f-out>
    </div>
    <f-settings :s="s" :file="base + '/config.yml'" :fields="globalFields" title="Multiverse settings" icon="gear" reload="mv reload" :open="false"></f-settings>

    <modal v-if="editing" :title="'World: ' + (editing.w.alias || editing.name)" icon="world" wide @close="editing=null">
      <f-settings :s="s" :file="file" :fields="worldFields(editing)" :title="editing.name + ' settings'" icon="sliders" reload="mv reload" @saved="load"></f-settings>
    </modal>
    <modal v-if="creating" title="New world" icon="world" @close="creating=null">
      <div class="col gap16">
        <div class="field"><label>Name</label><input class="input" v-model="creating.name" placeholder="e.g. creative" @keydown.enter="create"><div class="hint">Letters, numbers, - and _ (it's also the folder name).</div></div>
        <div class="field"><label>Kind of world</label><div class="seg"><button v-for="e in [['normal','Overworld'],['nether','Nether'],['the_end','The End']]" :key="e[0]" :class="{on: creating.env===e[0]}" @click="creating.env=e[0]">{{ e[1] }}</button></div></div>
        <div class="field" v-if="creating.env==='normal'"><label>Terrain</label><select class="select" v-model="creating.type"><option value="normal">Normal</option><option value="flat">Flat</option><option value="large_biomes">Large biomes</option><option value="amplified">Amplified (huge mountains)</option></select></div>
        <div class="field"><label>Seed <span class="faint">(optional)</span></label><input class="input" v-model="creating.seed" placeholder="Random"></div>
        <label class="row"><toggle v-model="creating.structures"></toggle><b>Villages, temples and other structures</b></label>
        <div class="field"><label>World generator <span class="faint">(optional, from another plugin)</span></label><input class="input sm" v-model="creating.generator" placeholder="e.g. VoidGen"></div>
      </div>
      <template #foot><button class="btn ghost" @click="creating=null">Cancel</button><button class="btn primary" :disabled="!creating.name" @click="create"><ico n="plus"></ico> Make world</button></template>
    </modal>
    <modal v-if="importing" title="Add a world folder" icon="download" @close="importing=null">
      <div class="col gap16">
        <div class="hint">Put the world's folder inside the server folder first (Files tab), then type its folder name here.</div>
        <div class="field"><label>Folder name</label><input class="input" v-model="importing.name" placeholder="e.g. my_old_world"></div>
        <div class="field"><label>Kind of world</label><div class="seg"><button v-for="e in [['normal','Overworld'],['nether','Nether'],['the_end','The End']]" :key="e[0]" :class="{on: importing.env===e[0]}" @click="importing.env=e[0]">{{ e[1] }}</button></div></div>
      </div>
      <template #foot><button class="btn ghost" @click="importing=null">Cancel</button><button class="btn primary" :disabled="!importing.name" @click="doImport">Add world</button></template>
    </modal>
  </div>`,
};

// ====================================================================== EssentialsX

const COLORS = [["none", "No color"], ["0", "Black"], ["1", "Dark blue"], ["2", "Dark green"], ["3", "Dark aqua"], ["4", "Dark red"], ["5", "Purple"], ["6", "Gold"], ["7", "Gray"], ["8", "Dark gray"], ["9", "Blue"], ["a", "Green"], ["b", "Aqua"], ["c", "Red"], ["d", "Pink"], ["e", "Yellow"], ["f", "White"]];

export const EssentialsPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const tab = ref("settings");
    const kits = ref({});
    const warps = ref([]);
    const worlds = ref([]);
    const players = ref([]);
    const out = ref("");
    const kit = ref(null);
    const warp = ref(null);
    const money = reactive({ player: "", amount: 100 });
    const texts = reactive({ motd: null, rules: null, which: "motd", saving: false });
    const kitsFile = computed(() => props.base + "/kits.yml");
    async function loadKits() { try { kits.value = (await cfgGet(props.s, kitsFile.value)).values?.kits || {}; } catch (e) { errToast(e); } }
    async function loadWarps() {
      try { warps.value = ((await cfgDir(props.s, props.base + "/warps", ".yml")).files || []).map(f => ({ file: f.name, name: f.values.name || f.name.replace(/\.yml$/i, ""), v: f.values })); }
      catch (e) { errToast(e); }
    }
    async function loadText(which) {
      try { const r = await api.get(`/api/servers/${props.s.id}/files/content?path=${encodeURIComponent(props.base + "/" + which + ".txt")}`); texts[which] = r.content; }
      catch { texts[which] = ""; }
    }
    onMounted(async () => {
      loadKits();
      worldNames(props.s).then(w => worlds.value = w);
      playerNames(props.s).then(m => players.value = Object.values(m).filter(v => !/^[0-9a-f-]{36}$/.test(v)));
    });
    watch(tab, t => { if (t === "warps") loadWarps(); if (t === "messages") { loadText("motd"); loadText("rules"); } if (t === "kits") loadKits(); });
    const apply = async () => { if (running(props.s)) { try { await run(props.s, "essentials reload", true, 4000); } catch { } } };
    function editKit(name) {
      const k = name ? kits.value[name] || {} : {};
      kit.value = { name: name || "", isNew: !name, delay: k.delay ?? 0, items: (k.items || []).join("\n") };
    }
    async function saveKit() {
      const k = kit.value;
      if (!isName(k.name)) { errToast(new Error("Use letters, numbers, - and _ only."), "Pick another kit name"); return; }
      try {
        const items = k.items.split("\n").map(x => x.trim()).filter(Boolean);
        await cfgSet(props.s, kitsFile.value, [{ path: ["kits", k.name.toLowerCase()], value: { delay: Number(k.delay) || 0, items } }], true);
        kit.value = null; await apply(); sound.success(); toast("Kit saved!", running(props.s) ? "Players can use it now." : ""); loadKits();
      } catch (e) { errToast(e, "Couldn't save the kit"); }
    }
    async function delKit(name) {
      if (!await confirmBox({ title: `Delete the kit "${name}"?`, ok: "Delete", danger: true })) return;
      try { await cfgSet(props.s, kitsFile.value, [{ path: ["kits", name], remove: true }]); await apply(); loadKits(); } catch (e) { errToast(e); }
    }
    async function giveKit(name) {
      const p = await promptBox({ title: "Give the " + name + " kit", label: "Player name (must be online)", ok: "Give" });
      if (p && isPlayer(p)) { try { out.value = await run(props.s, `kit ${name} ${p}`, true, 2500); } catch (e) { errToast(e); } }
    }
    const kitOptions = () => [["", "(none)"], ...Object.keys(kits.value).map(k => [k, k])];
    async function saveWarp() {
      const w = warp.value;
      if (!isName(w.name)) { errToast(new Error("Use letters, numbers, - and _ only."), "Pick another warp name"); return; }
      const v = { world: w.world, "world-name": w.world, x: Number(w.x) + 0.5, y: Number(w.y), z: Number(w.z) + 0.5, yaw: Number(w.yaw) || 0, pitch: 0, name: w.name };
      try {
        await cfgSet(props.s, `${props.base}/warps/${w.name.toLowerCase()}.yml`, Object.entries(v).map(([k, val]) => ({ path: [k], value: val })), true);
        warp.value = null; await apply(); sound.success(); toast("Warp saved!", "Players go there with /warp " + w.name); loadWarps();
      } catch (e) { errToast(e, "Couldn't save the warp"); }
    }
    async function delWarp(w) {
      if (!await confirmBox({ title: `Delete the warp "${w.name}"?`, ok: "Delete", danger: true })) return;
      try {
        if (running(props.s)) out.value = await run(props.s, "delwarp " + w.name, true, 2500);
        else await api.post(`/api/servers/${props.s.id}/files/delete`, { paths: [props.base + "/warps/" + w.file] });
        await wait(400); loadWarps();
      } catch (e) { errToast(e); }
    }
    async function warpPlayer(w) {
      const p = await promptBox({ title: "Send a player to " + w.name, label: "Player name (must be online)", ok: "Teleport" });
      if (p && isPlayer(p)) { try { out.value = await run(props.s, `warp ${w.name} ${p}`, true, 2500); } catch (e) { errToast(e); } }
    }
    async function eco(action) {
      if (!isPlayer(money.player)) { errToast(new Error("Type a player's name first."), "Who?"); return; }
      const c = action === "balance" ? `balance ${money.player}` : `eco ${action} ${money.player} ${Number(money.amount) || 0}`;
      try { out.value = await run(props.s, c, true, 2500); } catch (e) { errToast(e); }
    }
    async function baltop() { try { out.value = await run(props.s, "baltop", true, 2500); } catch (e) { errToast(e); } }
    async function saveText() {
      texts.saving = true;
      try {
        await api.put(`/api/servers/${props.s.id}/files/content`, { path: props.base + "/" + texts.which + ".txt", content: texts[texts.which] || "" });
        sound.success(); toast("Saved!", texts.which === "motd" ? "Players see it when they join (and with /motd)." : "Players see it with /rules.");
      } catch (e) { errToast(e, "Couldn't save"); }
      finally { texts.saving = false; }
    }
    const firstItem = line => (line.trim().split(/\s+/)[0] || "").replace(/^minecraft:/, "").replace(/:\d+$/, "");
    return { tab, kits, warps, worlds, players, out, kit, warp, money, texts, editKit, saveKit, delKit, giveKit, saveWarp, delWarp, warpPlayer, eco, baltop, saveText, firstItem, running,
      fields: [
        { h: "Teleporting" },
        { k: "teleport-delay", n: "Wait before teleporting", d: "Moving cancels the teleport.", t: "num", u: "seconds", min: 0 },
        { k: "teleport-cooldown", n: "Time between teleports", t: "num", u: "seconds", min: 0 },
        { k: "teleport-safety", n: "Safe teleports", d: "Never teleport into lava, the void or walls.", t: "bool" },
        { k: "teleport-invulnerability", n: "Can't be hurt right after teleporting", t: "num", u: "seconds", min: 0 },
        { k: "tpa-accept-cancellation", n: "Teleport requests run out after", t: "num", u: "seconds", min: 0 },
        { h: "Homes" },
        { k: "sethome-multiple.default", n: "Homes per player", t: "num", min: 1 },
        { k: "sethome-multiple.vip", n: "Homes for VIPs", d: "Players with the permission essentials.sethome.multiple.vip", t: "num", min: 1 },
        { k: "sethome-multiple.staff", n: "Homes for staff", d: "Players with the permission essentials.sethome.multiple.staff", t: "num", min: 1 },
        { k: "respawn-at-home", n: "Respawn at home after dying", t: "bool" },
        { k: "spawn-if-no-home", n: "No home? /home goes to spawn", t: "bool" },
        { h: "Away from keyboard (AFK)" },
        { k: "auto-afk", n: "Mark players AFK after", d: "0 = never", t: "num", u: "seconds", min: 0 },
        { k: "auto-afk-timeout", n: "Kick AFK players after", d: "-1 = never", t: "num", u: "seconds", min: -1 },
        { k: "freeze-afk-players", n: "AFK players can't move", t: "bool" },
        { k: "broadcast-afk-message", n: "Tell everyone who's AFK", t: "bool" },
        { k: "sleep-ignores-afk-players", n: "AFK players don't stop the night being skipped", t: "bool" },
        { h: "New players" },
        { k: "newbies.kit", n: "Starter kit", d: "Given the first time a player joins.", t: "select", o: () => kitOptions() },
        { k: "newbies.announce-format", n: "Welcome message", d: "{DISPLAYNAME} = the player's name. Type none to turn it off.", t: "text" },
        { h: "Names & chat" },
        { k: "nickname-prefix", n: "Nickname prefix", t: "text" },
        { k: "max-nick-length", n: "Longest nickname", t: "num", min: 1 },
        { k: "ops-name-color", n: "Ops' name color", t: "select", o: COLORS },
        { k: "custom-join-message", n: "Join message", d: "{USERNAME} = the player's name. none = Minecraft's own.", t: "text" },
        { k: "custom-quit-message", n: "Leave message", t: "text" },
        { k: "death-messages", n: "Death messages", t: "bool" },
        { h: "Money" },
        { k: "starting-balance", n: "Money new players get", t: "num", min: 0 },
        { k: "currency-symbol", n: "Money symbol", t: "text" },
        { k: "max-money", n: "Most money a player can have", t: "num" },
        { k: "min-money", n: "Lowest money (how far into debt)", t: "num" },
        { k: "minimum-pay-amount", n: "Smallest amount for /pay", t: "num", min: 0 },
        { h: "Commands" },
        { k: "disabled-commands", n: "Turned-off commands", d: "Essentials commands nobody can use, one per line (e.g. nick).", t: "list" },
        { k: "heal-cooldown", n: "Time between /heal", t: "num", u: "seconds", min: 0 },
        { k: "near-radius", n: "/near distance", t: "num", u: "blocks", min: 1 },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="seg wrap"><button v-for="t in [['settings','gear','Settings'],['kits','box','Kits'],['warps','pin','Warps'],['money','star','Money'],['messages','message','Messages']]" :key="t[0]" :class="{on: tab===t[0]}" @click="tab=t[0]"><ico :n="t[1]"></ico> {{ t[2] }}</button></div>
    <f-out :text="out" @close="out=''"></f-out>

    <f-settings v-if="tab==='settings'" :s="s" :file="base + '/config.yml'" :fields="fields" title="EssentialsX settings" reload="essentials reload"></f-settings>

    <div class="card" v-else-if="tab==='kits'">
      <div class="card-title"><ico n="box"></ico><h3>Kits</h3><button class="btn sm primary" @click="editKit(null)"><ico n="plus"></ico> New kit</button></div>
      <div class="hint" style="margin:-6px 0 12px">Players get a kit with <code>/kit name</code>. They need the permission <code>essentials.kits.name</code> (give it with LuckPerms).</div>
      <div class="fgrid2">
        <div class="frow top" v-for="(k, name) in kits" :key="name">
          <div class="grow" style="min-width:0">
            <div class="row gap6"><b>{{ name }}</b><span class="badge">{{ k.delay > 0 ? 'every ' + k.delay + 's' : k.delay < 0 ? 'once' : 'any time' }}</span></div>
            <div class="row gap4 wrap mt4"><span v-for="(it, i) in (k.items || []).slice(0, 10)" :key="i" class="kit-item" :title="it"><item-icon v-if="!it.startsWith('/')" :id="firstItem(it)" :size="22"></item-icon><ico v-else n="terminal"></ico></span></div>
          </div>
          <button class="btn sm" :disabled="!running(s)" @click="giveKit(name)" title="Give to a player"><ico n="send"></ico></button>
          <button class="btn sm" @click="editKit(name)"><ico n="edit"></ico></button>
          <button class="btn sm ghost icon" @click="delKit(name)"><ico n="trash"></ico></button>
        </div>
      </div>
      <div v-if="!Object.keys(kits).length" class="muted center" style="padding:14px">No kits yet.</div>
    </div>

    <div class="card" v-else-if="tab==='warps'">
      <div class="card-title"><ico n="pin"></ico><h3>Warps</h3><button class="btn sm primary" @click="warp = { name: '', world: worlds[0] || 'world', x: 0, y: 64, z: 0, yaw: 0 }"><ico n="plus"></ico> New warp</button></div>
      <div class="hint" style="margin:-6px 0 12px">Players go to a warp with <code>/warp name</code>. In the game, <code>/setwarp name</code> makes one where you stand.</div>
      <div class="fgrid2">
        <div class="frow" v-for="w in warps" :key="w.file">
          <ico n="pin"></ico>
          <div class="grow"><b>{{ w.name }}</b><div class="tiny muted">{{ w.v['world-name'] || w.v.world }} · {{ Math.floor(w.v.x) }}, {{ Math.floor(w.v.y) }}, {{ Math.floor(w.v.z) }}</div></div>
          <button class="btn sm" :disabled="!running(s)" @click="warpPlayer(w)" title="Send a player there"><ico n="send"></ico></button>
          <button class="btn sm ghost icon" @click="delWarp(w)"><ico n="trash"></ico></button>
        </div>
      </div>
      <div v-if="!warps.length" class="muted center" style="padding:14px">No warps yet.</div>
    </div>

    <div class="card" v-else-if="tab==='money'">
      <div class="card-title"><ico n="star"></ico><h3>Players' money</h3></div>
      <f-need-run :s="s" what="change players' money"></f-need-run>
      <div class="row wrap mt8">
        <input class="input sm" v-model="money.player" placeholder="Player name" list="ess-players" style="width:180px">
        <datalist id="ess-players"><option v-for="p in players" :key="p" :value="p"></option></datalist>
        <input class="input sm" type="number" v-model.number="money.amount" style="width:110px">
        <button class="btn sm primary" :disabled="!running(s)" @click="eco('give')"><ico n="plus"></ico> Give</button>
        <button class="btn sm" :disabled="!running(s)" @click="eco('take')">Take</button>
        <button class="btn sm" :disabled="!running(s)" @click="eco('set')">Set to</button>
        <button class="btn sm ghost" :disabled="!running(s)" @click="eco('balance')">Check balance</button>
        <span class="grow"></span>
        <button class="btn sm ghost" :disabled="!running(s)" @click="baltop"><ico n="chart"></ico> Richest players</button>
      </div>
      <div class="hint mt8">Players who joined at least once. Players use <code>/pay</code>, <code>/balance</code> and <code>/baltop</code> in the game.</div>
    </div>

    <div class="card" v-else-if="tab==='messages'">
      <div class="card-title"><ico n="message"></ico><h3>Messages</h3>
        <div class="seg"><button :class="{on: texts.which==='motd'}" @click="texts.which='motd'">Join message (MOTD)</button><button :class="{on: texts.which==='rules'}" @click="texts.which='rules'">Rules</button></div></div>
      <textarea class="textarea mono" rows="9" v-model="texts[texts.which]" :placeholder="texts.which==='motd' ? '&6Welcome, {PLAYER}!&r There are {ONLINE} players online.' : '1. Be nice\\n2. No griefing'"></textarea>
      <div class="row mt8"><span class="hint grow">Colors: &amp;a green, &amp;c red, &amp;6 gold, &amp;l bold. {PLAYER} = the player, {ONLINE} = players online.</span><button class="btn primary sm" :class="{busy: texts.saving}" @click="saveText"><ico n="save"></ico> Save</button></div>
    </div>

    <modal v-if="kit" :title="kit.isNew ? 'New kit' : 'Kit: ' + kit.name" icon="box" wide @close="kit=null">
      <div class="col gap16">
        <div class="row wrap">
          <div class="field grow" v-if="kit.isNew"><label>Name</label><input class="input" v-model="kit.name" placeholder="e.g. starter"></div>
          <div class="field"><label>Can be used every</label><div class="row"><input class="input sm" type="number" v-model.number="kit.delay" style="width:120px"><span class="small muted">seconds (0 = any time, -1 = only once)</span></div></div>
        </div>
        <div class="field"><label>What's in it <span class="faint">(one per line)</span></label>
          <textarea class="textarea mono" rows="8" v-model="kit.items" placeholder="iron_sword 1 sharpness:2 name:&bStarter_Sword&#10;bread 16&#10;/give {USERNAME} diamond 1"></textarea>
          <div class="hint">Each line: <code>item amount</code>, then extras like <code>sharpness:2</code> or <code>name:&amp;bCool_Sword</code> (use _ for spaces). A line starting with <code>/</code> runs a command; <code>{USERNAME}</code> is the player.</div></div>
        <div class="row gap4 wrap"><span v-for="(it, i) in kit.items.split('\\n').filter(x => x.trim())" :key="i" class="kit-item" :title="it"><item-icon v-if="!it.trim().startsWith('/')" :id="firstItem(it)" :size="26"></item-icon><ico v-else n="terminal"></ico></span></div>
      </div>
      <template #foot><button class="btn ghost" @click="kit=null">Cancel</button><button class="btn primary" @click="saveKit"><ico n="save"></ico> Save kit</button></template>
    </modal>
    <modal v-if="warp" title="New warp" icon="pin" @close="warp=null">
      <div class="col gap16">
        <div class="field"><label>Name</label><input class="input" v-model="warp.name" placeholder="e.g. shop"></div>
        <div class="field"><label>World</label><select class="select" v-model="warp.world"><option v-for="w in worlds" :key="w" :value="w">{{ w }}</option></select></div>
        <div class="row"><div class="field"><label>X</label><input class="input sm" type="number" v-model.number="warp.x"></div><div class="field"><label>Y</label><input class="input sm" type="number" v-model.number="warp.y"></div><div class="field"><label>Z</label><input class="input sm" type="number" v-model.number="warp.z"></div></div>
        <div class="field"><label>Facing</label><select class="select sm" v-model.number="warp.yaw"><option :value="0">South</option><option :value="90">West</option><option :value="180">North</option><option :value="-90">East</option></select></div>
        <div class="hint">Press F3 in the game to see the coordinates of where you stand.</div>
      </div>
      <template #foot><button class="btn ghost" @click="warp=null">Cancel</button><button class="btn primary" @click="saveWarp"><ico n="save"></ico> Save warp</button></template>
    </modal>
  </div>`,
};

// ====================================================================== LuckPerms

const COMMON_PERMS = ["essentials.home", "essentials.sethome", "essentials.sethome.multiple.vip", "essentials.tpa", "essentials.tpaccept", "essentials.spawn", "essentials.warp", "essentials.warps.*",
  "essentials.kits.*", "essentials.fly", "essentials.gamemode", "essentials.nick", "essentials.heal", "essentials.feed", "essentials.back", "essentials.msg", "essentials.balance", "essentials.pay",
  "multiverse.teleport.self.*", "multiverse.access.*", "multiverse.core.list.worlds", "worldedit.*", "worldedit.wand", "worldguard.region.*", "griefprevention.claims", "griefprevention.createclaims",
  "voicechat.speak", "voicechat.listen", "voicechat.groups", "bluemap.*", "chunky.*", "spark", "luckperms.*", "minecraft.command.gamemode", "minecraft.command.tp", "*"];

export const LuckPermsPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const data = ref(null);
    const loading = ref(false);
    const error = ref("");
    const busy = ref(false);
    const out = ref("");
    const tab = ref("groups");
    const group = ref(null);    // the group being edited
    const perm = reactive({ node: "", value: true, world: "" });
    const userAdd = reactive({ name: "", group: "" });
    const worlds = ref([]);
    async function load() {
      if (!running(props.s)) { data.value = null; return; }
      loading.value = true; error.value = "";
      try { data.value = await api.get(`/api/servers/${props.s.id}/luckperms`); }
      catch (e) { error.value = e.message; }
      finally { loading.value = false; }
    }
    onMounted(() => { load(); worldNames(props.s).then(w => worlds.value = w); });
    watch(() => props.s.status, (n, o) => { if (n === "running" && o !== "running") setTimeout(load, 3000); });
    const ctxArgs = c => Object.entries(c || {}).flatMap(([k, v]) => (Array.isArray(v) ? v : [v]).map(x => `${k}=${x}`)).join(" ");
    function parse(name, nodes) {
      const g = { name, weight: 0, prefix: null, suffix: null, display: "", parents: [], perms: [], prefixes: [], suffixes: [] };
      for (const n of nodes || []) {
        const k = n.key || "";
        if (n.type === "weight" || k.startsWith("weight.")) g.weight = Number(k.split(".")[1]) || 0;
        else if (n.type === "inheritance" || k.startsWith("group.")) g.parents.push({ name: k.slice(6), ctx: n.context });
        else if (n.type === "prefix" || n.type === "suffix") {
          const m = k.match(/^(prefix|suffix)\.(-?\d+)\.(.*)$/s);
          if (m) (n.type === "prefix" ? g.prefixes : g.suffixes).push({ priority: Number(m[2]), text: m[3] });
        }
        else if (n.type === "display_name" || k.startsWith("displayname.")) g.display = k.slice(12);
        else if (n.type === "permission" || !n.type) g.perms.push({ node: k, value: n.value !== false, ctx: n.context, expiry: n.expiry });
      }
      const top = a => a.sort((x, y) => y.priority - x.priority)[0] || null;
      g.prefix = top([...g.prefixes]); g.suffix = top([...g.suffixes]);
      g.perms.sort((a, b) => a.node.localeCompare(b.node));
      return g;
    }
    const groups = computed(() => Object.entries(data.value?.groups || {}).map(([n, g]) => parse(n, g.nodes)).sort((a, b) => b.weight - a.weight || a.name.localeCompare(b.name)));
    const users = computed(() => Object.entries(data.value?.users || {}).map(([uuid, u]) => ({ uuid, name: u.username || uuid, primary: u.primaryGroup, groups: (u.nodes || []).filter(n => n.type === "inheritance").map(n => n.key.slice(6)) }))
      .sort((a, b) => a.name.localeCompare(b.name)));
    const tracks = computed(() => Object.entries(data.value?.tracks || {}).map(([name, t]) => ({ name, groups: t.groups || [] })));
    async function lp(cmds, quiet) {
      busy.value = true;
      try {
        out.value = await runAll(props.s, cmds.map(c => "lp " + c), 200);
        await wait(500);
        await load();
        if (group.value) { const g = groups.value.find(x => x.name === group.value.name); group.value = g ? { ...g, form: group.value.form } : null; }
        if (!quiet) sound.click();
      } catch (e) { errToast(e); }
      finally { busy.value = false; }
    }
    async function newGroup() {
      const n = await promptBox({ title: "New group (rank)", label: "Name, e.g. vip, mod, admin", ok: "Make group" });
      if (!n) return;
      if (!/^[a-z0-9_\-]{1,36}$/i.test(n)) { errToast(new Error("Use letters, numbers, - and _ only."), "Pick another name"); return; }
      await lp(["creategroup " + n.toLowerCase()]);
      openGroup(groups.value.find(g => g.name === n.toLowerCase()));
    }
    function openGroup(g) {
      if (!g) return;
      group.value = { ...g, form: { weight: g.weight, display: g.display, prefix: g.prefix?.text || "", suffix: g.suffix?.text || "", priority: g.prefix?.priority ?? Math.max(10, g.weight) } };
    }
    async function saveGroup() {
      const g = group.value, f = g.form, cmds = [];
      if (Number(f.weight) !== g.weight) cmds.push(`group ${g.name} setweight ${Number(f.weight) || 0}`);
      if (f.display !== g.display && f.display.trim()) cmds.push(`group ${g.name} setdisplayname ${q(f.display.trim())}`);
      if (f.prefix !== (g.prefix?.text || "") || (g.prefix && Number(f.priority) !== g.prefix.priority)) {
        for (const p of g.prefixes) cmds.push(`group ${g.name} meta removeprefix ${p.priority} ${q(p.text)}`);
        if (f.prefix) cmds.push(`group ${g.name} meta addprefix ${Number(f.priority) || 0} ${q(f.prefix)}`);
      }
      if (f.suffix !== (g.suffix?.text || "")) {
        for (const p of g.suffixes) cmds.push(`group ${g.name} meta removesuffix ${p.priority} ${q(p.text)}`);
        if (f.suffix) cmds.push(`group ${g.name} meta addsuffix ${Number(f.priority) || 0} ${q(f.suffix)}`);
      }
      if (!cmds.length) { toast("Nothing changed", "", "info"); return; }
      await lp(cmds);
      toast("Group saved!", g.name);
    }
    async function delGroup(g) {
      if (!await confirmBox({ title: `Delete the group "${g.name}"?`, text: "Players in it lose its permissions.", ok: "Delete", danger: true })) return;
      group.value = null;
      await lp(["deletegroup " + g.name]);
    }
    const permCmd = (g, p, set) => `group ${g} permission ${set ? "set" : "unset"} ${p.node}${set ? " " + p.value : ""}${p.ctx ? " " + ctxArgs(p.ctx) : ""}`;
    async function addPerm() {
      const node = perm.node.trim();
      if (!/^[A-Za-z0-9_.*\-]+$/.test(node)) { errToast(new Error("Type a permission like essentials.fly"), "Which permission?"); return; }
      await lp([permCmd(group.value.name, { node, value: perm.value, ctx: perm.world ? { world: perm.world } : null }, true)]);
      perm.node = "";
    }
    const flipPerm = p => lp([permCmd(group.value.name, { ...p, value: !p.value }, true)], true);
    const unsetPerm = p => lp([permCmd(group.value.name, p, false)], true);
    const addParent = n => lp([`group ${group.value.name} parent add ${n}`], true);
    const removeParent = n => lp([`group ${group.value.name} parent remove ${n}`], true);
    async function userGroup(u, g, action) { await lp([`user ${u} parent ${action} ${g}`]); }
    async function addUser() {
      if (!isPlayer(userAdd.name) || !userAdd.group) { errToast(new Error("Type a player name and pick a group."), "Who and where?"); return; }
      await lp([`user ${userAdd.name} parent add ${userAdd.group}`]);
      userAdd.name = "";
    }
    async function newTrack() {
      const n = await promptBox({ title: "New track", label: "Name, e.g. staff (a ladder of groups for /lp promote)", ok: "Make track" });
      if (n && /^[a-z0-9_\-]{1,36}$/i.test(n)) await lp(["createtrack " + n.toLowerCase()]);
    }
    async function editor() {
      if (!await confirmBox({ title: "Open the LuckPerms web editor?", text: "LuckPerms uploads your groups and permissions to its website (luckperms.net) so you can edit them there, then gives you a link.", ok: "Open editor" })) return;
      busy.value = true;
      try {
        const r = await run(props.s, "lp editor", true, 12000);
        const url = r.match(/https?:\/\/\S+/)?.[0];
        if (url) api.post("/api/app/open-url", { url }); else out.value = r;
      } catch (e) { errToast(e); }
      finally { busy.value = false; }
    }
    const settingsFile = computed(() => props.base.startsWith("config/") ? props.base + "/luckperms.conf" : props.base + "/config.yml");
    return { data, loading, error, busy, out, tab, group, perm, userAdd, worlds, load, groups, users, tracks, newGroup, openGroup, saveGroup, delGroup, addPerm, flipPerm, unsetPerm,
      addParent, removeParent, userGroup, addUser, newTrack, editor, lp, settingsFile, running, COMMON_PERMS, ctxArgs,
      fields: [
        { k: "server", n: "Server name", d: "Used for permissions that only apply on one server (networks).", t: "text" },
        { k: "primary-group-calculation", n: "A player's main group is", t: "select", o: [["parents-by-weight", "Their heaviest group"], ["stored", "The one set with /lp user ... parent set"], ["all-parents-by-weight", "The heaviest group, including inherited ones"]] },
        { k: "temporary-add-behaviour", n: "Giving a temporary permission again", t: "select", o: [["deny", "Keeps the old time"], ["accumulate", "Adds the times together"], ["replace", "Uses the new time"]] },
        { k: "log-notify", n: "Tell admins about permission changes", t: "bool" },
        { k: "enable-ops", n: "Allow server operators (ops)", t: "bool" },
        { k: "auto-op", n: "Give op with the luckperms.autoop permission", t: "bool" },
        { k: "commands-allow-op", n: "Ops can use LuckPerms commands", t: "bool", if: (d, v) => "commands-allow-op" in (v || {}) },
        { k: "apply-wildcards", n: "Allow wildcard permissions (like worldedit.*)", t: "bool" },
        { k: "apply-regex", n: "Allow regex permissions", t: "bool" },
        { k: "auto-install-translations", n: "Download translations", t: "bool" },
      ] };
  },
  template: `
  <div class="col gap16">
    <f-need-run :s="s" what="manage groups and permissions"></f-need-run>
    <div class="row wrap">
      <div class="seg"><button v-for="t in [['groups','crown','Groups'],['players','users','Players'],['tracks','sliders','Tracks'],['settings','gear','Settings']]" :key="t[0]" :class="{on: tab===t[0]}" @click="tab=t[0]"><ico :n="t[1]"></ico> {{ t[2] }}</button></div>
      <span class="grow"></span>
      <button class="btn sm ghost" :disabled="!running(s) || loading" @click="load"><ico n="refresh"></ico> Refresh</button>
      <button class="btn sm ghost" :disabled="!running(s) || busy" @click="editor"><ico n="external"></ico> Web editor</button>
    </div>
    <div class="callout bad" v-if="error"><ico n="warning"></ico><div>{{ error }}</div></div>
    <f-out :text="out" @close="out=''"></f-out>
    <div v-if="loading && !data" class="center" style="padding:30px"><spinner></spinner></div>

    <div class="card" v-if="tab==='groups' && data">
      <div class="card-title"><ico n="crown"></ico><h3>Groups (ranks)</h3><button class="btn sm primary" :disabled="busy" @click="newGroup"><ico n="plus"></ico> New group</button></div>
      <div class="hint" style="margin:-6px 0 12px">Every player is in <b>default</b>. Heavier groups win when permissions clash. Click a group to change its permissions.</div>
      <div class="fgrid2">
        <button class="frow click" v-for="g in groups" :key="g.name" @click="openGroup(g)">
          <ico n="crown"></ico>
          <div class="grow" style="min-width:0;text-align:left">
            <div class="row gap6"><b>{{ g.display || g.name }}</b><code class="tiny" v-if="g.prefix">{{ g.prefix.text }}</code></div>
            <div class="tiny muted">weight {{ g.weight }} · {{ g.perms.length }} permission{{ g.perms.length === 1 ? '' : 's' }}<span v-if="g.parents.length"> · gets {{ g.parents.map(p => p.name).join(', ') }}</span></div>
          </div>
          <ico n="right"></ico>
        </button>
      </div>
    </div>

    <div class="card" v-if="tab==='players' && data">
      <div class="card-title"><ico n="users"></ico><h3>Players</h3></div>
      <div class="row wrap">
        <input class="input sm" v-model="userAdd.name" placeholder="Player name" style="width:180px">
        <select class="select sm" v-model="userAdd.group" style="width:160px"><option value="" disabled>Group...</option><option v-for="g in groups" :key="g.name" :value="g.name">{{ g.name }}</option></select>
        <button class="btn sm primary" :disabled="busy" @click="addUser"><ico n="plus"></ico> Add to group</button>
      </div>
      <div class="hint mt8">The player has to have joined the server at least once.</div>
      <table class="table mt12" v-if="users.length">
        <tr><th>Player</th><th>Groups</th><th></th></tr>
        <tr v-for="u in users" :key="u.uuid">
          <td><div class="row gap6"><player-head :name="u.name" :size="22"></player-head><b>{{ u.name }}</b></div></td>
          <td><div class="chips"><span class="chip" v-for="g in (u.groups.length ? u.groups : ['default'])" :key="g">{{ g }}<button v-if="g !== 'default' || u.groups.length > 1" title="Remove from group" @click="userGroup(u.name, g, 'remove')"><ico n="x"></ico></button></span></div></td>
          <td style="text-align:right"><select class="select sm" style="width:140px" @change="userGroup(u.name, $event.target.value, 'add'); $event.target.value=''"><option value="">Add to...</option><option v-for="g in groups.filter(g => !u.groups.includes(g.name))" :key="g.name" :value="g.name">{{ g.name }}</option></select></td>
        </tr>
      </table>
      <div v-else class="muted center" style="padding:14px">No players have joined yet.</div>
    </div>

    <div class="card" v-if="tab==='tracks' && data">
      <div class="card-title"><ico n="sliders"></ico><h3>Tracks</h3><button class="btn sm primary" :disabled="busy" @click="newTrack"><ico n="plus"></ico> New track</button></div>
      <div class="hint" style="margin:-6px 0 12px">A track is a ladder of groups. Move players up and down with <code>/lp user name promote track</code>.</div>
      <div class="frow top" v-for="t in tracks" :key="t.name">
        <div class="grow"><b>{{ t.name }}</b>
          <div class="row gap6 wrap mt4"><template v-for="(g, i) in t.groups" :key="g"><span class="chip">{{ g }}<button title="Take off the track" @click="lp(['track ' + t.name + ' remove ' + g])"><ico n="x"></ico></button></span><ico v-if="i < t.groups.length - 1" n="right"></ico></template>
            <select class="select sm" style="width:130px" @change="lp(['track ' + t.name + ' append ' + $event.target.value]); $event.target.value=''"><option value="">Add group...</option><option v-for="g in groups.filter(g => !t.groups.includes(g.name))" :key="g.name" :value="g.name">{{ g.name }}</option></select></div></div>
        <button class="btn sm ghost icon" title="Delete track" @click="lp(['deletetrack ' + t.name])"><ico n="trash"></ico></button>
      </div>
      <div v-if="!tracks.length" class="muted center" style="padding:14px">No tracks yet.</div>
    </div>

    <f-settings v-if="tab==='settings'" :s="s" :file="settingsFile" :fields="fields" title="LuckPerms settings" reload="lp reloadconfig"></f-settings>

    <modal v-if="group" :title="'Group: ' + group.name" icon="crown" xwide @close="group=null">
      <div class="col gap16">
        <div class="grid c4">
          <div class="field"><label>Weight</label><input class="input sm" type="number" v-model.number="group.form.weight"><div class="hint">Higher wins.</div></div>
          <div class="field"><label>Display name</label><input class="input sm" v-model="group.form.display" :placeholder="group.name"></div>
          <div class="field"><label>Chat prefix</label><input class="input sm" v-model="group.form.prefix" placeholder="&6[VIP] "><div class="hint">&amp;6 = gold, &amp;c = red...</div></div>
          <div class="field"><label>Chat suffix</label><input class="input sm" v-model="group.form.suffix"></div>
        </div>
        <div class="row"><span class="grow hint">Prefixes show in chat with a chat plugin (EssentialsX Chat, LPC...).</span><button class="btn sm danger" @click="delGroup(group)" v-if="group.name !== 'default'"><ico n="trash"></ico> Delete group</button><button class="btn sm primary" :class="{busy}" @click="saveGroup"><ico n="save"></ico> Save</button></div>
        <div class="field"><label>Also gets everything from</label>
          <f-chips :model-value="group.parents.map(p => p.name)" ph="group name" list="lp-groups" @add="addParent" @remove="removeParent"></f-chips>
          <datalist id="lp-groups"><option v-for="g in groups.filter(x => x.name !== group.name)" :key="g.name" :value="g.name"></option></datalist></div>
        <div class="field"><label>Permissions ({{ group.perms.length }})</label>
          <div class="row wrap">
            <input class="input sm mono" v-model="perm.node" placeholder="e.g. essentials.fly" list="lp-perms" style="width:260px" @keydown.enter="addPerm">
            <datalist id="lp-perms"><option v-for="p in COMMON_PERMS" :key="p" :value="p"></option></datalist>
            <select class="select sm" v-model="perm.value" style="width:110px"><option :value="true">Allowed</option><option :value="false">Denied</option></select>
            <select class="select sm" v-model="perm.world" style="width:150px"><option value="">In every world</option><option v-for="w in worlds" :key="w" :value="w">Only in {{ w }}</option></select>
            <button class="btn sm primary" :disabled="busy || !perm.node" @click="addPerm"><ico n="plus"></ico> Add</button>
          </div>
          <div class="perm-list mt8">
            <div class="perm" v-for="p in group.perms" :key="p.node + ctxArgs(p.ctx)">
              <code class="grow">{{ p.node }}</code><span class="tiny muted" v-if="p.ctx">{{ ctxArgs(p.ctx) }}</span><span class="tiny gold" v-if="p.expiry">temporary</span>
              <button class="badge" :class="p.value ? 'green' : 'red'" :disabled="busy" @click="flipPerm(p)" title="Click to switch">{{ p.value ? 'Allowed' : 'Denied' }}</button>
              <button class="btn sm ghost icon" :disabled="busy" @click="unsetPerm(p)" title="Remove"><ico n="x"></ico></button>
            </div>
            <div v-if="!group.perms.length" class="muted small" style="padding:8px">No permissions yet.</div>
          </div></div>
      </div>
    </modal>
  </div>`,
};

// ====================================================================== WorldGuard

const STATE_FLAGS = [["pvp", "PvP"], ["build", "Building (place & break)"], ["block-break", "Breaking blocks"], ["block-place", "Placing blocks"], ["use", "Doors, buttons & levers"],
  ["interact", "Using anything"], ["chest-access", "Opening chests"], ["damage-animals", "Hurting animals"], ["mob-spawning", "Mobs spawning"], ["mob-damage", "Mobs hurting players"],
  ["creeper-explosion", "Creeper explosions"], ["tnt", "TNT"], ["other-explosion", "Other explosions"], ["fire-spread", "Fire spreading"], ["lava-fire", "Lava starting fires"],
  ["lighter", "Flint and steel"], ["lightning", "Lightning"], ["entry", "Coming in"], ["exit", "Leaving"], ["item-drop", "Dropping items"], ["item-pickup", "Picking up items"],
  ["fall-damage", "Fall damage"], ["invincible", "Players can't be hurt"], ["ride", "Riding"], ["vehicle-place", "Placing boats & minecarts"], ["sleep", "Sleeping"],
  ["enderpearl", "Ender pearls"], ["leaf-decay", "Leaves decaying"], ["crop-growth", "Crops growing"], ["ice-melt", "Ice melting"], ["snow-fall", "Snow falling"]];
const TEXT_FLAGS = [["greeting", "Message when coming in"], ["farewell", "Message when leaving"], ["deny-message", "Message when something is blocked"]];

export const WorldGuardPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const worlds = ref([]);
    const world = ref("");
    const regions = ref({});
    const loading = ref(false);
    const region = ref(null);
    const names = ref({});
    const file = computed(() => `${props.base}/worlds/${world.value}/regions.yml`);
    async function loadWorlds() {
      try {
        const r = await api.get(`/api/servers/${props.s.id}/files?path=${encodeURIComponent(props.base + "/worlds")}`);
        worlds.value = (r.entries || []).filter(e => e.dir).map(e => e.name);
      } catch { worlds.value = []; }
      const known = await worldNames(props.s);
      if (!worlds.value.length) worlds.value = known;
      if (!world.value) world.value = worlds.value.includes(known[0]) ? known[0] : worlds.value[0] || "world";
    }
    async function load() {
      if (!world.value) return;
      loading.value = true;
      try {
        if (running(props.s)) { try { await run(props.s, `rg save -w ${world.value}`, true, 2500); } catch { } }
        regions.value = (await cfgGet(props.s, file.value)).values?.regions || {};
      } catch (e) { errToast(e); }
      finally { loading.value = false; }
    }
    onMounted(async () => { await loadWorlds(); load(); playerNames(props.s).then(m => names.value = m); });
    watch(world, load);
    const list = computed(() => Object.entries(regions.value).map(([id, r]) => ({ id, r })).sort((a, b) => (a.id === "__global__") - (b.id === "__global__") || a.id.localeCompare(b.id)));
    const who = d => [...(d?.players || []), ...(d?.["unique-ids"] || []).map(u => names.value[u] || u), ...(d?.groups || []).map(g => "group:" + g)];
    function open(id) {
      const r = id ? JSON.parse(JSON.stringify(regions.value[id])) : { min: { x: 0, y: -64, z: 0 }, max: { x: 10, y: 320, z: 10 }, members: {}, flags: {}, owners: {}, type: "cuboid", priority: 0 };
      r.flags = r.flags || {};
      region.value = { id: id || "", isNew: !id, r, owners: who(r.owners), members: who(r.members) };
    }
    function globalRegion() {
      if (regions.value.__global__) open("__global__");
      else region.value = { id: "__global__", isNew: false, created: true, r: { members: {}, flags: {}, owners: {}, type: "global", priority: 0 }, owners: [], members: [] };
    }
    function domain(names_) {
      const d = { players: [], "unique-ids": [], groups: [] };
      for (const n of names_) {
        if (n.startsWith("group:")) d.groups.push(n.slice(6));
        else if (/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(n)) d["unique-ids"].push(n.toLowerCase());
        else if (names.value[n.toLowerCase()]) d["unique-ids"].push(names.value[n.toLowerCase()]);
        else d.players.push(n);
      }
      for (const k of Object.keys(d)) if (!d[k].length) delete d[k];
      return d;
    }
    async function save() {
      const x = region.value;
      const id = x.id.trim().toLowerCase();
      if (!/^[a-z0-9_\-]{1,60}$/.test(id) && id !== "__global__") { errToast(new Error("Use lowercase letters, numbers, - and _ only."), "Pick another region name"); return; }
      if (x.isNew && regions.value[id]) { errToast(new Error("There's already a region called " + id), "Pick another name"); return; }
      const r = x.r;
      for (const [k, v] of Object.entries(r.flags)) if (v === "" || v == null) delete r.flags[k];
      r.owners = domain(x.owners);
      r.members = domain(x.members);
      if (r.type === "cuboid") {
        const lo = a => Math.min(Number(r.min[a]), Number(r.max[a])), hi = a => Math.max(Number(r.min[a]), Number(r.max[a]));
        r.min = { x: lo("x"), y: lo("y"), z: lo("z") }; r.max = { x: hi("x"), y: hi("y"), z: hi("z") };
      }
      r.priority = Number(r.priority) || 0;
      if (!r.parent) delete r.parent;
      try {
        await cfgSet(props.s, file.value, [{ path: ["regions", id], value: r }], true);
        if (running(props.s)) await run(props.s, `rg load -w ${world.value}`, true, 3000);
        region.value = null; sound.success(); toast("Region saved!", id); load();
      } catch (e) { errToast(e, "Couldn't save the region"); }
    }
    async function del(id) {
      if (!await confirmBox({ title: `Delete the region "${id}"?`, text: "The area stops being protected.", ok: "Delete", danger: true })) return;
      try {
        await cfgSet(props.s, file.value, [{ path: ["regions", id], remove: true }]);
        if (running(props.s)) await run(props.s, `rg load -w ${world.value}`, true, 3000);
        region.value = null; load();
      } catch (e) { errToast(e); }
    }
    const size = r => r.type === "cuboid" && r.min && r.max ? `${Math.abs(r.max.x - r.min.x) + 1} × ${Math.abs(r.max.z - r.min.z) + 1} blocks` : r.type === "global" ? "the whole world" : r.type;
    return { worlds, world, list, loading, region, open, globalRegion, save, del, size, who, STATE_FLAGS, TEXT_FLAGS, running, load,
      fields: [
        { h: "Fire" },
        { k: "fire.disable-all-fire-spread", n: "Stop all fire spreading", t: "bool" },
        { k: "fire.disable-lava-fire-spread", n: "Lava doesn't start fires", t: "bool" },
        { k: "ignition.block-tnt", n: "TNT can't be lit", t: "bool" },
        { k: "ignition.block-lighter", n: "Flint and steel can't be used", t: "bool" },
        { h: "Mobs & explosions" },
        { k: "mobs.block-creeper-explosions", n: "No creeper explosions", t: "bool" },
        { k: "mobs.block-creeper-block-damage", n: "Creepers don't break blocks", t: "bool" },
        { k: "mobs.block-wither-explosions", n: "No wither explosions", t: "bool" },
        { k: "mobs.block-enderdragon-block-damage", n: "The dragon doesn't break blocks", t: "bool" },
        { k: "mobs.block-fireball-block-damage", n: "Fireballs don't break blocks", t: "bool" },
        { k: "mobs.disable-enderman-griefing", n: "Endermen don't pick up blocks", t: "bool" },
        { k: "mobs.block-zombie-door-destruction", n: "Zombies don't break doors", t: "bool" },
        { k: "mobs.block-painting-destroy", n: "Mobs don't break paintings", t: "bool" },
        { k: "mobs.block-item-frame-destroy", n: "Mobs don't break item frames", t: "bool" },
        { h: "Player damage" },
        { k: "player-damage.disable-fall-damage", n: "No fall damage", t: "bool" },
        { k: "player-damage.disable-lava-damage", n: "No lava damage", t: "bool" },
        { k: "player-damage.disable-fire-damage", n: "No fire damage", t: "bool" },
        { k: "player-damage.disable-drowning-damage", n: "No drowning", t: "bool" },
        { k: "player-damage.disable-mob-damage", n: "Mobs can't hurt players", t: "bool" },
        { k: "player-damage.disable-explosion-damage", n: "No explosion damage", t: "bool" },
        { k: "player-damage.disable-void-damage", n: "No void damage", t: "bool" },
        { k: "player-damage.teleport-on-void-falling", n: "Falling into the void goes to spawn", t: "bool" },
        { h: "Weather & nature" },
        { k: "weather.disable-weather", n: "No rain", t: "bool" },
        { k: "weather.disable-thunderstorm", n: "No thunderstorms", t: "bool" },
        { k: "weather.disable-lightning-strike-fire", n: "Lightning doesn't start fires", t: "bool" },
        { k: "dynamics.disable-leaf-decay", n: "Leaves never decay", t: "bool" },
        { k: "dynamics.disable-ice-melting", n: "Ice never melts", t: "bool" },
        { k: "dynamics.disable-snow-melting", n: "Snow never melts", t: "bool" },
        { k: "dynamics.disable-crop-growth", n: "Crops don't grow", t: "bool" },
        { k: "crops.disable-player-trampling", n: "Players don't trample farmland", t: "bool" },
        { k: "crops.disable-creature-trampling", n: "Mobs don't trample farmland", t: "bool" },
        { h: "Claiming with /rg claim" },
        { k: "regions.max-claim-volume", n: "Biggest region a player can claim", t: "num", u: "blocks" },
        { k: "regions.wand", n: "Region wand item", t: "text" },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="card">
      <div class="card-title"><ico n="shield"></ico><h3>Protected areas (regions)</h3>
        <select class="select sm" v-model="world" style="width:170px"><option v-for="w in worlds" :key="w" :value="w">{{ w }}</option></select>
        <button class="btn sm ghost" @click="globalRegion" title="Rules for the whole world"><ico n="world"></ico> Whole world</button>
        <button class="btn sm primary" @click="open(null)"><ico n="plus"></ico> New region</button></div>
      <div class="hint" style="margin:-6px 0 12px">Inside a region only its owners and members can build. In the game you can also select an area with the WorldEdit wand and type <code>/rg define name</code>.</div>
      <div v-if="loading" class="center" style="padding:16px"><spinner></spinner></div>
      <div class="fgrid2">
        <button class="frow click" v-for="x in list" :key="x.id" @click="open(x.id)">
          <ico :n="x.id==='__global__' ? 'world' : 'shield'"></ico>
          <div class="grow" style="min-width:0;text-align:left"><b>{{ x.id==='__global__' ? 'Whole world rules' : x.id }}</b>
            <div class="tiny muted">{{ size(x.r) }} · {{ Object.keys(x.r.flags || {}).length }} rule{{ Object.keys(x.r.flags || {}).length === 1 ? '' : 's' }}<span v-if="who(x.r.owners).length"> · owner {{ who(x.r.owners).join(', ') }}</span></div></div>
          <ico n="right"></ico>
        </button>
      </div>
      <div v-if="!loading && !list.length" class="muted center" style="padding:14px">No regions in {{ world }} yet.</div>
    </div>
    <f-settings :s="s" :file="base + '/config.yml'" :fields="fields" title="Protection for every world" icon="gear" reload="wg reload" :open="false"></f-settings>

    <modal v-if="region" :title="region.isNew ? 'New region' : region.id==='__global__' ? 'Rules for all of ' + world : 'Region: ' + region.id" icon="shield" xwide @close="region=null">
      <div class="col gap16">
        <div class="grid c4" v-if="region.r.type !== 'global'">
          <div class="field" v-if="region.isNew"><label>Name</label><input class="input sm" v-model="region.id" placeholder="e.g. spawn"></div>
          <div class="field"><label>Priority</label><input class="input sm" type="number" v-model.number="region.r.priority"><div class="hint">Higher wins where regions overlap.</div></div>
          <div class="field"><label>Inside of</label><select class="select sm" v-model="region.r.parent"><option :value="undefined">(nothing)</option><option v-for="x in list.filter(x => x.id !== region.id && x.id !== '__global__')" :key="x.id" :value="x.id">{{ x.id }}</option></select></div>
        </div>
        <div v-if="region.r.type==='cuboid'" class="field"><label>Area (corner to corner)</label>
          <div class="row wrap"><span class="small muted" style="width:70px">Corner 1</span><input v-for="a in ['x','y','z']" :key="'a'+a" class="input sm" type="number" v-model.number="region.r.min[a]" :placeholder="a" style="width:100px"></div>
          <div class="row wrap mt4"><span class="small muted" style="width:70px">Corner 2</span><input v-for="a in ['x','y','z']" :key="'b'+a" class="input sm" type="number" v-model.number="region.r.max[a]" :placeholder="a" style="width:100px"></div>
          <div class="hint">x, y (height) and z. Press F3 in the game to see where you stand. Use y -64 to 320 for the full height.</div></div>
        <div class="grid c2" v-if="region.r.type !== 'global'">
          <div class="field"><label>Owners</label><f-chips v-model="region.owners" ph="player name"></f-chips></div>
          <div class="field"><label>Members (can build too)</label><f-chips v-model="region.members" ph="player name"></f-chips></div>
        </div>
        <div class="field"><label>Rules</label>
          <div class="flags">
            <div class="flag" v-for="f in STATE_FLAGS" :key="f[0]"><span class="grow small">{{ f[1] }}</span>
              <div class="seg tiny3"><button :class="{on: !region.r.flags[f[0]]}" @click="delete region.r.flags[f[0]]">Normal</button><button :class="{on: region.r.flags[f[0]]==='allow', good: true}" @click="region.r.flags[f[0]]='allow'">Allow</button><button :class="{on: region.r.flags[f[0]]==='deny', bad: true}" @click="region.r.flags[f[0]]='deny'">Deny</button></div></div>
          </div>
          <div class="grid c3 mt8"><div class="field" v-for="f in TEXT_FLAGS" :key="f[0]"><label class="small">{{ f[1] }}</label><input class="input sm" v-model="region.r.flags[f[0]]" placeholder="(none)"></div></div>
        </div>
      </div>
      <template #foot>
        <button class="btn danger" v-if="!region.isNew && !region.created" @click="del(region.id)"><ico n="trash"></ico> Delete</button><span class="grow"></span>
        <button class="btn ghost" @click="region=null">Cancel</button><button class="btn primary" @click="save"><ico n="save"></ico> Save region</button></template>
    </modal>
  </div>`,
};
