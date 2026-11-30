import { store, api, on, serverById } from "../api.js";
import { go, errToast, toast, sound, confetti, motdHtml } from "../util.js";
import { ICON_CHOICES, COLOR_CHOICES, pixelPng } from "../pixel.js";

const { ref, reactive, computed, watch, onMounted, onBeforeUnmount } = Vue;

const MODES = [
  { id: "survival", n: "Survival", em: "iron_sword", d: "Gather, build, survive" },
  { id: "creative", n: "Creative", em: "grass_block", d: "Unlimited blocks, flying" },
  { id: "adventure", n: "Adventure", em: "map", d: "For maps & minigames" },
  { id: "hardcore", n: "Hardcore", em: "heart_hardcore", d: "One life only!" },
];
const DIFFS = [
  { id: "peaceful", n: "Peaceful", em: "poppy", d: "No monsters" },
  { id: "easy", n: "Easy", em: "wooden_sword", d: "Chill" },
  { id: "normal", n: "Normal", em: "iron_sword", d: "Classic" },
  { id: "hard", n: "Hard", em: "netherite_sword", d: "Tough mobs" },
];
const WORLDS = [
  { id: "normal", n: "Normal", em: "grass_block", d: "Classic world" },
  { id: "flat", n: "Superflat", em: "oak_planks", d: "Perfectly flat" },
  { id: "amplified", n: "Amplified", em: "stone", d: "Giant mountains" },
  { id: "large_biomes", n: "Large Biomes", em: "map", d: "Huge biomes" },
];
const NET = [
  { id: "playit", n: "playit.gg tunnel", em: "logo:playit", d: "Friends anywhere can join. No router settings, works on any internet. Free.", rec: true },
  { id: "upnp", n: "Port forwarding", em: "repeater", d: "The app asks your router to open the port automatically (UPnP). Fastest connection if your router allows it." },
  { id: "local", n: "Just my Wi-Fi", em: "oak_door", d: "Only you and people on the same network (LAN) can join. You can change this any time." },
];

export default {
  setup() {
    const step = ref(1);
    const showAdvancedTypes = ref(false);
    const versions = ref(null);
    const loadingVersions = ref(false);
    const snapshots = ref(false);
    const loaders = ref([]);
    const showAdvanced = ref(false);
    const creating = ref(false);
    const createdId = ref(null);
    const done = ref(false);
    const failed = ref(null);
    const sysGb = computed(() => Math.max(2, Math.floor((store.info?.system?.ramMb || 8192) / 1024)));
    const f = reactive({
      type: null, mcVersion: null, loaderVersion: "", name: "", icon: "grass", color: "#5ec44a", memoryGb: 3,
      gamemode: "survival", difficulty: "easy", levelType: "normal", seed: "", maxPlayers: 20, motd: "",
      port: 0, onlineMode: true, pvp: true, whitelist: false, commandBlocks: true, networkMode: "playit",
      acceptEula: false, startAfter: true, useIcon: true,
    });
    const types = computed(() => store.types.filter(t => showAdvancedTypes.value || !t.advanced));
    const typeInfo = computed(() => store.types.find(t => t.id === f.type));
    const versionInfo = computed(() => versions.value?.versions.find(v => v.mc === f.mcVersion));

    function pickType(t) {
      sound.click();
      f.type = t.id;
      f.color = t.color === "#e9eef7" ? "#4d7dff" : t.color;
      f.icon = { vanilla: "grass", paper: "star", purpur: "potion", fabric: "chest", forge: "pickaxe", neoforge: "fire", folia: "slime" }[t.id] || "grass";
      if (!f.name) f.name = "";
      f.memoryGb = t.kind === "mods" ? Math.min(6, Math.max(4, Math.floor(sysGb.value / 3))) : Math.min(4, Math.max(2, Math.floor(sysGb.value / 4)));
      step.value = 2;
      loadVersions();
    }

    async function loadVersions() {
      versions.value = null;
      loadingVersions.value = true;
      try {
        versions.value = await api.get(`/api/versions/${f.type}${snapshots.value ? "?snapshots=1" : ""}`);
        const first = versions.value.versions[0];
        f.mcVersion = first?.mc || null;
        f.loaderVersion = "";
      } catch (e) { errToast(e, "Could not load versions"); }
      finally { loadingVersions.value = false; }
    }
    watch(snapshots, loadVersions);

    async function loadLoaders() {
      loaders.value = [];
      if (!f.type || f.type === "vanilla" || !f.mcVersion) return;
      try { loaders.value = (await api.get(`/api/versions/${f.type}/${encodeURIComponent(f.mcVersion)}/loaders`)).loaders; } catch {}
    }

    function pickVersion(v) { sound.click(); f.mcVersion = v.mc; f.loaderVersion = ""; loaders.value = []; }

    function randomSeed() { f.seed = String(Math.floor(Math.random() * 9e15) - 4.5e15); sound.pop(); }

    const defaultName = computed(() => (typeInfo.value?.name || "My") + " Server");

    async function create() {
      if (!f.acceptEula) { errToast(new Error("Please accept the Minecraft EULA first."), "One more thing"); return; }
      creating.value = true;
      failed.value = null;
      try {
        const body = {
          name: f.name.trim() || defaultName.value, type: f.type, mcVersion: f.mcVersion, loaderVersion: f.loaderVersion || null,
          memoryMb: Math.round(f.memoryGb * 1024), port: f.port || 0, gamemode: f.gamemode, difficulty: f.difficulty, seed: f.seed,
          levelType: f.levelType, motd: f.motd, maxPlayers: f.maxPlayers, onlineMode: f.onlineMode, pvp: f.pvp, hardcore: f.gamemode === "hardcore",
          whitelist: f.whitelist, commandBlocks: f.commandBlocks, acceptEula: true, icon: f.icon, color: f.color, networkMode: f.networkMode, startAfter: f.startAfter,
        };
        const s = await api.post("/api/servers", body);
        createdId.value = s.id;
        sound.success();
        if (f.useIcon) {
          const png = await pixelPng(f.icon, f.color);
          api.post(`/api/servers/${s.id}/icon`, png).catch(() => {});
        }
      } catch (e) { creating.value = false; errToast(e, "Could not create the server"); }
    }

    const created = computed(() => createdId.value ? serverById(createdId.value) : null);
    const offs = [];
    onMounted(() => {
      offs.push(on("installed", d => {
        if (d.id !== createdId.value) return;
        done.value = true; sound.levelup(); confetti();
        if (f.startAfter) setTimeout(() => go("server", d.id, "console"), 1800);
      }));
      offs.push(on("installFailed", d => { if (d.id === createdId.value) { failed.value = d.error; sound.error(); } }));
    });
    onBeforeUnmount(() => offs.forEach(o => o()));

    const canNext = computed(() => step.value === 1 ? !!f.type : step.value === 2 ? !!f.mcVersion : true);
    function next() { sound.click(); if (step.value === 2) loadLoaders(); step.value = Math.min(5, step.value + 1); }
    function back() { sound.click(); step.value = Math.max(1, step.value - 1); }

    return {
      store, step, f, types, typeInfo, versions, versionInfo, loadingVersions, snapshots, loaders, showAdvanced, showAdvancedTypes,
      pickType, pickVersion, randomSeed, create, creating, created, createdId, done, failed, canNext, next, back, go, sysGb, defaultName,
      MODES, DIFFS, WORLDS, NET, ICON_CHOICES, COLOR_CHOICES, motdHtml, loadLoaders, api,
    };
  },
  template: `
  <div class="page wizard">
    <div class="page-head">
      <button class="btn ghost icon" @click="go('home')"><ico n="left"></ico></button>
      <div class="grow"><h1>Create a new server</h1><div class="sub">It runs on your PC. You can change everything later.</div></div>
    </div>

    <template v-if="!createdId">
      <div class="steps">
        <template v-for="(s,i) in ['Type','Version','Details','Connection','Create']" :key="i">
          <div class="step" :class="{on: step===i+1, done: step>i+1}"><span class="n"><ico v-if="step>i+1" n="check"></ico><template v-else>{{ i+1 }}</template></span>{{ s }}</div>
          <div class="step-line" v-if="i<4"></div>
        </template>
      </div>

      <!-- step 1: type -->
      <div v-if="step===1">
        <div class="type-grid">
          <div v-for="t in types" :key="t.id" class="type-card" :class="{on: f.type===t.id}" :style="{'--tc': t.color==='#e9eef7' ? '#9fb6ff' : t.color}" @click="pickType(t)">
            <span class="offline badge gold" v-if="t.bundled.length" title="Works without internet"><mc n="redstone" :s="14"></mc> Offline ready</span>
            <pix-art class="tc-icon" :n="t.id" :size="56"></pix-art>
            <h3>{{ t.name }}</h3>
            <div class="tl">{{ t.tagline }}</div>
            <p>{{ t.description }}</p>
            <div class="row mt12 gap6">
              <span class="badge" :class="t.addons==='plugins' ? 'blue' : t.addons==='mods' ? 'purple' : 'green'"><mc :n="t.addons==='plugins' ? 'paper' : t.addons==='mods' ? 'iron_pickaxe' : 'writable_book'" :s="14"></mc> {{ t.addons==='plugins' ? 'Plugins' : t.addons==='mods' ? 'Mods' : 'Datapacks' }}</span>
            </div>
          </div>
        </div>
        <div class="mt16"><button class="linkbtn" @click="showAdvancedTypes=!showAdvancedTypes">{{ showAdvancedTypes ? 'Hide' : 'Show' }} advanced types</button></div>
      </div>

      <!-- step 2: version -->
      <div v-if="step===2" class="grid c2" style="align-items:start">
        <div class="card">
          <div class="card-title"><pix-art :n="f.type" :size="28"></pix-art><h3>{{ typeInfo?.name }} version</h3>
            <label class="row small" v-if="['vanilla','fabric','paper'].includes(f.type)"><toggle v-model="snapshots"></toggle> Snapshots</label>
          </div>
          <div v-if="loadingVersions" class="center" style="padding:30px"><spinner></spinner><div class="muted mt8">Loading versions...</div></div>
          <template v-else-if="versions">
            <div class="callout warn mb12" v-if="versions.offline"><ico n="wifi"></ico><div>You look offline, so only the <b>offline ready</b> versions are listed. Connect to the internet to see every version.</div></div>
            <div class="version-list">
              <div v-for="v in versions.versions" :key="v.mc" class="version-item" :class="{on: f.mcVersion===v.mc}" @click="pickVersion(v)">
                <span class="vn">{{ v.mc }}</span>
                <span class="badge gold" v-if="v.bundled"><mc n="redstone" :s="14"></mc> Offline ready</span>
                <span class="badge" v-else><ico n="download"></ico> Download</span>
                <span class="badge red" v-if="!v.stable">Experimental</span>
                <span class="grow"></span>
                <span class="tiny faint" v-if="v.loader">{{ f.type==='paper'||f.type==='purpur'||f.type==='folia' ? 'build' : 'loader' }} {{ v.loader }}</span>
              </div>
            </div>
          </template>
        </div>
        <div class="card">
          <div class="card-title"><ico n="info"></ico><h3>Which version should I pick?</h3></div>
          <p class="muted" style="line-height:1.6">Pick the <b>same version your friends play</b>. The newest one is best for most people.
          Modpacks and some mods need a specific version - check their page.</p>
          <div class="callout good mt16" v-if="versionInfo?.bundled"><ico n="zap"></ico><div><b>{{ typeInfo?.name }} {{ f.mcVersion }}</b> is built into the app - the server is created instantly, even without internet.</div></div>
          <div class="callout mt16" v-else-if="f.mcVersion"><ico n="download"></ico><div>This version will be downloaded from the official {{ typeInfo?.name }} servers (needs internet once).</div></div>
          <div class="mt16 small muted" v-if="f.type!=='vanilla'">
            <button class="linkbtn" @click="loadLoaders">Choose a specific {{ ['paper','purpur','folia'].includes(f.type) ? 'build' : 'loader version' }}</button>
            <select v-if="loaders.length" class="select sm mt8" v-model="f.loaderVersion"><option value="">Recommended</option><option v-for="l in loaders" :key="l" :value="l">{{ l }}</option></select>
          </div>
        </div>
      </div>

      <!-- step 3: details -->
      <div v-if="step===3" class="col gap16">
        <div class="grid c2" style="align-items:start">
          <div class="card col gap16">
            <div class="field"><label>Server name</label><input class="input" v-model="f.name" :placeholder="defaultName" maxlength="60"></div>
            <div class="field"><label>Icon</label>
              <div class="icon-pick"><button v-for="ic in ICON_CHOICES" :key="ic" :class="{on: f.icon===ic}" @click="f.icon=ic" :title="ic"><pix-art :n="ic" :size="36"></pix-art></button></div>
              <label class="row small mt4" style="cursor:pointer"><input type="checkbox" v-model="f.useIcon"> Also show this icon in Minecraft's server list</label>
            </div>
            <div class="field"><label>Color</label><div class="color-pick"><button v-for="c in COLOR_CHOICES" :key="c" :class="{on: f.color===c}" :style="{background:c}" @click="f.color=c"></button></div></div>
          </div>
          <div class="card col gap16">
            <div class="field">
              <label>Memory (RAM): <span class="pixel" style="color:var(--accent);font-size:17px">{{ f.memoryGb }} GB</span></label>
              <range-slider v-model="f.memoryGb" :min="1" :max="Math.max(2, sysGb - 2)" :step="0.5"></range-slider>
              <div class="hint">Your PC has {{ sysGb }} GB. {{ typeInfo?.kind==='mods' ? 'Modded servers like 4-8 GB.' : '2-4 GB is plenty for a few friends.' }}</div>
            </div>
            <div class="field"><label>Max players: {{ f.maxPlayers }}</label><range-slider v-model="f.maxPlayers" :min="1" :max="100"></range-slider></div>
            <div class="field"><label>World seed <span class="faint">(optional)</span></label>
              <div class="input-group"><input class="input" v-model="f.seed" placeholder="Random"><button class="btn icon" title="Random seed" @click="randomSeed"><mc n="wheat_seeds" :s="20"></mc></button></div>
            </div>
          </div>
        </div>
        <div class="card">
          <div class="label mb8">Game mode</div>
          <div class="choice-grid"><div v-for="m in MODES" :key="m.id" class="choice" :class="{on: f.gamemode===m.id}" @click="f.gamemode=m.id"><div class="em"><mc :n="m.em" :s="30"></mc></div><div class="cn">{{ m.n }}</div><div class="cd">{{ m.d }}</div></div></div>
          <div class="label mb8 mt16">Difficulty</div>
          <div class="choice-grid"><div v-for="m in DIFFS" :key="m.id" class="choice" :class="{on: f.difficulty===m.id}" @click="f.difficulty=m.id"><div class="em"><mc :n="m.em" :s="30"></mc></div><div class="cn">{{ m.n }}</div><div class="cd">{{ m.d }}</div></div></div>
          <div class="label mb8 mt16">World type</div>
          <div class="choice-grid"><div v-for="m in WORLDS" :key="m.id" class="choice" :class="{on: f.levelType===m.id}" @click="f.levelType=m.id"><div class="em"><mc :n="m.em" :s="30"></mc></div><div class="cn">{{ m.n }}</div><div class="cd">{{ m.d }}</div></div></div>
        </div>
        <div class="card">
          <button class="linkbtn" @click="showAdvanced=!showAdvanced">{{ showAdvanced ? '▾' : '▸' }} More options</button>
          <div v-if="showAdvanced" class="grid c2 mt16">
            <div class="field"><label>Server message (MOTD)</label><input class="input" v-model="f.motd" placeholder="Shown in the multiplayer list"><div class="motd-preview mt4"><pix-art :n="f.icon" :size="40"></pix-art><div><div class="n">{{ f.name || defaultName }}</div><div v-html="motdHtml(f.motd || ('§a' + (f.name||defaultName) + '§r - hosted with §6Ferrite Hosting'))"></div></div></div></div>
            <div class="field"><label>Port <span class="faint">(0 = automatic)</span></label><input class="input" type="number" v-model.number="f.port" min="0" max="65535"></div>
            <label class="row"><toggle v-model="f.onlineMode"></toggle><div><div class="bold">Online mode</div><div class="hint">Only real Minecraft accounts can join (recommended).</div></div></label>
            <label class="row"><toggle v-model="f.pvp"></toggle><div><div class="bold">PvP</div><div class="hint">Players can fight each other.</div></div></label>
            <label class="row"><toggle v-model="f.whitelist"></toggle><div><div class="bold">Whitelist</div><div class="hint">Only invited players can join.</div></div></label>
            <label class="row"><toggle v-model="f.commandBlocks"></toggle><div><div class="bold">Command blocks</div><div class="hint">Allow command blocks.</div></div></label>
          </div>
        </div>
      </div>

      <!-- step 4: connection -->
      <div v-if="step===4">
        <div class="mode-cards">
          <div v-for="m in NET" :key="m.id" class="mode-card" :class="{on: f.networkMode===m.id}" @click="f.networkMode=m.id">
            <span class="rec badge green" v-if="m.rec">Recommended</span>
            <div class="em"><mc :n="m.em" :s="30"></mc></div><h3>{{ m.n }}</h3><p>{{ m.d }}</p>
          </div>
        </div>
        <div class="callout mt16" v-if="f.networkMode==='playit' && !store.playit?.claimed"><ico n="info"></ico><div>playit.gg needs a <b>one-time approval</b> (one click). After creating the server, open its <b>Connect</b> tab and press <b>Connect playit.gg</b> - the app does the rest by itself.</div></div>
        <div class="callout good mt16" v-if="f.networkMode==='playit' && store.playit?.claimed"><ico n="check"></ico><div>playit.gg is connected - your server gets a public address automatically when it starts.</div></div>
      </div>

      <!-- step 5: review -->
      <div v-if="step===5" class="grid c2" style="align-items:start">
        <div class="card">
          <div class="row gap16">
            <span style="width:72px;height:72px;border-radius:16px;display:grid;place-items:center" :style="{background: f.color + '33'}"><pix-art :n="f.icon" :size="56"></pix-art></span>
            <div><h2>{{ f.name || defaultName }}</h2><div class="row mt8 gap6"><span class="badge blue">{{ typeInfo?.name }} {{ f.mcVersion }}</span><span class="badge">{{ f.memoryGb }} GB RAM</span><span class="badge gold" v-if="versionInfo?.bundled"><mc n="redstone" :s="14"></mc> Offline</span></div></div>
          </div>
          <div class="divider"></div>
          <table class="table small">
            <tr><td class="muted">Game mode</td><td>{{ MODES.find(m=>m.id===f.gamemode)?.n }}</td></tr>
            <tr><td class="muted">Difficulty</td><td>{{ DIFFS.find(m=>m.id===f.difficulty)?.n }}</td></tr>
            <tr><td class="muted">World</td><td>{{ WORLDS.find(m=>m.id===f.levelType)?.n }}{{ f.seed ? ' (seed ' + f.seed + ')' : '' }}</td></tr>
            <tr><td class="muted">Players</td><td>up to {{ f.maxPlayers }}</td></tr>
            <tr><td class="muted">Friends join with</td><td>{{ NET.find(m=>m.id===f.networkMode)?.n }}</td></tr>
            <tr><td class="muted">Saved in</td><td class="small">{{ store.info?.serversFolder }}</td></tr>
          </table>
        </div>
        <div class="card col gap16">
          <label class="row top" style="cursor:pointer"><input type="checkbox" v-model="f.acceptEula" style="margin-top:4px;width:18px;height:18px">
            <div>I agree to the <a @click.prevent="api.post('/api/app/open-url',{url:'https://aka.ms/MinecraftEULA'})">Minecraft End User License Agreement (EULA)</a>.<div class="hint">Mojang requires this to run any Minecraft server.</div></div></label>
          <label class="row" style="cursor:pointer"><input type="checkbox" v-model="f.startAfter" style="width:18px;height:18px"> Start the server right after it's created</label>
          <button class="btn primary xl" :class="{busy: creating}" :disabled="!f.acceptEula || creating" @click="create"><mc n="iron_pickaxe" :s="22"></mc> Create server!</button>
        </div>
      </div>

      <div class="row mt24" v-if="step>1">
        <button class="btn ghost" @click="back"><ico n="left"></ico> Back</button>
        <span class="grow"></span>
        <button class="btn primary lg" v-if="step<5" :disabled="!canNext" @click="next">Next <ico n="right"></ico></button>
      </div>
    </template>

    <!-- creating -->
    <div v-else class="card mining">
      <template v-if="failed">
        <mc n="tnt" :s="64"></mc>
        <h2>Something went wrong</h2>
        <p class="muted" style="max-width:640px;white-space:pre-wrap">{{ failed }}</p>
        <div class="row"><button class="btn" @click="go('server', createdId)">Open server</button><button class="btn primary" @click="go('home')">Back home</button></div>
      </template>
      <template v-else-if="!done">
        <div class="blocks"><span></span><span></span><span></span><span></span><span></span></div>
        <h2>Building your server...</h2>
        <div style="width:min(560px,90%)"><div class="progress striped"><div :style="{width: (created?.install?.percent || 2) + '%'}"></div></div></div>
        <p class="muted small" style="min-height:20px">{{ created?.install?.step || 'Getting ready' }}</p>
      </template>
      <template v-else>
        <mc n="firework_rocket" :s="64"></mc>
        <h1>Your server is ready!</h1>
        <p class="muted">{{ f.startAfter ? 'Starting it up for you...' : 'Press Start whenever you want to play.' }}</p>
        <div class="row mt8"><button class="btn primary lg" @click="go('server', createdId, f.startAfter ? 'console' : 'overview')"><ico n="right"></ico> Open my server</button></div>
      </template>
    </div>
  </div>`,
};
