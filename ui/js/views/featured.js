// The "Featured" tab of Plugins/Mods: famous add-ons, one click to install, and a page to set each one up.
import { api } from "../api.js";
import { errToast, toast, sound, fmtNum, go } from "../util.js";
import { MultiversePage, EssentialsPage, LuckPermsPage, WorldGuardPage } from "./featured-a.js";
import { GriefPreventionPage, WorldEditPage, GeyserPage, ChunkyPage, BlueMapPage, VoiceChatPage, SparkPage } from "./featured-b.js";

const { ref, computed, onMounted } = Vue;

const PLUGIN_TYPES = ["paper", "purpur", "folia"];
/** dir: where the add-on keeps its settings, for plugin servers and for mod servers. */
export const FEATURED = [
  { id: "multiverse", slug: "multiverse-core", name: "Multiverse-Core", item: "ender_eye", tags: ["Worlds"], kinds: ["plugins"], name_rx: /^multiverse-core$/i, file_rx: /^multiverse-core/i,
    dir: { plugins: "plugins/Multiverse-Core" }, page: MultiversePage, blurb: "Lots of worlds on one server: make new ones, load and delete them, and give each its own game mode, difficulty and rules." },
  { id: "essentials", slug: "essentialsx", name: "EssentialsX", item: "chest", tags: ["Commands", "Kits", "Money"], kinds: ["plugins"], name_rx: /^essentials$/i, file_rx: /^essentialsx?[-_ ]?\d/i,
    dir: { plugins: "plugins/Essentials" }, page: EssentialsPage, blurb: "Homes, warps, kits, money, nicknames, AFK and over 100 handy commands every server wants." },
  { id: "luckperms", slug: "luckperms", name: "LuckPerms", item: "name_tag", tags: ["Ranks", "Permissions"], kinds: ["plugins", "mods"], name_rx: /^luckperms$/i, file_rx: /^luckperms/i,
    dir: { plugins: "plugins/LuckPerms", mods: "config/luckperms" }, page: LuckPermsPage, blurb: "Ranks and permissions: make groups like VIP or Mod and choose exactly which commands each one can use." },
  { id: "worldedit", slug: "worldedit", name: "WorldEdit", item: "wooden_axe", tags: ["Building"], kinds: ["plugins", "mods"], name_rx: /^worldedit$/i, file_rx: /^worldedit/i,
    dir: { plugins: "plugins/WorldEdit", mods: "config/worldedit" }, page: WorldEditPage, blurb: "Build huge things in seconds: fill, copy, paste, rotate and undo whole areas, and save builds to use again." },
  { id: "worldguard", slug: "worldguard", name: "WorldGuard", item: "shield", tags: ["Protection"], kinds: ["plugins"], name_rx: /^worldguard$/i, file_rx: /^worldguard/i,
    dir: { plugins: "plugins/WorldGuard" }, page: WorldGuardPage, blurb: "Protect areas like spawn: choose who can build there and turn off PvP, explosions, mobs or fire in them." },
  { id: "griefprevention", slug: "griefprevention", name: "GriefPrevention", item: "golden_shovel", tags: ["Protection", "Claims"], kinds: ["plugins"], name_rx: /^griefprevention$/i, file_rx: /^griefprevention/i,
    dir: { plugins: "plugins/GriefPreventionData" }, page: GriefPreventionPage, blurb: "Players protect their own builds with a golden shovel, so nobody can grief or steal from them." },
  { id: "geyser", slug: "geyser", name: "Geyser", item: "bedrock", tags: ["Bedrock players"], kinds: ["plugins", "mods"], name_rx: /^geyser/i, file_rx: /^geyser/i,
    dir: { plugins: "plugins/Geyser-Spigot", fabric: "config/Geyser-Fabric", neoforge: "config/Geyser-NeoForge" }, page: GeyserPage, blurb: "Let Bedrock players (phones, tablets, consoles, Windows) join your Java server and play together." },
  { id: "chunky", slug: "chunky", name: "Chunky", item: "grass_block", tags: ["Performance"], kinds: ["plugins", "mods"], name_rx: /^chunky$/i, file_rx: /^chunky/i,
    dir: { plugins: "plugins/Chunky", mods: "config/chunky" }, page: ChunkyPage, blurb: "Make the world's land ahead of time, so exploring new places doesn't lag the server." },
  { id: "bluemap", slug: "bluemap", name: "BlueMap", item: "filled_map", tags: ["Web map"], kinds: ["plugins", "mods"], name_rx: /^bluemap$/i, file_rx: /^bluemap/i,
    dir: { plugins: "plugins/BlueMap", mods: "config/bluemap" }, page: BlueMapPage, blurb: "A live 3D map of your worlds in the browser, with players moving on it." },
  { id: "voicechat", slug: "simple-voice-chat", name: "Simple Voice Chat", item: "note_block", tags: ["Voice"], kinds: ["plugins", "mods"], name_rx: /^(voicechat|simple voice chat)$/i, file_rx: /^voicechat/i,
    dir: { plugins: "plugins/voicechat", mods: "config/voicechat" }, page: VoiceChatPage, blurb: "Talk to players near you in the game, with your voice. Quieter the farther away they are." },
  { id: "spark", slug: "spark", name: "spark", item: "clock", tags: ["Performance"], kinds: ["plugins", "mods"], name_rx: /^spark$/i, file_rx: /^spark/i, builtIn: PLUGIN_TYPES,
    dir: { plugins: "plugins/spark", mods: "config/spark" }, page: SparkPage, blurb: "See why the server lags: live TPS and CPU, plus a profiler that shows exactly what's slow." },
];
export const FEATURED_IDS = new Set(FEATURED.map(f => f.id));

export function featuredFor(item) { return FEATURED.find(f => f.name_rx.test(item.name || "") || f.file_rx.test(item.file || "")); }

/** installed / disabled / builtin / available / unsupported */
export function stateOf(f, s, items) {
  if (!f.kinds.includes(s.addons)) return "unsupported";
  if (!items) return "loading";
  const it = (items || []).find(i => f.name_rx.test(i.name || "") || f.file_rx.test(i.file || ""));
  if (it) return it.enabled === false ? "disabled" : "installed";
  if (f.builtIn?.includes(s.type)) return "builtin";
  return "available";
}
export const baseDir = (f, s) => f.dir[s.type] || f.dir[s.addons] || f.dir.plugins;

let metaCache = null;
async function meta() {
  if (!metaCache) metaCache = api.get("/api/featured/meta?slugs=" + FEATURED.map(f => f.slug).join(",")).catch(() => { metaCache = null; return {}; });
  return metaCache;
}

const Icon = {
  props: { f: Object, m: Object, size: { type: Number, default: 52 } },
  setup() { return { bad: ref(false) }; },
  template: `<div class="ficon" :style="{width: size+'px', height: size+'px'}"><img v-if="m?.icon && !bad" :src="m.icon" referrerpolicy="no-referrer" @error="bad=true"><item-icon v-else :id="f.item" :size="Math.round(size*0.7)"></item-icon></div>`,
};

async function install(s, f, busy, done) {
  busy.value[f.id] = true;
  try {
    const r = await api.post(`/api/servers/${s.id}/addons/install`, { projectId: f.slug, anyVersion: true });
    sound.success();
    const more = r.installed?.length > 1 ? ` (plus ${r.installed.length - 1} file${r.installed.length > 2 ? "s" : ""} it needs)` : "";
    toast(f.name + " added!" , (r.note ? r.note + " " : "") + (s.status === "running" ? "Restart the server to turn it on." : "It turns on when the server starts.") + more, r.note ? "warn" : "success", null, r.note ? 10000 : 5000);
    done?.();
  } catch (e) { errToast(e, "Couldn't add " + f.name); }
  finally { busy.value[f.id] = false; }
}

export const FeaturedGrid = {
  props: { s: Object, items: Array },
  emits: ["changed"],
  components: { FIcon: Icon },
  setup(props, { emit }) {
    const m = ref({});
    const busy = ref({});
    onMounted(async () => { m.value = await meta() || {}; });
    const list = computed(() => FEATURED.map(f => ({ f, st: stateOf(f, props.s, props.items) })).sort((a, b) => (a.st === "unsupported") - (b.st === "unsupported")));
    const open = f => go("server", props.s.id, "addons", f.id);
    return { list, m, busy, open, fmtNum, add: f => install(props.s, f, busy, () => emit("changed")) };
  },
  template: `
  <div class="col gap12">
    <div class="small muted">Famous {{ s.addons }} that most servers use, with a page in the app to set each one up. Click one to see everything it can do.</div>
    <div class="fgrid">
      <div v-for="x in list" :key="x.f.id" class="fcard" :class="{off: x.st==='unsupported'}" @click="x.st !== 'unsupported' && open(x.f)">
        <div class="row top">
          <f-icon :f="x.f" :m="m[x.f.slug]"></f-icon>
          <div class="grow" style="min-width:0">
            <div class="row gap6"><b class="fname">{{ x.f.name }}</b>
              <span class="badge green" v-if="x.st==='installed'"><ico n="check"></ico> Added</span>
              <span class="badge gold" v-else-if="x.st==='disabled'">Turned off</span>
              <span class="badge diamond" v-else-if="x.st==='builtin'">Built in</span></div>
            <div class="row gap4 wrap mt4"><span class="ftag" v-for="t in x.f.tags" :key="t">{{ t }}</span><span class="tiny faint" v-if="m[x.f.slug]?.downloads"><ico n="download"></ico> {{ fmtNum(m[x.f.slug].downloads) }}</span></div>
          </div>
        </div>
        <div class="fblurb">{{ x.f.blurb }}</div>
        <div class="row">
          <span class="tiny muted grow" v-if="x.st==='unsupported'">Only for {{ x.f.kinds.includes('plugins') ? 'plugin' : 'mod' }} servers</span>
          <span class="grow" v-else></span>
          <button v-if="x.st==='available'" class="btn sm primary" :class="{busy: busy[x.f.id]}" @click.stop="add(x.f)"><ico n="download"></ico> Add</button>
          <button v-if="x.st!=='unsupported'" class="btn sm" @click.stop="open(x.f)"><ico n="sliders"></ico> {{ x.st==='available' ? 'See more' : 'Set up' }}</button>
        </div>
      </div>
    </div>
  </div>`,
};

export const FeaturedPage = {
  props: { s: Object, fid: String, items: Array },
  emits: ["changed"],
  components: { FIcon: Icon },
  setup(props, { emit }) {
    const f = computed(() => FEATURED.find(x => x.id === props.fid));
    const st = computed(() => stateOf(f.value, props.s, props.items));
    const m = ref({});
    const busy = ref({});
    onMounted(async () => { m.value = await meta() || {}; });
    const back = () => go("server", props.s.id, "addons", "featured");
    const add = () => install(props.s, f.value, busy, () => emit("changed"));
    const toggle = async () => {
      const it = (props.items || []).find(i => f.value.name_rx.test(i.name || "") || f.value.file_rx.test(i.file || ""));
      if (!it) return;
      try { await api.post(`/api/servers/${props.s.id}/addons/toggle`, { file: it.file }); sound.click(); emit("changed"); toast(it.enabled ? "Turned off" : "Turned on", "Restart the server to apply it."); }
      catch (e) { errToast(e); }
    };
    const restart = () => api.post(`/api/servers/${props.s.id}/restart`).then(() => toast("Restarting...", "", "info", "restart", 2500)).catch(e => errToast(e));
    // the add-on is installed but hasn't run since: its settings files don't exist yet
    return { f, st, m, busy, back, add, toggle, restart, base: computed(() => baseDir(f.value, props.s)), fmtNum };
  },
  template: `
  <div class="col gap16" v-if="f">
    <div class="fhead">
      <button class="btn sm ghost icon" title="Back to featured" @click="back"><ico n="left"></ico></button>
      <f-icon :f="f" :m="m[f.slug]" :size="56"></f-icon>
      <div class="grow" style="min-width:0">
        <div class="row gap6 wrap"><h2 style="margin:0">{{ f.name }}</h2><span class="ftag" v-for="t in f.tags" :key="t">{{ t }}</span>
          <span class="tiny faint" v-if="m[f.slug]?.downloads"><ico n="download"></ico> {{ fmtNum(m[f.slug].downloads) }} downloads</span></div>
        <div class="small muted mt4">{{ f.blurb }}</div>
      </div>
      <button v-if="st==='installed' || st==='disabled'" class="btn sm ghost" @click="toggle">{{ st==='installed' ? 'Turn off' : 'Turn on' }}</button>
    </div>
    <div class="callout bad" v-if="st==='unsupported'"><ico n="warning"></ico><div>{{ f.name }} only works on {{ f.kinds.includes('plugins') ? 'plugin servers (Paper, Purpur)' : 'mod servers' }}. This server is {{ s.typeName }}.</div></div>
    <div class="callout" v-else-if="st==='available'"><ico n="download"></ico><div class="grow"><b>{{ f.name }} isn't on this server yet.</b> Add it, then restart the server, and everything below works.</div>
      <button class="btn primary" :class="{busy: busy[f.id]}" @click="add"><ico n="download"></ico> Add {{ f.name }}</button></div>
    <div class="callout warn" v-else-if="st==='disabled'"><ico n="info"></ico><div class="grow">{{ f.name }} is turned off. Turn it on and restart the server to use it.</div></div>
    <div v-if="st==='loading'" class="center" style="padding:30px"><spinner></spinner></div>
    <component v-else-if="st!=='unsupported'" :is="f.page" :s="s" :base="base" :key="f.id + s.id"></component>
  </div>`,
};
