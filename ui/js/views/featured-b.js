// Featured add-on pages: GriefPrevention, WorldEdit, Geyser, Chunky, BlueMap, Simple Voice Chat, spark.
import { api } from "../api.js";
import { errToast, toast, sound, fmtBytes, fmtNum, ago, copy } from "../util.js";
import { confirmBox, promptBox } from "../components.js";
import { LIB, run, clean, cfgGet, cfgDir, cfgSet, q, isPlayer, running, playerNames, worldNames, otherPorts } from "./featured-lib.js";

const { ref, reactive, computed, onMounted, onBeforeUnmount, watch } = Vue;
const wait = ms => new Promise(r => setTimeout(r, ms));
const openUrl = url => api.post("/api/app/open-url", { url }).catch(e => errToast(e));

// ====================================================================== GriefPrevention

export const GriefPreventionPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const claims = ref([]);
    const names = ref({});
    const worldList = ref([]);
    const out = ref("");
    const tool = reactive({ player: "", amount: 500 });
    const ready = ref(false);
    const G = "GriefPrevention.";
    async function loadClaims() {
      try {
        const r = await cfgDir(props.s, props.base + "/ClaimData", ".yml");
        claims.value = (r.files || []).filter(f => /^\d+\.yml$/i.test(f.name)).map(f => {
          const c = f.values, a = String(c["Lesser Boundary Corner"] || "").split(";"), b = String(c["Greater Boundary Corner"] || "").split(";");
          const w = Math.abs(Number(b[1]) - Number(a[1])) + 1, l = Math.abs(Number(b[3]) - Number(a[3])) + 1;
          return { id: f.name.replace(/\.yml$/i, ""), file: f.name, world: a[0], from: `${a[1]}, ${a[3]}`, to: `${b[1]}, ${b[3]}`, area: w * l, w, l, owner: c.Owner || "",
            sub: String(c["Parent Claim ID"] ?? "-1") !== "-1", trusted: [...(c.Builders || []), ...(c.Containers || []), ...(c.Accessors || []), ...(c.Managers || [])].length };
        }).filter(c => !c.sub);
      } catch (e) { errToast(e); }
    }
    onMounted(async () => {
      names.value = await playerNames(props.s);
      try { const v = (await cfgGet(props.s, props.base + "/config.yml")).values?.GriefPrevention || {}; worldList.value = Object.keys(v.Claims?.Mode || {}); } catch { }
      ready.value = true;
      loadClaims();
    });
    const fields = computed(() => [
      { h: "Claim blocks (how much land players can protect)" },
      { k: G + "Claims.InitialBlocks", n: "Claim blocks new players get", t: "num", min: 0 },
      { k: [ "GriefPrevention", "Claims", "Claim Blocks Accrued Per Hour", "Default"], n: "Claim blocks earned per hour of playing", t: "num", min: 0 },
      { k: [ "GriefPrevention", "Claims", "Max Accrued Claim Blocks", "Default"], n: "Most claim blocks a player can earn", t: "num", min: 0 },
      { k: G + "Claims.MaximumNumberOfClaimsPerPlayer", n: "Claims per player", d: "0 = no limit", t: "num", min: 0 },
      { k: G + "Claims.AutomaticNewPlayerClaimsRadius", n: "Auto-claim around a new player's first chest", d: "-1 = off", t: "num", u: "blocks", min: -1 },
      { k: G + "Claims.MinimumWidth", n: "Smallest claim width", t: "num", u: "blocks", min: 1 },
      { k: G + "Claims.MinimumArea", n: "Smallest claim area", t: "num", u: "blocks", min: 1 },
      { k: G + "Claims.ModificationTool", n: "Claim tool", d: "The item players use to make claims.", t: "text" },
      { k: G + "Claims.InvestigationTool", n: "Claim checking tool", t: "text" },
      { h: "Where claims work" },
      ...worldList.value.map(w => ({ k: ["GriefPrevention", "Claims", "Mode", w], n: "Claims in " + w, t: "select", o: [["Survival", "On"], ["SurvivalRequiringClaims", "On, and building outside claims isn't allowed"], ["Creative", "Creative mode rules"], ["Disabled", "Off"]] })),
      { h: "Inside claims" },
      { k: G + "Claims.PreventTheft", n: "Protect chests", t: "bool" },
      { k: G + "Claims.ProtectCreatures", n: "Protect animals", t: "bool" },
      { k: G + "Claims.PreventButtonsSwitches", n: "Protect buttons & levers", t: "bool" },
      { k: G + "Claims.LockWoodenDoors", n: "Lock wooden doors", t: "bool" },
      { k: G + "Claims.LockTrapDoors", n: "Lock trapdoors", t: "bool" },
      { k: G + "Claims.LockFenceGates", n: "Lock fence gates", t: "bool" },
      { k: G + "Claims.FireSpreadsInClaims", n: "Fire spreads", t: "bool" },
      { k: G + "Claims.FireDamagesInClaims", n: "Fire burns blocks", t: "bool" },
      { h: "Old claims" },
      { k: G + "Claims.Expiration.ChestClaimDays", n: "Remove a new player's chest claim after", d: "If they stop playing. 0 = never", t: "num", u: "days", min: 0 },
      { k: G + "Claims.Expiration.UnusedClaimDays", n: "Remove unused claims after", t: "num", u: "days", min: 0 },
      { h: "PvP" },
      ...worldList.value.map(w => ({ k: ["GriefPrevention", "PvP", "RulesEnabledInWorld", w], n: "PvP rules in " + w, t: "bool", def: true })),
      { k: G + "PvP.ProtectFreshSpawns", n: "Protect players who just spawned", t: "bool" },
      { k: G + "PvP.PunishLogout", n: "Punish leaving during a fight", t: "bool" },
      { k: G + "PvP.CombatTimeoutSeconds", n: "A fight lasts", t: "num", u: "seconds", min: 0 },
      { k: G + "PvP.ProtectPlayersInLandClaims.PlayerOwnedClaims", n: "No PvP in players' claims", t: "bool" },
      { h: "Everywhere" },
      { k: G + "FireSpreads", n: "Fire spreads", t: "bool" },
      { k: G + "FireDestroys", n: "Fire burns blocks", t: "bool" },
      { k: G + "BlockSurfaceCreeperExplosions", n: "Creepers don't blow up the surface", t: "bool" },
      { k: G + "BlockSurfaceOtherExplosions", n: "Other explosions don't blow up the surface", t: "bool" },
      { k: G + "EndermenMoveBlocks", n: "Endermen move blocks", t: "bool" },
      { k: G + "CreaturesTrampleCrops", n: "Mobs trample crops", t: "bool" },
      { k: G + "MaxPlayersPerIpAddress", n: "Accounts per internet address", t: "num", min: 0 },
      { h: "Chat spam" },
      { k: G + "Spam.Enabled", n: "Stop chat spam", t: "bool" },
      { k: G + "Spam.WarningMessage", n: "Warning message", t: "text" },
      { k: G + "Spam.BanOffenders", n: "Ban spammers", t: "bool" },
    ]);
    const owner = c => c.owner ? names.value[c.owner] || c.owner.slice(0, 8) + "..." : "Admin claim";
    async function cmd(c, danger) {
      if (danger && !await confirmBox({ title: danger, text: "This can't be undone.", ok: "Yes, do it", danger: true })) return;
      try { out.value = await run(props.s, c, true, 3000); loadClaims(); } catch (e) { errToast(e); }
    }
    const need = () => { if (!isPlayer(tool.player)) { errToast(new Error("Type a player's name first."), "Who?"); return false; } return true; };
    async function delClaim(c) {
      if (!await confirmBox({ title: `Delete ${owner(c)}'s claim?`, text: `${c.world} from ${c.from} to ${c.to}. The land stops being protected.`, ok: "Delete claim", danger: true })) return;
      try { await api.post(`/api/servers/${props.s.id}/files/delete`, { paths: [props.base + "/ClaimData/" + c.file] }); loadClaims(); } catch (e) { errToast(e); }
    }
    return { claims, fields, ready, out, tool, owner, cmd, need, delClaim, running, fmtNum, loadClaims };
  },
  template: `
  <div class="col gap16">
    <div class="callout"><mc n="iron_pickaxe" :s="20"></mc><div>Players protect their land with a <b>golden shovel</b>: right-click two opposite corners. A <b>stick</b> shows the claims around them. <code>/trust name</code> lets friends build.</div></div>
    <div class="card">
      <div class="card-title"><ico n="users"></ico><h3>Players' claim blocks</h3></div>
      <f-need-run :s="s" what="change players' claim blocks"></f-need-run>
      <div class="row wrap mt8">
        <input class="input sm" v-model="tool.player" placeholder="Player name" style="width:170px">
        <input class="input sm" type="number" v-model.number="tool.amount" style="width:110px">
        <button class="btn sm primary" :disabled="!running(s)" @click="need() && cmd('adjustbonusclaimblocks ' + tool.player + ' ' + tool.amount)"><ico n="plus"></ico> Give bonus blocks</button>
        <button class="btn sm" :disabled="!running(s)" @click="need() && cmd('setaccruedclaimblocks ' + tool.player + ' ' + tool.amount)">Set earned blocks</button>
        <button class="btn sm ghost" :disabled="!running(s)" @click="need() && cmd('claimslist ' + tool.player)">Their claims</button>
        <button class="btn sm ghost" :disabled="!running(s)" @click="need() && cmd('deleteallclaims ' + tool.player, 'Delete every claim of ' + tool.player + '?')"><ico n="trash"></ico> Delete all their claims</button>
      </div>
      <f-out :text="out" @close="out=''"></f-out>
    </div>
    <div class="card">
      <div class="card-title"><ico n="shield"></ico><h3>Claims ({{ claims.length }})</h3><button class="btn sm ghost" @click="loadClaims"><ico n="refresh"></ico></button></div>
      <table class="table" v-if="claims.length">
        <tr><th>Owner</th><th>World</th><th>Where</th><th>Size</th><th></th></tr>
        <tr v-for="c in claims" :key="c.id">
          <td><b>{{ owner(c) }}</b><span class="tiny muted" v-if="c.trusted"> · {{ c.trusted }} trusted</span></td><td>{{ c.world }}</td><td class="small">{{ c.from }} → {{ c.to }}</td><td class="small">{{ c.w }}×{{ c.l }} ({{ fmtNum(c.area) }})</td>
          <td style="text-align:right"><button class="btn sm ghost icon" :disabled="running(s)" :title="running(s) ? 'Stop the server to delete one claim (or delete all of a player\\'s claims above)' : 'Delete claim'" @click="delClaim(c)"><ico n="trash"></ico></button></td>
        </tr>
      </table>
      <div v-else class="muted center" style="padding:14px">No claims yet.</div>
    </div>
    <f-settings v-if="ready" :s="s" :file="base + '/config.yml'" :fields="fields" title="GriefPrevention settings" icon="gear" reload="gpreload" :open="false"></f-settings>
  </div>`,
};

// ====================================================================== WorldEdit

export const WorldEditPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const files = ref([]);
    const over = ref(false);
    const isPlugin = computed(() => props.base.startsWith("plugins/"));
    const dir = computed(() => props.base + "/schematics");
    async function load() {
      try { files.value = ((await api.get(`/api/servers/${props.s.id}/files?path=${encodeURIComponent(dir.value)}`)).entries || []).filter(e => !e.dir); }
      catch { files.value = []; }
    }
    onMounted(load);
    async function upload(list) {
      list = [...list].filter(f => /\.(schem|schematic|litematic|nbt)$/i.test(f.name));
      if (!list.length) { errToast(new Error("Drop .schem or .schematic files."), "Wrong file type"); return; }
      try {
        await api.post(`/api/servers/${props.s.id}/files/mkdir`, { path: dir.value }).catch(() => { });
        await api.upload(`/api/servers/${props.s.id}/files/upload?path=${encodeURIComponent(dir.value)}`, list);
        sound.success(); toast("Added!", "Load one in the game with //schem load name"); load();
      } catch (e) { errToast(e, "Upload failed"); }
    }
    async function del(f) {
      if (!await confirmBox({ title: "Delete " + f.name + "?", ok: "Delete", danger: true })) return;
      try { await api.post(`/api/servers/${props.s.id}/files/delete`, { paths: [dir.value + "/" + f.name] }); load(); } catch (e) { errToast(e); }
    }
    return { files, over, isPlugin, upload, del, fmtBytes, ago, base: props.base,
      modFields: [
        { h: "Limits" },
        { k: "default-max-changed-blocks", n: "Blocks one command can change", d: "-1 = no limit", t: "num", min: -1 },
        { k: "max-changed-blocks", n: "Most blocks anyone can set as their limit", d: "-1 = no limit", t: "num", min: -1 },
        { k: "max-radius", n: "Biggest radius (spheres, cylinders...)", d: "-1 = no limit", t: "num", min: -1 },
        { k: "max-brush-radius", n: "Biggest brush", t: "num", min: 1 },
        { k: "max-super-pickaxe-size", n: "Biggest super pickaxe", t: "num", min: 1 },
        { k: "disallowed-blocks", n: "Blocks that can't be placed with WorldEdit", t: "csv", ph: "minecraft:tnt" },
        { h: "Tools" },
        { k: "wand-item", n: "Selection wand", d: "Left-click = corner 1, right-click = corner 2.", t: "text" },
        { k: "nav-wand-item", n: "Navigation wand", d: "Click to jump to where you look.", t: "text" },
        { k: "nav-wand-distance", n: "Navigation wand distance", t: "num", u: "blocks" },
        { k: "super-pickaxe-drop-items", n: "Super pickaxe drops items", t: "bool" },
        { h: "Undo & other" },
        { k: "history-size", n: "How many changes can be undone", t: "num", min: 1 },
        { k: "use-inventory", n: "Use blocks from the player's inventory", d: "Like survival: you need the blocks you place.", t: "bool" },
        { k: "log-commands", n: "Write every WorldEdit command to a log", t: "bool" },
        { k: "server-side-cui", n: "Show selections in the game", d: "Draws the selected area without a client mod.", t: "bool" },
      ],
      fields: [
        { h: "Limits" },
        { k: "limits.max-blocks-changed.default", n: "Blocks one command can change", d: "-1 = no limit", t: "num", min: -1 },
        { k: "limits.max-blocks-changed.maximum", n: "Most blocks anyone can set as their limit", d: "-1 = no limit", t: "num", min: -1 },
        { k: "limits.max-radius", n: "Biggest radius (spheres, cylinders...)", d: "-1 = no limit", t: "num", min: -1 },
        { k: "limits.max-brush-radius", n: "Biggest brush", t: "num", min: 1 },
        { k: "limits.max-super-pickaxe-size", n: "Biggest super pickaxe", t: "num", min: 1 },
        { k: "limits.disallowed-blocks", n: "Blocks that can't be placed with WorldEdit", t: "list", ph: "minecraft:tnt" },
        { h: "Tools" },
        { k: "wand-item", n: "Selection wand", d: "Left-click = corner 1, right-click = corner 2.", t: "text" },
        { k: "navigation-wand.item", n: "Navigation wand", d: "Click to jump to where you look.", t: "text" },
        { k: "navigation-wand.max-distance", n: "Navigation wand distance", t: "num", u: "blocks" },
        { k: "super-pickaxe.drop-items", n: "Super pickaxe drops items", t: "bool" },
        { h: "Undo & other" },
        { k: "history.size", n: "How many changes can be undone", t: "num", min: 1 },
        { k: "history.expiration", n: "Undo history is kept for", t: "num", u: "minutes", min: 1 },
        { k: "use-inventory.enable", n: "Use blocks from the player's inventory", d: "Like survival: you need the blocks you place.", t: "bool" },
        { k: "logging.log-commands", n: "Write every WorldEdit command to a log", t: "bool" },
        { k: "server-side-cui", n: "Show selections in the game", d: "Draws the selected area without a client mod.", t: "bool" },
        { k: "show-help-on-first-use", n: "Help for first-time users", t: "bool" },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="card">
      <div class="card-title"><ico n="book"></ico><h3>How to use it</h3></div>
      <div class="grid c2 small">
        <div><code>//wand</code> get the wooden axe, then click two corners</div><div><code>//set stone</code> fill the area</div>
        <div><code>//replace dirt grass_block</code> swap blocks</div><div><code>//undo</code> and <code>//redo</code></div>
        <div><code>//copy</code>, <code>//paste</code>, <code>//rotate 90</code></div><div><code>//sphere glass 10</code> shapes</div>
        <div><code>//schem save name</code> save a build</div><div><code>//schem load name</code> then <code>//paste</code></div>
      </div>
      <div class="hint mt8">Players need permissions like <code>worldedit.*</code> (give them with LuckPerms) or must be ops.</div>
    </div>
    <f-settings :s="s" :file="base + (isPlugin ? '/config.yml' : '/worldedit.properties')" :fields="isPlugin ? fields : modFields" title="WorldEdit settings" icon="gear" reload="we reload"></f-settings>
    <div class="card">
      <div class="card-title"><ico n="archive"></ico><h3>Saved builds (schematics)</h3></div>
      <label class="dropzone" :class="{over}" @dragover.prevent="over=true" @dragleave="over=false" @drop.prevent="over=false; upload($event.dataTransfer.files)">
        <mc n="writable_book" :s="30"></mc><div><b>Drop .schem files here</b> or click to choose</div>
        <input type="file" multiple hidden accept=".schem,.schematic" @change="upload($event.target.files); $event.target.value=''"></label>
      <div class="col gap6 mt12">
        <div class="frow" v-for="f in files" :key="f.name"><ico n="file"></ico><div class="grow"><b>{{ f.name }}</b><div class="tiny muted">{{ fmtBytes(f.size) }} · {{ ago(f.modified) }}</div></div>
          <button class="btn sm ghost icon" @click="del(f)"><ico n="trash"></ico></button></div>
        <div v-if="!files.length" class="muted center small" style="padding:8px">No saved builds yet.</div>
      </div>
    </div>
  </div>`,
};

// ====================================================================== Geyser

export const GeyserPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const port = ref(19132);
    const others = ref([]);
    onMounted(async () => {
      others.value = await otherPorts(props.s, { paper: "plugins/Geyser-Spigot/config.yml", purpur: "plugins/Geyser-Spigot/config.yml", fabric: "config/Geyser-Fabric/config.yml", neoforge: "config/Geyser-NeoForge/config.yml" },
        v => v?.bedrock?.port || 19132);
    });
    const clash = computed(() => others.value.filter(o => o.port === Number(port.value)));
    return { port, clash, openUrl,
      fields: [
        { h: "Joining" },
        { k: "bedrock.port", n: "Bedrock port", d: "Bedrock players connect to this port (UDP). Default 19132.", t: "num", min: 1, max: 65535 },
        { k: "bedrock.address", n: "Listen address", d: "0.0.0.0 = every network on this PC.", t: "text" },
        { k: "bedrock.clone-remote-port", n: "Use the Java port for Bedrock too", t: "bool" },
        { k: "java.auth-type", n: "Bedrock players need", t: "select", o: [["online", "A Java account (normal)"], ["floodgate", "Nothing extra (needs the Floodgate plugin)"], ["offline", "Nothing (only for offline servers)"]] },
        { h: "Server list" },
        { k: "motd.primary-motd", n: "Server name line 1", t: "text" },
        { k: "motd.secondary-motd", n: "Line 2", t: "text" },
        { k: "motd.passthrough-motd", n: "Use the Java server's message instead", t: "bool" },
        { k: "motd.max-players", n: "Max players shown", t: "num" },
        { k: "motd.passthrough-player-counts", n: "Show the real player count", t: "bool" },
        { h: "Gameplay" },
        { k: "gameplay.server-name", n: "Server name in the pause menu", t: "text" },
        { k: "gameplay.show-coordinates", n: "Show coordinates", t: "bool" },
        { k: "gameplay.command-suggestions", n: "Command suggestions", t: "bool" },
        { k: "gameplay.emotes-enabled", n: "Emotes", t: "bool" },
        { k: "gameplay.cooldown-type", n: "Attack cooldown shows as", t: "select", o: [["title", "Title"], ["actionbar", "Action bar"], ["crosshair", "Crosshair"], ["disabled", "Hidden"]] },
        { k: "gameplay.disable-bedrock-scaffolding", n: "Turn off Bedrock's scaffolding building", t: "bool" },
        { k: "gameplay.xbox-achievements-enabled", n: "Xbox achievements", t: "bool" },
        { k: "gameplay.nether-roof-workaround", n: "Allow going on the Nether roof", t: "bool" },
        { h: "Other" },
        { k: "log-player-ip-addresses", n: "Write players' internet addresses to the log", t: "bool" },
        { k: "notify-on-new-bedrock-update", n: "Tell me when Bedrock updates", t: "bool" },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="card">
      <div class="card-title"><mc n="slot_shield" :s="20"></mc><h3>How Bedrock players join</h3></div>
      <div class="col gap6 small">
        <div>1. On their phone, tablet, console or Windows Bedrock: <b>Play → Servers → Add server</b>.</div>
        <div>2. Server address: the same address Java players use (see the <b>Connect</b> tab). Port: <b>{{ port }}</b>.</div>
        <div>3. Playing with friends over the internet? Bedrock uses a <b>UDP</b> port, so the port has to be open for UDP too (or add a UDP tunnel in playit.gg).</div>
      </div>
      <div class="hint mt8">Want Bedrock players to join without a Java account? Install <a @click.prevent="openUrl('https://geysermc.org/download?project=floodgate')">Floodgate</a> and set "Bedrock players need" to "Nothing extra".</div>
    </div>
    <div class="callout warn" v-if="clash.length"><ico n="warning"></ico><div><b>{{ clash.map(c => c.name).join(', ') }}</b> also {{ clash.length > 1 ? 'use' : 'uses' }} Bedrock port {{ port }}. Two servers can't use the same port at the same time (the second one can freeze), so if they run together, give this one another port below (like {{ port + 1 }}).</div></div>
    <f-settings :s="s" :file="base + '/config.yml'" :fields="fields" title="Geyser settings" reload="geyser reload" note="Restart the server to use them." @loaded="v => port = v?.bedrock?.port || 19132"></f-settings>
    <div class="hint">Saving reloads Geyser, which disconnects the Bedrock players who are online.</div>
  </div>`,
};

// ====================================================================== Chunky

export const ChunkyPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const worlds = ref([]);
    const job = reactive({ world: "", shape: "square", radius: 2500, cx: 0, cz: 0, spawn: true });
    const prog = ref(null);
    const out = ref("");
    const busy = ref(false);
    let timer = null, lastN = 0, quiet = 0;
    const parse = t => {
      const m = t.match(/Task running for (\S+?)\.\s*Processed:\s*([\d,]+)\s*chunks\s*\(([\d.]+)%\)(?:,\s*ETA:\s*([\d:]+))?(?:,\s*Rate:\s*([\d.]+)\s*cps)?/i);
      return m ? { world: m[1], chunks: Number(m[2].replace(/,/g, "")), pct: Number(m[3]), eta: m[4], rate: m[5] } : null;
    };
    async function ask() { try { prog.value = parse(await run(props.s, "chunky progress")); } catch { prog.value = null; } }
    // While it works, Chunky prints its progress in the console every few seconds: read it from there instead of
    // sending commands (only ask Chunky directly when it has been quiet for a while, e.g. with "silent" on).
    async function progress() {
      if (!running(props.s)) { prog.value = null; return; }
      try {
        let seen = false;
        for (const l of await api.get(`/api/servers/${props.s.id}/console?after=${lastN}&max=400`) || []) {
          lastN = Math.max(lastN, l.n);
          const t = clean(l.s), m = parse(t);
          if (m) { prog.value = m; seen = true; }
          else if (/Task (finished|stopped|cancelled|paused) for|No tasks running/i.test(t)) {
            if (/finished/i.test(t) && prog.value) { sound.success(); toast("All chunks are made!", "", "success", "check"); }
            prog.value = null; seen = true;
          }
        }
        if (seen) quiet = 0; else if (prog.value && ++quiet >= 6) { quiet = 0; await ask(); }
      } catch { }
    }
    onMounted(async () => {
      worlds.value = await worldNames(props.s);
      job.world = worlds.value[0] || "world";
      try { const c = await api.get(`/api/servers/${props.s.id}/console?max=1`); lastN = c?.[0]?.n || 0; } catch { }
      if (running(props.s)) await ask();
      timer = setInterval(progress, 2000);
    });
    onBeforeUnmount(() => clearInterval(timer));
    const chunks = computed(() => { const side = Math.ceil(job.radius * 2 / 16); return job.shape === "circle" ? Math.round(side * side * Math.PI / 4) : side * side; });
    const time = computed(() => { const sec = chunks.value / 150; return sec < 90 ? Math.round(sec) + " seconds" : sec < 5400 ? Math.round(sec / 60) + " minutes" : (sec / 3600).toFixed(1) + " hours"; });
    async function start() {
      busy.value = true;
      try {
        const cmds = [`chunky world ${job.world}`, `chunky shape ${job.shape}`, job.spawn ? "chunky spawn" : `chunky center ${Number(job.cx) || 0} ${Number(job.cz) || 0}`, `chunky radius ${Number(job.radius) || 1000}`, "chunky start"];
        let t = "";
        for (const c of cmds) t = await run(props.s, c);
        if (/confirm/i.test(t)) t = await run(props.s, "chunky confirm");
        out.value = t; sound.success();
        await wait(800); ask();
      } catch (e) { errToast(e); }
      finally { busy.value = false; }
    }
    async function act(a) {
      try {
        let t = await run(props.s, "chunky " + a);
        if (a === "cancel" && /confirm/i.test(t)) t = await run(props.s, "chunky confirm");
        out.value = t; await wait(500); ask();
      } catch (e) { errToast(e); }
    }
    return { worlds, job, prog, out, busy, chunks, time, start, act, running, fmtNum, isPlugin: computed(() => props.base.startsWith("plugins/")),
      modFields: [
        { k: "continueOnRestart", n: "Keep going after a restart", t: "bool" },
        { k: "silent", n: "Don't print progress in the console", t: "bool" },
        { k: "updateInterval", n: "Progress messages every", t: "num", u: "seconds", min: 1 },
        { k: "forceLoadExistingChunks", n: "Also load chunks that already exist", d: "Slower; useful to update old chunks.", t: "bool" },
      ],
      fields: [
        { k: "continue-on-restart", n: "Keep going after a restart", t: "bool" },
        { k: "silent", n: "Don't print progress in the console", t: "bool" },
        { k: "update-interval", n: "Progress messages every", t: "num", u: "seconds", min: 1 },
        { k: "force-load-existing-chunks", n: "Also load chunks that already exist", d: "Slower; useful to update old chunks.", t: "bool" },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="callout"><ico n="zap"></ico><div>Chunky makes the world's land <b>ahead of time</b>, so exploring doesn't lag the server. Run it once before players start (or at night).</div></div>
    <f-need-run :s="s" what="make chunks"></f-need-run>
    <div class="card" v-if="prog">
      <div class="card-title"><spinner></spinner><h3>Making chunks in {{ prog.world }}</h3></div>
      <div class="progress striped"><div :style="{width: prog.pct + '%'}"></div></div>
      <div class="row mt8 small"><b>{{ prog.pct.toFixed(1) }}%</b><span class="muted">{{ fmtNum(prog.chunks) }} chunks</span><span class="muted" v-if="prog.rate">{{ prog.rate }} per second</span><span class="muted" v-if="prog.eta">{{ prog.eta }} left</span><span class="grow"></span>
        <button class="btn sm" @click="act('pause')"><ico n="stop"></ico> Pause</button><button class="btn sm ghost" @click="act('cancel')"><ico n="x"></ico> Cancel</button></div>
    </div>
    <div class="card">
      <div class="card-title"><mc n="grass_block" :s="20"></mc><h3>Make chunks</h3><button class="btn sm ghost" :disabled="!running(s)" @click="act('continue')" title="Go on with a paused job"><ico n="play"></ico> Continue a paused job</button></div>
      <div class="grid c3">
        <div class="field"><label>World</label><select class="select sm" v-model="job.world"><option v-for="w in worlds" :key="w" :value="w">{{ w }}</option></select></div>
        <div class="field"><label>Shape</label><div class="seg"><button :class="{on: job.shape==='square'}" @click="job.shape='square'">Square</button><button :class="{on: job.shape==='circle'}" @click="job.shape='circle'">Circle</button></div></div>
        <div class="field"><label>Radius: {{ fmtNum(job.radius) }} blocks</label><range-slider v-model="job.radius" :min="250" :max="20000" :step="250"></range-slider></div>
      </div>
      <div class="row wrap mt12">
        <label class="row"><toggle v-model="job.spawn"></toggle><span>Around the world's spawn</span></label>
        <template v-if="!job.spawn"><span class="small muted">Center</span><input class="input sm" type="number" v-model.number="job.cx" placeholder="x" style="width:100px"><input class="input sm" type="number" v-model.number="job.cz" placeholder="z" style="width:100px"></template>
        <span class="grow"></span>
        <span class="small muted">≈ {{ fmtNum(chunks) }} chunks · about {{ time }}</span>
        <button class="btn primary" :class="{busy}" :disabled="!running(s) || !!prog" @click="start"><ico n="play"></ico> Start</button>
      </div>
      <f-out :text="out" @close="out=''"></f-out>
    </div>
    <f-settings :s="s" :file="base + (isPlugin ? '/config.yml' : '/config.json')" :fields="isPlugin ? fields : modFields" title="Chunky settings" icon="gear" reload="chunky reload" :open="false"></f-settings>
  </div>`,
};

// ====================================================================== BlueMap

const MAP_FIELDS = [
  { k: "name", n: "Map name", t: "text" },
  { k: "sorting", n: "Order in the map list", t: "num" },
  { k: "sky-color", n: "Sky color", t: "color" },
  { k: "void-color", n: "Void color", t: "color" },
  { k: "ambient-light", n: "Brightness", d: "0 = dark, 1 = fully lit", t: "num", min: 0, max: 1, step: 0.05 },
  { k: "remove-caves-below-y", n: "Hide caves below height", t: "num" },
  { k: "min-inhabited-time", n: "Only draw chunks players were in for", d: "In ticks (20 = 1 second). 0 = draw everything.", t: "num", min: 0 },
  { k: "render-edges", n: "Draw the edges of the world", t: "bool" },
  { k: "enable-hires", n: "Detailed close-up view", d: "Off = only the far-away view (saves space).", t: "bool" },
  { k: "enable-perspective-view", n: "3D view", t: "bool" },
  { k: "enable-flat-view", n: "Flat view", t: "bool" },
  { k: "enable-free-flight-view", n: "Free flight view", t: "bool" },
];

export const BlueMapPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const core = ref(null);
    const port = ref(8100);
    const maps = ref([]);
    const map = ref(null);
    const out = ref("");
    const accepting = ref(false);
    async function loadCore() { try { core.value = (await cfgGet(props.s, props.base + "/core.conf")).values || {}; } catch { core.value = {}; } }
    async function loadMaps() { try { maps.value = ((await cfgDir(props.s, props.base + "/maps", ".conf")).files || []).map(f => ({ id: f.name.replace(/\.conf$/i, ""), file: f.name, v: f.values })); } catch { } }
    async function loadPort() { try { port.value = (await cfgGet(props.s, props.base + "/webserver.conf")).values?.port || 8100; } catch { } }
    onMounted(() => { loadCore(); loadMaps(); loadPort(); });
    async function accept() {
      if (!await confirmBox({ title: "Let BlueMap download Minecraft's textures?", text: "BlueMap needs the block textures from Minecraft itself, which it downloads from Mojang. By turning this on you accept Minecraft's EULA (aka.ms/MinecraftEULA).", ok: "I accept" })) return;
      accepting.value = true;
      try {
        await cfgSet(props.s, props.base + "/core.conf", [{ path: ["accept-download"], value: true }]);
        if (running(props.s)) out.value = await run(props.s, "bluemap reload", true, 8000);
        await loadCore(); sound.success(); toast("Done!", running(props.s) ? "BlueMap is starting to draw the map." : "BlueMap draws the map when the server starts.");
      } catch (e) { errToast(e); }
      finally { accepting.value = false; }
    }
    async function cmd(c, wait_ = 4000) { try { out.value = await run(props.s, c, true, wait_); } catch (e) { errToast(e); } }
    async function purge(m) {
      if (!await confirmBox({ title: "Draw " + (m.v.name || m.id) + " again from scratch?", text: "Its picture is deleted and drawn again (this takes a while).", ok: "Redraw", danger: true })) return;
      await cmd("bluemap purge " + m.id, 5000);
      await cmd("bluemap update " + m.id);
    }
    const openMap = () => openUrl("http://localhost:" + port.value);
    return { core, port, maps, map, out, accepting, accept, cmd, purge, openMap, running, MAP_FIELDS, loadMaps,
      coreFields: [
        { k: "render-thread-count", n: "Drawing threads", d: "More = faster drawing but more CPU.", t: "num", min: 1, max: 16 },
        { k: "update-cooldown", n: "Wait before drawing changes", t: "num", u: "seconds", min: 1 },
        { k: "full-update-interval", n: "Check the whole world every", t: "num", u: "minutes", min: 1 },
        { k: "scan-for-mod-resources", n: "Use textures from mods", t: "bool" },
        { k: "metrics", n: "Send anonymous usage numbers to BlueMap", t: "bool" },
      ],
      webFields: [
        { k: "enabled", n: "Built-in website", d: "Off = you host the map files yourself.", t: "bool" },
        { k: "port", n: "Website port", d: "Open http://localhost:port in a browser.", t: "num", min: 1, max: 65535 },
      ],
      pluginFields: [
        { k: "live-player-markers", n: "Show players on the map", t: "bool" },
        { k: "hide-vanished", n: "Hide vanished players", t: "bool" },
        { k: "hide-invisible", n: "Hide invisible players", t: "bool" },
        { k: "hide-sneaking", n: "Hide sneaking players", t: "bool" },
        { k: "hide-different-world", n: "Only show players in the same world", t: "bool" },
        { k: "skin-download", n: "Show players' skins", t: "bool" },
        { k: "player-render-limit", n: "Hide players when more than", d: "-1 = always show", t: "num", min: -1 },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="callout warn" v-if="core && core['accept-download'] !== true"><ico n="warning"></ico>
      <div class="grow"><b>BlueMap can't draw yet.</b> It needs to download Minecraft's block textures first.</div>
      <button class="btn sm gold" :class="{busy: accepting}" @click="accept">Allow the download</button></div>
    <div class="card">
      <div class="card-title"><ico n="map"></ico><h3>Your world map</h3>
        <button class="btn sm ghost" :disabled="!running(s)" @click="cmd('bluemap')"><ico n="info"></ico> Status</button>
        <button class="btn sm primary pc-only" :disabled="!running(s)" @click="openMap"><ico n="external"></ico> Open the map</button></div>
      <div class="small muted">The map is a website at <code>http://localhost:{{ port }}</code> on this PC. Friends on the same Wi-Fi use this PC's address instead of localhost.</div>
      <f-out :text="out" @close="out=''"></f-out>
    </div>
    <div class="card">
      <div class="card-title"><ico n="world"></ico><h3>Maps</h3><button class="btn sm ghost" @click="loadMaps"><ico n="refresh"></ico></button></div>
      <div class="fgrid2">
        <div class="frow" v-for="m in maps" :key="m.id">
          <span class="swatch" :style="{background: m.v['sky-color'] || '#7dabff'}"></span>
          <div class="grow" style="min-width:0"><b class="ellipsis">{{ m.v.name || m.id }}</b><div class="tiny muted">{{ m.v.world }} · {{ (m.v.dimension || '').replace('minecraft:', '') }}</div></div>
          <button class="btn sm ghost icon" :disabled="!running(s)" title="Draw changes now" @click="cmd('bluemap update ' + m.id)"><ico n="refresh"></ico></button>
          <button class="btn sm ghost icon" :disabled="!running(s)" title="Redraw from scratch" @click="purge(m)"><ico n="trash"></ico></button>
          <button class="btn sm" @click="map = m"><ico n="edit"></ico> Edit</button>
        </div>
      </div>
      <div v-if="!maps.length" class="muted center small" style="padding:10px">Start the server once and BlueMap makes a map for every world.</div>
    </div>
    <f-settings :s="s" :file="base + '/plugin.conf'" :fields="pluginFields" title="Players on the map" icon="users" reload="bluemap reload" :open="false"></f-settings>
    <f-settings :s="s" :file="base + '/webserver.conf'" :fields="webFields" title="Website" icon="globe" reload="bluemap reload" :open="false"></f-settings>
    <f-settings :s="s" :file="base + '/core.conf'" :fields="coreFields" title="Drawing" icon="cpu" reload="bluemap reload" :open="false"></f-settings>
    <modal v-if="map" :title="'Map: ' + (map.v.name || map.id)" icon="map" wide @close="map=null">
      <f-settings :s="s" :file="base + '/maps/' + map.file" :fields="MAP_FIELDS" title="Map settings" reload="bluemap reload" @saved="loadMaps"></f-settings>
    </modal>
  </div>`,
};

// ====================================================================== Simple Voice Chat

export const VoiceChatPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const port = ref(24454);
    const others = ref([]);
    onMounted(async () => {
      others.value = await otherPorts(props.s, { plugins: "plugins/voicechat/voicechat-server.properties", mods: "config/voicechat/voicechat-server.properties" }, v => v?.port || 24454);
    });
    const clash = computed(() => others.value.filter(o => o.port === Number(port.value)));
    return { port, clash, openUrl,
      fields: [
        { h: "Connection" },
        { k: "port", n: "Voice port", d: "Players' voice goes through this UDP port. Default 24454.", t: "num", min: 1, max: 65535 },
        { k: "bind_address", n: "Listen address", d: "Empty = every network on this PC.", t: "text" },
        { k: "voice_host", n: "Address players connect to", d: "Leave empty unless voice doesn't connect through a tunnel (then put the tunnel's address:port).", t: "text" },
        { h: "Talking" },
        { k: "max_voice_distance", n: "Players hear each other up to", t: "num", u: "blocks", min: 1 },
        { k: "whisper_distance", n: "Whispers reach", t: "num", u: "blocks", min: 1 },
        { k: "enable_groups", n: "Voice groups", d: "Talk with your group from anywhere.", t: "bool" },
        { k: "broadcast_range", n: "Broadcast range", d: "-1 = like normal talking", t: "num" },
        { k: "allow_recording", n: "Allow recording", t: "bool" },
        { k: "force_voice_chat", n: "Players must have the mod", d: "Players without voice chat get kicked.", t: "bool" },
        { k: "spectator_interaction", n: "Spectators can talk to players", t: "bool" },
        { h: "Sound quality" },
        { k: "codec", n: "Voice codec", t: "select", o: [["VOIP", "Voice (best for talking)"], ["AUDIO", "Audio (music quality)"], ["RESTRICTED_LOWDELAY", "Low delay"]] },
        { k: "mtu_size", n: "Packet size", d: "Lower it if voice cuts out.", t: "num" },
        { k: "keep_alive", n: "Keep-alive", t: "num", u: "ms" },
        { k: "login_timeout", n: "Connect timeout", t: "num", u: "ms" },
      ] };
  },
  template: `
  <div class="col gap16">
    <div class="card">
      <div class="card-title"><mc n="note_block" :s="20"></mc><h3>Players need the mod too</h3></div>
      <div class="small col gap6">
        <div>Each player installs <a @click.prevent="openUrl('https://modrinth.com/plugin/simple-voice-chat')">Simple Voice Chat</a> in their game (Fabric, Forge, NeoForge or Quilt), then presses <b>V</b> in the game for the voice menu.</div>
        <div>Playing over the internet? The voice port is <b>UDP</b>: open it on the router, or add a UDP tunnel in playit.gg and put the tunnel's address in "Address players connect to".</div>
      </div>
    </div>
    <div class="callout warn" v-if="clash.length"><ico n="warning"></ico><div><b>{{ clash.map(c => c.name).join(', ') }}</b> also {{ clash.length > 1 ? 'use' : 'uses' }} voice port {{ port }}. Two servers can't use the same port at the same time, so if they run together, give this one another port below (like {{ port + 1 }}).</div></div>
    <f-settings :s="s" :file="base + '/voicechat-server.properties'" :fields="fields" title="Voice chat settings" note="Restart the server to use them." @loaded="v => port = v?.port || 24454"></f-settings>
  </div>`,
};

// ====================================================================== spark

export const SparkPage = {
  props: { s: Object, base: String },
  components: LIB,
  setup(props) {
    const stats = ref(null);
    const out = ref("");
    const busy = ref("");
    const prof = reactive({ on: false, seconds: 60 });
    let timer = null, rcon = null;
    const nums = line => (line || "").replace(/\*/g, "").match(/-?\d+(\.\d+)?/g)?.map(Number) || [];
    async function tps(manual = true) {
      if (!running(props.s)) { stats.value = null; return; }
      try {
        let t = "";
        if (rcon !== false) { t = await run(props.s, "spark tps"); rcon = /TPS/i.test(t); }
        // spark answered later (not through RCON): read its answer from the console, but only when asked,
        // so an open page doesn't fill the console with reports
        if (!rcon) { if (!manual && stats.value) return; t = await run(props.s, "spark tps", true, 2500); }
        // (on mod servers each line starts with "System chat: " before spark's ⚡ tag)
        const lines = t.split("\n").map(l => l.replace(/^.*?\[⚡\]\s*/, "").trim());
        const after = re => { const i = lines.findIndex(l => re.test(l)); return i >= 0 ? lines.slice(i + 1, i + 3) : []; };
        const tp = nums(after(/TPS from/i)[0]);
        const tick = (after(/Tick durations/i)[0] || "").split(";")[0];
        const cpu = after(/CPU usage/i);
        const tk = nums(tick);
        stats.value = { tps: tp, mspt: tk.length >= 4 ? { min: tk[0], med: tk[1], p95: tk[2], max: tk[3] } : null, cpuSys: nums(cpu.find(l => /system/i.test(l)) || cpu[0])[0], cpuProc: nums(cpu.find(l => /process/i.test(l)) || cpu[1])[0] };
      } catch { }
    }
    onMounted(() => { tps(); timer = setInterval(() => tps(false), 10000); });
    onBeforeUnmount(() => clearInterval(timer));
    async function cmd(c, label, w = 6000) {
      busy.value = label;
      try {
        const r = await run(props.s, c, true, w);
        const url = r.match(/https:\/\/spark\.lucko\.me\/\S+/)?.[0];
        out.value = r;
        if (url) { openUrl(url); toast("Opening the report", url, "info", "external"); }
        return r;
      } catch (e) { errToast(e); }
      finally { busy.value = ""; }
    }
    async function upload(c, label, w) {
      if (!await confirmBox({ title: label + "?", text: "spark uploads the report to its website (spark.lucko.me) and opens it in your browser. Anyone with the link can see it.", ok: "Make report" })) return;
      cmd(c, label, w);
    }
    async function startProf() { await cmd(`spark profiler start --timeout ${prof.seconds}`, "start", 3000); prof.on = true; setTimeout(() => prof.on = false, prof.seconds * 1000); }
    const color = v => v >= 19 ? "var(--green-l)" : v >= 15 ? "var(--gold)" : "var(--red)";
    return { stats, out, busy, prof, tps, cmd, upload, startProf, color, running, builtIn: ["paper", "purpur", "folia"].includes(props.s.type),
      fields: [{ k: "backgroundProfiler", n: "Always-on light profiler", d: "Records a little all the time, so reports can show what happened before you started one.", t: "bool" }] };
  },
  template: `
  <div class="col gap16">
    <div class="callout good" v-if="builtIn"><ico n="check"></ico><div>spark comes <b>built into</b> {{ s.typeName }} - nothing to install.</div></div>
    <f-need-run :s="s" what="see how the server is doing"></f-need-run>
    <div class="grid c4" v-if="stats">
      <div class="tile"><div class="k"><ico n="zap"></ico> TPS now</div><div class="v" :style="{color: color(stats.tps[0])}">{{ stats.tps[0] ?? '-' }}<small>/20</small></div></div>
      <div class="tile"><div class="k"><ico n="clock"></ico> TPS 15 min</div><div class="v" :style="{color: color(stats.tps[4] ?? stats.tps[stats.tps.length-1])}">{{ stats.tps[4] ?? '-' }}</div></div>
      <div class="tile"><div class="k"><ico n="chart"></ico> Tick time</div><div class="v">{{ stats.mspt?.med ?? '-' }}<small> ms</small></div><div class="tiny muted">slowest {{ stats.mspt?.max ?? '-' }} ms · 50 ms = lag</div></div>
      <div class="tile"><div class="k"><ico n="cpu"></ico> CPU</div><div class="v">{{ stats.cpuProc ?? '-' }}<small>%</small></div><div class="tiny muted">whole PC {{ stats.cpuSys ?? '-' }}%</div></div>
    </div>
    <div class="card">
      <div class="card-title"><ico n="chart"></ico><h3>Find out what's lagging</h3><button class="btn sm ghost" :disabled="!running(s)" @click="tps(true)"><ico n="refresh"></ico></button></div>
      <div class="col gap12">
        <div class="row wrap"><b class="grow">Profiler</b><span class="small muted">Record for</span>
          <select class="select sm" v-model.number="prof.seconds" style="width:120px"><option :value="30">30 seconds</option><option :value="60">1 minute</option><option :value="300">5 minutes</option><option :value="600">10 minutes</option></select>
          <button class="btn sm primary" :disabled="!running(s) || prof.on" @click="startProf"><ico n="play"></ico> Start</button>
          <button class="btn sm" :disabled="!running(s)" :class="{busy: busy==='stop'}" @click="upload('spark profiler stop', 'Stop and open the report', 20000)"><ico n="stop"></ico> Stop & see report</button></div>
        <div class="hint">Records what the server spends its time on. Start it, play normally (or wait for the lag), then stop it to see the report.</div>
        <div class="row wrap"><button class="btn sm ghost" :disabled="!running(s)" :class="{busy: busy==='gc'}" @click="cmd('spark gc', 'gc', 3000)"><ico n="ram"></ico> Memory clean-ups</button>
          <button class="btn sm ghost" :disabled="!running(s)" :class="{busy: busy==='health'}" @click="upload('spark health', 'Full health report', 15000)"><ico n="heart"></ico> Full health report</button>
          <button class="btn sm ghost" :disabled="!running(s)" :class="{busy: busy==='heap'}" @click="upload('spark heapsummary', 'Memory report', 20000)"><ico n="archive"></ico> What's using memory</button></div>
      </div>
      <f-out :text="out" @close="out=''"></f-out>
    </div>
    <f-settings :s="s" :file="base + '/config.json'" :fields="fields" title="spark settings" icon="gear" note="Restart the server to use them." :open="false"></f-settings>
  </div>`,
};
