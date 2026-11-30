import { store, api, on } from "../api.js";
import { go, ago, errToast, toast, sound, confetti, copy, fmtTicks, fmtDistance, fmtNum, titleCase, stripNs, dimInfo, GAMEMODES, DIMENSIONS } from "../util.js";
import { confirmBox, promptBox, itemName, iconIds } from "../components.js";
import { EFFECTS, effectInfo } from "../data.js";

const { ref, computed, reactive, watch, onMounted, onBeforeUnmount } = Vue;

function useLang(ver, serverId) {
  if (!store.lang[ver]) {
    store.lang[ver] = {};
    api.get(`/api/servers/${serverId}/lang`).then(d => store.lang[ver] = d || {}).catch(() => {});
  }
  return computed(() => store.lang[ver] || {});
}
function roman(n) { return ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"][n] || String(n); }

// ------------------------------------------------------------------ player list
const PlayerList = {
  props: { s: Object },
  setup(props) {
    const data = ref(null);
    const lists = ref(null);
    const filter = ref("all");
    const q = ref("");
    const addName = reactive({ whitelist: "", ops: "", banned: "" });
    async function load() {
      try {
        const [d, l] = await Promise.all([api.get(`/api/servers/${props.s.id}/players`), api.get(`/api/servers/${props.s.id}/lists`)]);
        data.value = d; lists.value = l;
      } catch (e) { errToast(e); }
    }
    onMounted(load);
    watch(() => props.s.players.map(p => p.name).join(","), load);
    const players = computed(() => {
      let l = data.value?.players || [];
      if (filter.value === "online") l = l.filter(p => p.online);
      if (filter.value === "ops") l = l.filter(p => p.op);
      if (filter.value === "banned") l = l.filter(p => p.banned);
      if (q.value) l = l.filter(p => (p.name || "").toLowerCase().includes(q.value.toLowerCase()));
      return l;
    });
    async function listAction(list, name, action) {
      if (!name?.trim()) return;
      try {
        await api.post(`/api/servers/${props.s.id}/lists/${list}`, { name: name.trim(), action });
        sound.pop();
        if (action === "add") addName[list] = "";
        setTimeout(load, 400);
      } catch (e) { errToast(e); }
    }
    function open(p) { go("server", props.s.id, "players", p.uuid || p.name); }
    return { data, lists, filter, q, players, open, ago, listAction, addName };
  },
  template: `
  <div class="col gap16">
    <div class="row wrap">
      <div class="seg">
        <button :class="{on: filter==='all'}" @click="filter='all'">Everyone</button>
        <button :class="{on: filter==='online'}" @click="filter='online'"><span class="status-dot running"></span> Online</button>
        <button :class="{on: filter==='ops'}" @click="filter='ops'"><mc n="golden_helmet" :s="14"></mc> Operators</button>
        <button :class="{on: filter==='banned'}" @click="filter='banned'"><mc n="barrier" :s="14"></mc> Banned</button>
      </div>
      <div class="input-icon" style="width:240px"><ico n="search"></ico><input class="input sm" v-model="q" placeholder="Find a player..."></div>
    </div>
    <empty-state v-if="data && !players.length" art="steve" title="No players here yet" :text="s.status==='running' ? 'When someone joins, they show up here with their stats and inventory.' : 'Start the server and invite your friends!'"></empty-state>
    <div class="player-grid" v-else>
      <div v-for="p in players" :key="p.uuid || p.name" class="player-card" @click="open(p)">
        <player-head :name="p.name" :size="44"></player-head>
        <div class="grow" style="min-width:0">
          <div class="pname ellipsis">{{ p.name }}</div>
          <div class="row gap4 mt4" style="flex-wrap:wrap">
            <span class="badge green" v-if="p.online">● Online</span><span class="tiny faint" v-else>{{ ago(p.lastSeen) }}</span>
            <span class="badge gold" v-if="p.op" title="Operator"><mc n="golden_helmet" :s="14"></mc></span>
            <span class="badge red" v-if="p.banned">Banned</span>
          </div>
        </div>
      </div>
    </div>

    <div class="grid c3 mt8" v-if="lists">
      <div class="card" v-for="L in [{k:'whitelist', n:'Whitelist', em:'paper', d: s.whitelist ? 'Whitelist is ON - only these players can join.' : 'Whitelist is OFF (turn it on in Settings).'}, {k:'ops', n:'Operators', em:'golden_helmet', d:'Operators can use cheats and admin commands.'}, {k:'banned', n:'Banned players', em:'barrier', d:'These players cannot join.'}]" :key="L.k">
        <div class="card-title"><mc :n="L.em" :s="20"></mc><h3>{{ L.n }}</h3><span class="badge">{{ (lists[L.k]||[]).length }}</span></div>
        <p class="hint mb12">{{ L.d }}</p>
        <div class="input-group mb12"><input class="input sm" v-model="addName[L.k]" placeholder="Player name" @keydown.enter="listAction(L.k, addName[L.k], 'add')"><button class="btn sm primary" @click="listAction(L.k, addName[L.k], 'add')"><ico n="plus"></ico></button></div>
        <div class="col gap4" style="max-height:220px;overflow:auto">
          <div v-for="e in lists[L.k]" :key="e.uuid || e.name" class="row" style="padding:4px 2px">
            <player-head :name="e.name" :size="24"></player-head><span class="grow bold small ellipsis">{{ e.name }}</span>
            <button class="btn sm ghost icon" title="Remove" @click="listAction(L.k, e.name, 'remove')"><ico n="x"></ico></button>
          </div>
          <div class="tiny faint" v-if="!(lists[L.k]||[]).length">Empty</div>
        </div>
      </div>
    </div>
  </div>`,
};

// ------------------------------------------------------------------ player detail
const PlayerDetail = {
  props: { s: Object, pid: String },
  setup(props) {
    const p = ref(null);
    const loading = ref(true);
    const tab = ref("inventory");
    const tip = ref(null);
    const picked = ref(null);
    const give = reactive({ item: "", count: 1, picked: null, sel: 0 });   // picked: the id chosen from the search list
    const giveFocus = ref(false);
    const eff = reactive({ effect: "speed", level: 1, seconds: 60 });
    const tp = reactive({ x: 0, y: 64, z: 0, dimension: "minecraft:overworld", target: "" });
    const edit = reactive({ health: 20, food: 20, saturation: 5, xpLevel: 0, xpProgress: 0 });
    const editing = ref(false);
    const statCat = ref("minecraft:custom");
    const statQ = ref("");
    const lang = useLang(props.s.mcVersion, props.s.id);
    let timer;

    const isUuid = /^[0-9a-f]{8}-[0-9a-f]{4}-/i.test(props.pid);
    async function load(silent) {
      if (!silent) loading.value = true;
      try {
        const qs = isUuid ? "uuid=" + encodeURIComponent(props.pid) : "name=" + encodeURIComponent(props.pid);
        const d = await api.get(`/api/servers/${props.s.id}/players/detail?${qs}`);
        p.value = d;
        if (!editing.value) {
          edit.health = d.health ?? 20; edit.food = d.food ?? 20; edit.saturation = d.saturation ?? 5;
          edit.xpLevel = d.xpLevel ?? 0; edit.xpProgress = d.xpProgress ?? 0;
        }
        if (!silent && d.pos) { tp.x = Math.floor(d.pos[0]); tp.y = Math.floor(d.pos[1]); tp.z = Math.floor(d.pos[2]); tp.dimension = d.dimension; }
      } catch (e) { if (!silent) errToast(e, "Could not load the player"); }
      finally { loading.value = false; }
    }
    // every real item, so the search only offers things that can be given
    const itemIds = ref(null);
    watch(() => store.icons?.id, () => { iconIds().then(s => { if (s) itemIds.value = s; }); }, { immediate: true });
    async function retryIcons() {
      store.icons = { ...store.icons, failed: null, building: true, progress: 0 };
      try { await api.post("/api/icons/retry"); } catch (e) { errToast(e); }
    }
    onMounted(() => {
      load();
      timer = setInterval(() => { if (p.value?.online && p.value?.source === "live" && !document.hidden) load(true); }, 3000);
    });
    onBeforeUnmount(() => clearInterval(timer));

    const name = computed(() => p.value?.name || props.pid);
    const online = computed(() => p.value?.online && props.s.status === "running");
    const live = computed(() => online.value && p.value?.canCommand);
    const others = computed(() => (props.s.players || []).filter(o => o.name !== name.value));
    const dim = computed(() => dimInfo(p.value?.dimension));

    async function act(action, extra = {}, okText) {
      try {
        const r = await api.post(`/api/servers/${props.s.id}/players/action`, { name: name.value, action, ...extra });
        sound.pop();
        if (okText) toast(okText, r.result || "", "success", "check", 3000);
        setTimeout(() => load(true), 350);
        return r;
      } catch (e) { errToast(e, "That didn't work"); }
    }
    async function offlineEdit(changes, okText = "Saved!") {
      try {
        await api.post(`/api/servers/${props.s.id}/players/edit`, { uuid: p.value.uuid, changes });
        sound.success();
        toast(okText, "The changes apply when " + name.value + " joins next time.", "success", "save", 3500);
        editing.value = false;
        load(true);
      } catch (e) { errToast(e, "Could not save"); }
    }
    const fun = [
      { a: "smite", l: "Smite", i: "trident", t: "Lightning strikes!" }, { a: "launch", l: "Launch", i: "firework_rocket", t: "To the moon!" },
      { a: "fireworks", l: "Fireworks", i: "firework_star", t: "Boom!" }, { a: "glow", l: "Glow", i: "glow_ink_sac", t: "Shiny!" },
      { a: "speed", l: "Speed", i: "sugar", t: "Zoom zoom" }, { a: "fly", l: "Super jump", i: "rabbit_foot", t: "Boing!" },
      { a: "cake", l: "Give cake", i: "cake", t: "Party time" }, { a: "starterKit", l: "Starter kit", i: "bundle", t: "Tools + food given" },
    ];
    async function funAct(f) { const r = await act(f.a, {}, f.t); if (r && (f.a === "fireworks" || f.a === "launch")) confetti(); }

    async function setHealth() {
      if (live.value) act("setHealth", { value: edit.health }, "Health set to " + edit.health);
      else offlineEdit({ health: edit.health });
    }
    async function setXp() {
      if (live.value) act("setXpLevel", { value: edit.xpLevel }, "XP level set to " + edit.xpLevel);
      else offlineEdit({ xpLevel: edit.xpLevel, xpProgress: edit.xpProgress });
    }
    function setFood() { offlineEdit({ food: edit.food, saturation: edit.saturation }); }
    function setGamemode(g) {
      if (live.value) act("gamemode", { value: g.key }, "Game mode: " + g.name);
      else offlineEdit({ gamemode: g.id });
    }
    function teleport() {
      if (live.value) act("tp", { x: tp.x, y: tp.y, z: tp.z, dimension: tp.dimension }, `Teleported to ${tp.x} ${tp.y} ${tp.z}`);
      else offlineEdit({ pos: [Number(tp.x) + 0.5, Number(tp.y), Number(tp.z) + 0.5], dimension: tp.dimension }, "Position saved");
    }
    async function kick() {
      const r = await promptBox({ title: "Kick " + name.value + "?", label: "Reason (optional)", value: "Kicked by an admin", ok: "Kick" });
      if (r !== null) act("kick", { reason: r }, name.value + " was kicked");
    }
    async function ban() {
      const r = await promptBox({ title: "Ban " + name.value + "?", label: "Reason", value: "Banned by an admin", ok: "Ban" });
      if (r !== null) act("ban", { reason: r }, name.value + " was banned");
    }
    async function kill() { if (await confirmBox({ title: "Kill " + name.value + "?", text: "They respawn at their spawn point (and may drop their items).", ok: "Kill", danger: true })) act("kill", {}, "Eliminated"); }
    async function message() {
      const m = await promptBox({ title: "Message " + name.value, label: "Private message", ok: "Send" });
      if (m) act("message", { text: m }, "Message sent");
    }
    async function clearInv() {
      if (!await confirmBox({ title: "Clear inventory?", text: "This deletes every item " + name.value + " is carrying.", ok: "Clear", danger: true })) return;
      if (live.value) act("clear", {}, "Inventory cleared"); else offlineEdit({ clearInventory: true }, "Inventory cleared");
    }
    async function listToggle(list, add) {
      try { await api.post(`/api/servers/${props.s.id}/lists/${list}`, { name: name.value, action: add ? "add" : "remove" }); sound.pop(); setTimeout(() => load(true), 400); }
      catch (e) { errToast(e); }
    }
    function giveItem() {
      if (!give.item.trim()) return;
      const id = resolveItem(give.item);
      act("give", { item: id, count: give.count }, `Gave ${give.count}× ${itemName(id, lang.value)}`);
    }
    function giveEffect() { act("effect", { effect: eff.effect, level: eff.level, seconds: eff.seconds }, effectInfo(eff.effect).name + " given"); }

    // inventory helpers
    const inv = computed(() => {
      const m = {};
      for (const it of p.value?.inventory || []) m[it.slot] = it;
      return m;
    });
    const ender = computed(() => { const m = {}; for (const it of p.value?.enderChest || []) m[it.slot] = it; return m; });
    const allItemIds = computed(() => [...new Set([...(p.value?.inventory || []), ...(p.value?.enderChest || []), ...Object.values(p.value?.equipment || {})].map(i => i.id))]);
    function showTip(e, it) { if (!it) { tip.value = null; return; } tip.value = { x: e.clientX + 16, y: e.clientY + 12, it }; }
    function moveTip(e) { if (tip.value) { tip.value.x = e.clientX + 16; tip.value.y = e.clientY + 12; } }
    function enchName(id) { const k = stripNs(id); return lang.value["enchantment.minecraft." + k] || titleCase(k); }
    function pick(slot, it) { if (!it) { picked.value = { slot, it: null }; return; } picked.value = { slot, it, count: it.count }; sound.click(); }
    async function removeSlot() {
      const { slot } = picked.value;
      if (live.value) await act("setSlot", { slot, item: "" }, "Item removed");
      else await offlineEdit({ removeSlot: slot }, "Item removed");
      picked.value = null;
    }
    async function changeCount() {
      const { slot, it, count } = picked.value;
      if (live.value) await act("setSlot", { slot, item: it.id, count }, "Amount changed");
      else await offlineEdit({ setCount: { slot, count } }, "Amount changed");
      picked.value = null;
    }
    async function putItem() {
      const { slot } = picked.value;
      const id = resolveItem(give.item);
      if (!id) return;
      await act("setSlot", { slot, item: id, count: give.count || 1 }, "Item placed");
      picked.value = null;
    }

    // item search
    const itemOptions = computed(() => {
      const l = lang.value, ids = itemIds.value, out = [], seen = new Set();
      for (const k in l) {
        const m = /^(item|block)\.minecraft\.([a-z0-9_]+)$/.exec(k);
        if (!m || seen.has(m[2]) || (ids && !ids.has(m[2]))) continue;
        seen.add(m[2]);
        out.push({ id: "minecraft:" + m[2], name: l[k] });
      }
      return out;
    });
    const itemMatches = computed(() => {
      const q = give.item.trim().toLowerCase();
      if (!giveFocus.value || give.picked || q.length < 2) return [];
      const qs = q.replace(/ /g, "_");
      const rank = o => { const n = o.name.toLowerCase(); return n.startsWith(q) ? 0 : n.split(" ").some(w => w.startsWith(q)) ? 1 : 2; };
      return itemOptions.value.filter(o => o.name.toLowerCase().includes(q) || o.id.includes(qs))
        .sort((a, b) => rank(a) - rank(b) || a.name.length - b.name.length).slice(0, 8);
    });
    const pickedOption = computed(() => give.picked ? itemOptions.value.find(o => o.id === give.picked) || { id: give.picked, name: give.item } : null);
    function chooseItem(o) { give.item = o.name; give.picked = o.id; give.sel = 0; }
    function onGiveInput() { give.picked = null; give.sel = 0; giveFocus.value = true; }
    function moveSel(d) { const n = itemMatches.value.length; if (n) give.sel = (give.sel + d + n) % n; }
    function giveEnter() {
      const m = itemMatches.value;
      if (m.length) chooseItem(m[give.sel] || m[0]); else giveItem();
    }
    function resolveItem(text) {
      if (give.picked && text === give.item) return give.picked;
      const t = (text || "").trim();
      const exact = itemOptions.value.find(o => o.name.toLowerCase() === t.toLowerCase());
      if (exact) return exact.id;
      return t.includes(":") ? t.toLowerCase() : "minecraft:" + t.toLowerCase().replace(/ /g, "_");
    }

    // stats
    const sum = computed(() => p.value?.stats?.summary || null);
    const bigStats = computed(() => {
      const s = sum.value;
      if (!s) return [];
      return [
        ["clock_00", fmtTicks(s.playTime), "Time played"], ["bone", fmtNum(s.deaths), "Deaths"], ["iron_sword", fmtNum(s.mobKills), "Mobs killed"],
        ["diamond_sword", fmtNum(s.playerKills), "Players killed"], ["iron_pickaxe", fmtNum(s.blocksMined), "Blocks mined"], ["iron_boots", fmtDistance(s.distanceCm), "Distance traveled"],
        ["rabbit_foot", fmtNum(s.jumps), "Jumps"], ["netherite_sword", fmtNum(Math.round(s.damageDealt / 10)), "Damage dealt"], ["iron_chestplate", fmtNum(Math.round(s.damageTaken / 10)), "Damage taken"],
        ["crafting_table", fmtNum(s.itemsCrafted), "Items crafted"], ["cod", fmtNum(s.fishCaught), "Fish caught"], ["wheat", fmtNum(s.animalsBred), "Animals bred"],
        ["clock_32", fmtNum(s.sleptInBed), "Times slept"], ["emerald", fmtNum(s.villagerTrades), "Villager trades"], ["enchanted_book", fmtNum(s.enchanted), "Items enchanted"],
        ["totem_of_undying", fmtTicks(s.timeSinceDeath), "Since last death"],
      ];
    });
    const cats = computed(() => p.value?.stats?.categories || {});
    const catNames = { "minecraft:custom": "General", "minecraft:mined": "Mined", "minecraft:killed": "Killed", "minecraft:killed_by": "Killed by",
      "minecraft:used": "Used", "minecraft:crafted": "Crafted", "minecraft:broken": "Broken", "minecraft:picked_up": "Picked up", "minecraft:dropped": "Dropped" };
    function statName(cat, key) {
      const k = stripNs(key), l = lang.value;
      if (cat === "minecraft:custom") return l["stat.minecraft." + k] || titleCase(k);
      if (cat === "minecraft:killed" || cat === "minecraft:killed_by") return l["entity.minecraft." + k] || titleCase(k);
      return l["block.minecraft." + k] || l["item.minecraft." + k] || titleCase(k);
    }
    function statValue(cat, key, v) {
      if (cat !== "minecraft:custom") return fmtNum(v);
      if (key.endsWith("_one_cm")) return fmtDistance(v);
      if (/time|play_one_minute|since/.test(key)) return fmtTicks(v);
      if (key.startsWith("minecraft:damage")) return fmtNum(v / 10) + " hearts";
      return fmtNum(v);
    }
    const statRows = computed(() => {
      const rows = cats.value[statCat.value] || [];
      const q = statQ.value.toLowerCase();
      return rows.filter(r => !q || statName(statCat.value, r[0]).toLowerCase().includes(q)).slice(0, 300);
    });
    function topList(cat, n = 8) {
      const rows = (cats.value[cat] || []).slice(0, n);
      const max = rows[0]?.[1] || 1;
      return rows.map(r => ({ id: r[0], name: statName(cat, r[0]), v: r[1], pct: r[1] / max * 100 }));
    }

    function slotItem(slot) { return slot.startsWith("ender.") ? ender.value[+slot.slice(6)] : ["head", "chest", "legs", "feet", "offhand"].includes(slot) ? p.value?.equipment?.[slot] : inv.value[+slot]; }

    return {
      store, p, loading, tab, tip, picked, give, eff, tp, edit, editing, name, online, live, others, dim, act, fun, funAct, setHealth, setXp, setFood,
      setGamemode, teleport, kick, ban, kill, message, clearInv, listToggle, giveItem, giveEffect, inv, ender, showTip, moveTip, enchName, roman, pick,
      removeSlot, changeCount, putItem, itemMatches, resolveItem, sum, bigStats, cats, catNames, statCat, statQ, statRows, statName, statValue, topList,
      giveFocus, pickedOption, chooseItem, onGiveInput, moveSel, giveEnter,
      lang, itemName, retryIcons, effectInfo, EFFECTS, GAMEMODES, DIMENSIONS, go, ago, copy, titleCase, stripNs, slotItem, allItemIds,
      offlineEdit, load,
    };
  },
  template: `
  <div @mousemove="moveTip">
    <div class="row mb16">
      <button class="btn ghost" @click="go('server', s.id, 'players')"><ico n="left"></ico> All players</button>
      <span class="grow"></span>
      <span class="badge green" v-if="p?.source==='live'">● Live data (updates every 3 s)</span>
      <span class="badge" v-else-if="p?.source==='file'"><mc n="map" :s="14"></mc> From the save file {{ p.lastSaved ? '(' + ago(p.lastSaved) + ')' : '' }}</span>
    </div>

    <div v-if="loading && !p" class="center" style="padding:60px"><spinner></spinner></div>
    <template v-else-if="p">
      <div class="callout warn mb16" v-if="p.source==='none'"><ico n="info"></ico><div>No saved data for this player yet. They need to join the server once.</div></div>
      <div class="callout mb16" v-else-if="!live && s.status==='running' && !p.online"><ico n="info"></ico><div><b>{{ name }}</b> is offline. Stop the server to edit their saved data, or wait until they join to control them live.</div></div>
      <div class="callout good mb16" v-else-if="p.editable"><ico n="edit"></ico><div>The server is stopped, so you can <b>edit {{ name }}'s saved data</b> directly (health, hunger, XP, position, items, game mode). Changes apply when they join.</div></div>

      <div class="pd-grid">
        <!-- left column -->
        <div class="col gap16">
          <div class="card pd-head">
            <player-head :name="p.name" :size="112"></player-head>
            <h2>{{ p.name }}</h2>
            <div class="row gap6" style="flex-wrap:wrap;justify-content:center">
              <span class="badge green" v-if="p.online">● Online</span><span class="badge" v-else>Offline</span>
              <span class="badge gold" v-if="p.op"><mc n="golden_helmet" :s="14"></mc> Operator</span>
              <span class="badge blue" v-if="p.whitelisted"><mc n="paper" :s="14"></mc> Whitelisted</span>
              <span class="badge red" v-if="p.banned"><mc n="barrier" :s="14"></mc> Banned</span>
              <span class="badge" v-if="p.gamemode!=null"><mc :n="GAMEMODES[p.gamemode]?.em" :s="14"></mc> {{ GAMEMODES[p.gamemode]?.name }}</span>
            </div>
            <button v-if="p.uuid" class="linkbtn tiny mono" @click="copy(p.uuid, 'UUID copied')">{{ p.uuid }}</button>
          </div>

          <div class="card">
            <div class="card-title"><ico n="gamepad"></ico><h3>Game mode</h3></div>
            <div class="seg" style="width:100%;justify-content:space-between">
              <button v-for="g in GAMEMODES" :key="g.id" :class="{on: p.gamemode===g.id}" :disabled="!live && !p.editable" @click="setGamemode(g)"><mc :n="g.em" :s="14"></mc> {{ g.name }}</button>
            </div>
          </div>

          <div class="card" v-if="live">
            <div class="card-title"><ico n="bolt"></ico><h3>Actions</h3></div>
            <div class="action-grid">
              <button class="btn sm primary" @click="act('heal', {}, 'Healed!')"><mc n="golden_apple" :s="16"></mc> Heal</button>
              <button class="btn sm gold" @click="act('feed', {}, 'Fed!')"><mc n="cooked_beef" :s="16"></mc> Feed</button>
              <button class="btn sm" @click="message"><mc n="paper" :s="16"></mc> Message</button>
              <button class="btn sm" @click="act('clearEffects', {}, 'Effects cleared')"><mc n="milk_bucket" :s="16"></mc> Clear effects</button>
              <button class="btn sm" @click="kick"><mc n="iron_boots" :s="16"></mc> Kick</button>
              <button class="btn sm danger" @click="kill"><mc n="bone" :s="16"></mc> Kill</button>
              <button class="btn sm danger" v-if="!p.banned" @click="ban"><mc n="barrier" :s="16"></mc> Ban</button>
              <button class="btn sm" v-else @click="act('pardon', {}, 'Unbanned')"><ico n="check"></ico> Unban</button>
            </div>
            <div class="label mt16 mb8">Just for fun</div>
            <div class="action-grid"><button v-for="f in fun" :key="f.a" class="btn sm purple" @click="funAct(f)"><mc :n="f.i" :s="16"></mc> {{ f.l }}</button></div>
          </div>

          <div class="card">
            <div class="card-title"><ico n="shield"></ico><h3>Permissions</h3></div>
            <div class="col gap6">
              <label class="row"><toggle :model-value="p.op" @change="v => listToggle('ops', v)"></toggle><div class="grow"><b>Operator</b><div class="hint">Can use cheats & admin commands</div></div></label>
              <label class="row"><toggle :model-value="p.whitelisted" @change="v => listToggle('whitelist', v)"></toggle><div class="grow"><b>Whitelisted</b><div class="hint">Allowed when the whitelist is on</div></div></label>
              <label class="row"><toggle :model-value="p.banned" @change="v => listToggle('banned', v)"></toggle><div class="grow"><b>Banned</b><div class="hint">Can't join the server</div></div></label>
            </div>
          </div>
        </div>

        <!-- right column -->
        <div class="col gap16" style="min-width:0">
          <div class="grid c2" style="align-items:start" v-if="p.source!=='none'">
            <div class="card">
              <div class="card-title"><ico n="heart"></ico><h3>Vitals</h3></div>
              <div class="vitals">
                <div class="vital-row"><span class="lbl">Health</span><hearts :value="p.health" :max="p.maxHealth"></hearts><b class="pixel">{{ p.health }}</b></div>
                <div class="vital-row" v-if="p.absorption"><span class="lbl">Bonus</span><span class="badge gold"><mc n="heart_absorbing" :s="12"></mc> +{{ p.absorption }}</span></div>
                <div class="vital-row"><span class="lbl">Hunger</span><hunger :value="p.food"></hunger><b class="pixel">{{ p.food }}</b></div>
                <div class="vital-row"><span class="lbl">XP</span><span class="xplevel">{{ p.xpLevel }}</span><div class="xpbar"><div :style="{width: (p.xpProgress*100)+'%'}"></div></div></div>
                <div class="row small muted gap16"><span><mc n="air_bubble" :s="12"></mc> Air {{ Math.max(0, Math.round(p.air/30)) }}/10</span><span><mc n="food" :s="12"></mc> Saturation {{ p.saturation }}</span><span v-if="p.fire>0"><mc n="fire_charge" :s="12"></mc> On fire!</span></div>
              </div>
              <div class="divider"></div>
              <div class="col" v-if="live || p.editable">
                <div class="field"><label>Set health: {{ edit.health }} / {{ p.maxHealth }}</label>
                  <div class="row"><range-slider v-model="edit.health" :min="0.5" :max="p.maxHealth" :step="0.5" @input="editing=true"></range-slider><button class="btn sm primary" @click="setHealth">Set</button></div></div>
                <div class="field" v-if="p.editable"><label>Set hunger: {{ edit.food }} / 20</label>
                  <div class="row"><range-slider v-model="edit.food" :min="0" :max="20" @input="editing=true"></range-slider><button class="btn sm primary" @click="setFood">Set</button></div></div>
                <div class="row" v-else-if="live"><span class="label grow">Hunger</span><button class="btn sm gold" @click="act('feed', {}, 'Fed!')">Fill up</button><button class="btn sm" @click="act('starve', {}, 'Getting hungry...')">Make hungry</button></div>
                <div class="field"><label>Set XP level</label>
                  <div class="row"><input class="input sm" type="number" min="0" v-model.number="edit.xpLevel" @input="editing=true" style="width:110px"><button class="btn sm primary" @click="setXp">Set</button>
                  <button class="btn sm" v-if="live" @click="act('addXp', {value: 5}, '+5 levels')">+5</button><button class="btn sm" v-if="live" @click="act('addXp', {value: 30}, '+30 levels')">+30</button></div></div>
              </div>
            </div>

            <div class="card">
              <div class="card-title"><ico n="pin"></ico><h3>Location</h3><span class="dim-badge" :class="dim.cls"><mc :n="dim.em" :s="14"></mc> {{ dim.name }}</span></div>
              <div class="coords" v-if="p.pos">
                <div class="coord"><div class="a">X</div><div class="n">{{ Math.floor(p.pos[0]) }}</div></div>
                <div class="coord"><div class="a">Y</div><div class="n">{{ Math.floor(p.pos[1]) }}</div></div>
                <div class="coord"><div class="a">Z</div><div class="n">{{ Math.floor(p.pos[2]) }}</div></div>
              </div>
              <div class="tiny muted mt8" v-if="p.spawn"><mc n="compass_00" :s="14"></mc> Spawn point: {{ p.spawn.x }}, {{ p.spawn.y }}, {{ p.spawn.z }}</div>
              <div class="tiny muted" v-if="p.lastDeath"><mc n="recovery_compass_00" :s="14"></mc> Last death: {{ p.lastDeath.x }}, {{ p.lastDeath.y }}, {{ p.lastDeath.z }} ({{ (DIMENSIONS[p.lastDeath.dimension]||{name:''}).name }})</div>
              <template v-if="live || p.editable">
                <div class="divider"></div>
                <div class="label mb8">Teleport to</div>
                <div class="row gap6"><input class="input sm" type="number" v-model.number="tp.x" placeholder="X"><input class="input sm" type="number" v-model.number="tp.y" placeholder="Y"><input class="input sm" type="number" v-model.number="tp.z" placeholder="Z"></div>
                <div class="row gap6 mt8">
                  <select class="select sm" v-model="tp.dimension"><option v-for="(d,k) in DIMENSIONS" :key="k" :value="k">{{ d.name }}</option></select>
                  <button class="btn sm primary" @click="teleport"><ico n="map"></ico> Teleport</button>
                </div>
                <div class="row gap6 mt8" v-if="live">
                  <button class="btn sm" @click="act('tpSpawn', {}, 'Sent to spawn')"><mc n="compass_00" :s="16"></mc> World spawn</button>
                  <select class="select sm" v-model="tp.target" v-if="others.length"><option value="">To player...</option><option v-for="o in others" :key="o.name" :value="o.name">{{ o.name }}</option></select>
                  <button class="btn sm" v-if="tp.target" @click="act('tpTo', {target: tp.target}, 'Teleported to ' + tp.target)">Go</button>
                </div>
              </template>
            </div>
          </div>

          <div class="card" v-if="p.source!=='none'">
            <div class="row mb12">
              <div class="seg">
                <button :class="{on: tab==='inventory'}" @click="tab='inventory'"><mc n="bundle" :s="16"></mc> Inventory</button>
                <button :class="{on: tab==='ender'}" @click="tab='ender'"><mc n="ender_pearl" :s="16"></mc> Ender chest</button>
                <button :class="{on: tab==='effects'}" @click="tab='effects'"><mc n="brewing_stand" :s="16"></mc> Effects <span v-if="p.effects?.length" class="badge" style="height:18px">{{ p.effects.length }}</span></button>
                <button :class="{on: tab==='stats'}" @click="tab='stats'"><mc n="book" :s="16"></mc> Stats</button>
                <button :class="{on: tab==='advancements'}" @click="tab='advancements'"><mc n="knowledge_book" :s="16"></mc> Advancements</button>
              </div>
            </div>

            <div v-if="(tab==='inventory' || tab==='ender') && !store.icons.id && (store.icons.building || store.icons.failed)" class="callout mb12">
              <mc n="chest" :s="26"></mc>
              <div class="grow" v-if="!store.icons.failed">Getting the item pictures from Minecraft (only on the app's first start)... {{ Math.round(store.icons.progress || 0) }}%<div class="progress striped mt4"><div :style="{width: (store.icons.progress || 0) + '%'}"></div></div></div>
              <div class="grow" v-else>{{ store.icons.failed }} <button class="linkbtn" @click="retryIcons">Try again</button></div>
            </div>

            <!-- inventory -->
            <div v-if="tab==='inventory'" class="row top gap20" style="flex-wrap:wrap">
              <div class="inv">
                <div class="row top" style="gap:14px">
                  <div class="inv-sec">
                    <div v-for="sl in ['head','chest','legs','feet']" :key="sl" class="slot" :class="{picked: picked?.slot===sl}" @click="pick(sl, p.equipment?.[sl])" @mouseenter="showTip($event, p.equipment?.[sl])" @mouseleave="tip=null">
                      <item-icon v-if="p.equipment?.[sl]" :id="p.equipment[sl].id" :ver="s.mcVersion"></item-icon><mc v-else :n="'slot_' + {head:'helmet',chest:'chestplate',legs:'leggings',feet:'boots'}[sl]" :s="28" style="opacity:.45"></mc>
                      <span class="ench" v-if="p.equipment?.[sl]?.enchantments"></span>
                    </div>
                  </div>
                  <div class="col" style="gap:8px;align-items:center;justify-content:center;height:176px;width:130px">
                    <player-head :name="p.name" :size="72"></player-head>
                    <div class="inv-title">{{ p.name }}</div>
                    <div class="slot" :class="{picked: picked?.slot==='offhand'}" title="Off-hand" @click="pick('offhand', p.equipment?.offhand)" @mouseenter="showTip($event, p.equipment?.offhand)" @mouseleave="tip=null">
                      <item-icon v-if="p.equipment?.offhand" :id="p.equipment.offhand.id" :ver="s.mcVersion"></item-icon><mc v-else n="slot_shield" :s="28" style="opacity:.45"></mc>
                      <span class="cnt" v-if="p.equipment?.offhand?.count>1">{{ p.equipment.offhand.count }}</span>
                    </div>
                  </div>
                </div>
                <div class="inv-gap"></div>
                <div class="inv-row" v-for="r in 3" :key="r">
                  <div v-for="c in 9" :key="c" class="slot" :class="{picked: picked?.slot===String(r*9+c-1)}" @click="pick(String(r*9+c-1), inv[r*9+c-1])" @mouseenter="showTip($event, inv[r*9+c-1])" @mouseleave="tip=null">
                    <template v-if="inv[r*9+c-1]"><item-icon :id="inv[r*9+c-1].id" :ver="s.mcVersion"></item-icon><span class="cnt" v-if="inv[r*9+c-1].count>1">{{ inv[r*9+c-1].count }}</span><span class="ench" v-if="inv[r*9+c-1].enchantments"></span></template>
                  </div>
                </div>
                <div class="inv-gap"></div>
                <div class="inv-row">
                  <div v-for="c in 9" :key="c" class="slot" :class="{sel: p.selectedSlot===c-1, picked: picked?.slot===String(c-1)}" @click="pick(String(c-1), inv[c-1])" @mouseenter="showTip($event, inv[c-1])" @mouseleave="tip=null">
                    <template v-if="inv[c-1]"><item-icon :id="inv[c-1].id" :ver="s.mcVersion"></item-icon><span class="cnt" v-if="inv[c-1].count>1">{{ inv[c-1].count }}</span><span class="ench" v-if="inv[c-1].enchantments"></span></template>
                  </div>
                </div>
              </div>

              <div class="col gap16" style="flex:1;min-width:260px">
                <div v-if="picked" class="card flat" style="background:var(--panel2)">
                  <template v-if="picked.it">
                    <div class="row"><item-icon :id="picked.it.id" :ver="s.mcVersion" :size="40"></item-icon><div class="grow"><b>{{ picked.it.customName || itemName(picked.it.id, lang) }}</b><div class="tiny muted mono">{{ picked.it.id }}</div></div><button class="btn sm ghost icon" @click="picked=null"><ico n="x"></ico></button></div>
                    <div class="row mt12" v-if="live || p.editable"><span class="label">Amount</span><input class="input sm" type="number" min="1" max="99" v-model.number="picked.count" style="width:90px"><button class="btn sm primary" @click="changeCount">Set</button><span class="grow"></span><button class="btn sm danger" @click="removeSlot"><ico n="trash"></ico> Remove</button></div>
                    <div class="hint mt8" v-if="live && (picked.it.enchantments || picked.it.customName)">Note: changing the amount live resets enchantments/names on this item.</div>
                  </template>
                  <template v-else>
                    <div class="row"><b class="grow">Empty slot</b><button class="btn sm ghost icon" @click="picked=null"><ico n="x"></ico></button></div>
                    <div class="hint mt4" v-if="live">Type an item below and press <b>Put in slot</b>.</div>
                  </template>
                </div>
                <div v-if="live">
                  <div class="label mb8">Give an item</div>
                  <div class="give-search">
                    <item-icon v-if="pickedOption" class="give-ico" :id="pickedOption.id" :ver="s.mcVersion" :size="24"></item-icon>
                    <input class="input" :class="{ picked: pickedOption }" v-model="give.item" placeholder="Search, e.g. diamond sword, golden apple..." autocomplete="off"
                      @input="onGiveInput" @focus="giveFocus=true" @blur="giveFocus=false" @keydown.down.prevent="moveSel(1)" @keydown.up.prevent="moveSel(-1)"
                      @keydown.enter.prevent="giveEnter" @keydown.esc="giveFocus=false">
                    <div class="suggest" v-if="itemMatches.length">
                      <div v-for="(o,i) in itemMatches" :key="o.id" :class="{on: i===give.sel}" @mousedown.prevent="chooseItem(o)" @mouseenter="give.sel=i"><item-icon :id="o.id" :ver="s.mcVersion" :size="24"></item-icon><b>{{ o.name }}</b><span>{{ o.id.replace('minecraft:', '') }}</span></div>
                    </div>
                  </div>
                  <div class="row mt8"><span class="label">Amount</span><input class="input sm" type="number" min="1" max="6400" v-model.number="give.count" style="width:90px">
                    <button class="btn sm primary" @click="giveItem"><ico n="plus"></ico> Give</button>
                    <button class="btn sm" v-if="picked && !picked.it" @click="putItem">Put in slot</button>
                  </div>
                </div>
                <button class="btn sm danger" v-if="live || p.editable" style="align-self:flex-start" @click="clearInv"><ico n="trash"></ico> Clear whole inventory</button>
              </div>
            </div>

            <!-- ender chest -->
            <div v-if="tab==='ender'">
              <div class="inv">
                <div class="inv-title">Ender Chest</div>
                <div class="inv-row" v-for="r in 3" :key="r">
                  <div v-for="c in 9" :key="c" class="slot" @click="pick('ender.'+((r-1)*9+c-1), ender[(r-1)*9+c-1])" :class="{picked: picked?.slot==='ender.'+((r-1)*9+c-1)}" @mouseenter="showTip($event, ender[(r-1)*9+c-1])" @mouseleave="tip=null">
                    <template v-if="ender[(r-1)*9+c-1]"><item-icon :id="ender[(r-1)*9+c-1].id" :ver="s.mcVersion"></item-icon><span class="cnt" v-if="ender[(r-1)*9+c-1].count>1">{{ ender[(r-1)*9+c-1].count }}</span></template>
                  </div>
                </div>
              </div>
              <div v-if="picked && picked.slot.startsWith('ender.') && picked.it" class="row mt12">
                <b>{{ itemName(picked.it.id, lang) }}</b><span class="grow"></span>
                <button class="btn sm danger" v-if="live || p.editable" @click="removeSlot"><ico n="trash"></ico> Remove</button>
              </div>
            </div>

            <!-- effects -->
            <div v-if="tab==='effects'">
              <div class="effects mb16" v-if="p.effects?.length">
                <div class="effect" v-for="e in p.effects" :key="e.id">
                  <mc :n="effectInfo(e.id).em" :s="24"></mc>
                  <div><b>{{ effectInfo(e.id).name }} {{ roman(e.amplifier) }}</b><div class="tiny muted">{{ e.duration < 0 ? '∞' : Math.ceil(e.duration/20) + 's left' }}</div></div>
                </div>
              </div>
              <div class="muted small mb16" v-else>No active effects.</div>
              <div class="row wrap" v-if="live">
                <select class="select sm" v-model="eff.effect" style="width:200px"><option v-for="e in EFFECTS" :key="e[0]" :value="e[0]">{{ e[1] }}</option></select>
                <span class="label">Level</span><input class="input sm" type="number" min="1" max="255" v-model.number="eff.level" style="width:70px">
                <span class="label">Seconds</span><input class="input sm" type="number" min="1" v-model.number="eff.seconds" style="width:90px">
                <button class="btn sm primary" @click="giveEffect">Give effect</button>
                <button class="btn sm" @click="act('clearEffects', {}, 'Effects cleared')">Clear all</button>
              </div>
              <button v-else-if="p.editable && p.effects?.length" class="btn sm" @click="offlineEdit({clearEffects: true}, 'Effects cleared')">Clear all effects</button>
            </div>

            <!-- stats -->
            <div v-if="tab==='stats'">
              <div v-if="!p.stats" class="muted">No statistics saved yet - they are written when the player leaves or the world saves.</div>
              <template v-else>
                <div class="big-stats">
                  <div class="big-stat" v-for="b in bigStats" :key="b[2]"><div class="em"><mc :n="b[0]" :s="26"></mc></div><div><div class="v">{{ b[1] }}</div><div class="k">{{ b[2] }}</div></div></div>
                </div>
                <div class="grid c3 mt16">
                  <div><div class="label mb8"><mc n="iron_pickaxe" :s="16"></mc> Most mined</div><div class="bars"><div class="barline" v-for="r in topList('minecraft:mined')" :key="r.id"><item-icon :id="r.id" :ver="s.mcVersion" :size="22"></item-icon><div class="track"><div :style="{width:r.pct+'%'}"></div><span>{{ r.name }}</span></div><span class="num">{{ r.v }}</span></div></div></div>
                  <div><div class="label mb8"><mc n="iron_sword" :s="16"></mc> Most killed</div><div class="bars"><div class="barline" v-for="r in topList('minecraft:killed')" :key="r.id"><mc n="arrow" :s="16"></mc><div class="track"><div :style="{width:r.pct+'%'}"></div><span>{{ r.name }}</span></div><span class="num">{{ r.v }}</span></div><div class="tiny faint" v-if="!topList('minecraft:killed').length">Nothing yet</div></div></div>
                  <div><div class="label mb8"><mc n="bone" :s="16"></mc> Killed by</div><div class="bars"><div class="barline" v-for="r in topList('minecraft:killed_by')" :key="r.id"><mc n="bone" :s="16"></mc><div class="track"><div :style="{width:r.pct+'%'}"></div><span>{{ r.name }}</span></div><span class="num">{{ r.v }}</span></div><div class="tiny faint" v-if="!topList('minecraft:killed_by').length">Never died to a mob</div></div></div>
                </div>
                <div class="divider"></div>
                <div class="row wrap mb12">
                  <div class="seg"><button v-for="(n,k) in catNames" :key="k" v-show="cats[k]" :class="{on: statCat===k}" @click="statCat=k">{{ n }}</button></div>
                  <div class="input-icon" style="width:200px"><ico n="search"></ico><input class="input sm" v-model="statQ" placeholder="Search stats"></div>
                </div>
                <div style="max-height:360px;overflow:auto"><table class="table small">
                  <tr v-for="r in statRows" :key="r[0]"><td style="width:34px"><item-icon v-if="statCat!=='minecraft:custom' && !statCat.includes('kill')" :id="r[0]" :ver="s.mcVersion" :size="22"></item-icon></td><td>{{ statName(statCat, r[0]) }}</td><td class="right mono bold">{{ statValue(statCat, r[0], r[1]) }}</td></tr>
                </table></div>
                <div class="tiny faint mt8">Stats are saved by Minecraft every few minutes and when players leave.</div>
              </template>
            </div>

            <!-- advancements -->
            <div v-if="tab==='advancements'">
              <div v-if="!p.advancements" class="muted">No advancements yet.</div>
              <template v-else>
                <div class="row gap20">
                  <div class="pixel" style="font-size:44px;color:var(--gold)"><mc n="knowledge_book" :s="40"></mc> {{ p.advancements.done }}</div>
                  <div class="muted">advancements completed<br><span class="tiny">{{ p.advancements.inProgress }} more in progress</span></div>
                </div>
                <div class="label mt16 mb8">Latest</div>
                <div class="col gap6"><div class="row" v-for="a in p.advancements.recent" :key="a.id"><mc n="nether_star" :s="16"></mc><span class="grow">{{ titleCase(stripNs(a.id).split('/').pop()) }}</span><span class="tiny faint">{{ a.when ? ago(a.when) : '' }}</span></div></div>
              </template>
            </div>
          </div>
        </div>
      </div>
    </template>

    <div v-if="tip" class="mc-tip" :style="{left: tip.x+'px', top: tip.y+'px'}">
      <div class="n" :class="{custom: tip.it.customName}">{{ tip.it.customName || itemName(tip.it.id, lang) }}<span v-if="tip.it.count>1" style="color:#aaa"> ×{{ tip.it.count }}</span></div>
      <div class="e" v-for="e in tip.it.enchantments || []" :key="e.id">{{ enchName(e.id) }} {{ roman(e.level) }}</div>
      <div class="e" v-if="tip.it.damage">Damage taken: {{ tip.it.damage }}</div>
      <div class="e" v-if="tip.it.hasContents"><mc n="bundle" :s="14"></mc> Has items inside</div>
      <div class="id">{{ tip.it.id }}</div>
    </div>
  </div>`,
};

export default {
  components: { PlayerList, PlayerDetail },
  props: { s: Object },
  setup() { return { store }; },
  template: `<player-detail v-if="store.route.sub" :key="store.route.sub" :s="s" :pid="store.route.sub"></player-detail><player-list v-else :s="s"></player-list>`,
};
