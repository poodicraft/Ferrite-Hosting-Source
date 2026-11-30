import { store, api } from "../api.js";
import { go, uptime, fmtBytes, errToast, toast, sound } from "../util.js";
import { SPLASHES } from "../data.js";
import { promptBox } from "../components.js";

const { computed, ref, reactive } = Vue;

// Import an existing server: a folder (even with the server inside a sub folder) or a .zip server pack.
const ImportDialog = {
  emits: ["close"],
  setup(props, { emit }) {
    const step = ref("pick");
    const a = ref(null);
    const f = reactive({ name: "", type: "paper", mc: "", jar: "", memoryGb: 3, copy: true, acceptEula: false });
    const sysGb = computed(() => Math.max(2, Math.floor((store.info?.system?.ramMb || 8192) / 1024)));
    function fill(r) {
      a.value = r;
      Object.assign(f, { name: r.name, type: r.type, mc: r.mc || "", jar: r.jar || "", memoryGb: Math.round(r.memoryMb / 512) / 2,
        copy: !r.staging, acceptEula: r.eula });
      step.value = "form";
    }
    async function pickFolder() {
      try {
        const r = await api.post("/api/app/pick-folder", { title: "Pick the folder of the server you want to import" });
        if (!r.path) return;
        step.value = "analyzing";
        fill(await api.post("/api/servers/import/analyze", { path: r.path }));
      } catch (e) { step.value = "pick"; errToast(e, "Import"); }
    }
    async function pickZip() {
      try {
        const r = await api.post("/api/app/pick-file", { title: "Pick a server .zip", filter: "Zip files|*.zip" });
        if (!r.path) return;
        step.value = "analyzing";
        fill(await api.post("/api/servers/import/analyze-zip", { path: r.path }));
      } catch (e) { step.value = "pick"; errToast(e, "Import"); }
    }
    async function doImport() {
      if (!f.mc.trim()) { errToast(new Error("Enter the Minecraft version this server uses (for example 1.21.1)."), "One more thing"); return; }
      step.value = "importing";
      try {
        const s = await api.post("/api/servers/import", { picked: a.value.picked, root: a.value.root, name: f.name, type: f.type, mc: f.mc, jar: f.jar,
          memoryMb: Math.round(f.memoryGb * 1024), copy: f.copy, acceptEula: f.acceptEula, staging: a.value.staging });
        sound.success();
        toast("Server imported!", s.name);
        emit("close");
        go("server", s.id);
      } catch (e) { step.value = "form"; errToast(e, "Import failed"); }
    }
    function cancel() {
      if (a.value?.staging) api.post("/api/servers/import/cancel", { staging: a.value.staging }).catch(() => {});
      emit("close");
    }
    return { store, step, a, f, sysGb, pickFolder, pickZip, doImport, cancel };
  },
  template: `
  <modal title="Import a server" icon="folder" wide @close="cancel">
    <div v-if="step==='pick'" class="grid c2">
      <div class="mode-card" @click="pickFolder"><div class="em"><mc n="barrel" :s="40"></mc></div><h3>A server folder</h3><p>A server you already have (also modpacks and minigame servers). Everything comes along: plugins, mods, maps, settings.</p></div>
      <div class="mode-card" @click="pickZip"><div class="em"><mc n="bundle" :s="40"></mc></div><h3>A .zip file</h3><p>A downloaded server pack. It's unpacked into your Servers folder.</p></div>
    </div>
    <div v-else-if="step==='analyzing' || step==='importing'" class="center" style="padding:30px"><spinner></spinner><p class="muted mt12">{{ step==='analyzing' ? 'Looking at the server files...' : 'Importing...' }}</p></div>
    <div v-else-if="a" class="col gap16">
      <div class="callout" :class="a.found ? 'good' : 'warn'"><ico :n="a.found ? 'check' : 'warning'"></ico>
        <div><b>{{ a.found ? 'Server found' : 'No server files found here' }}</b><div class="small mono">{{ a.root }}</div>
          <div class="small" v-if="a.nested">The real server was inside a sub folder - that's the one that will be used.</div></div></div>
      <div class="row wrap gap6">
        <span class="badge blue" v-if="a.plugins"><mc n="paper" :s="14"></mc> {{ a.plugins }} plugins</span><span class="badge purple" v-if="a.mods"><mc n="iron_pickaxe" :s="14"></mc> {{ a.mods }} mods</span>
        <span class="badge green" v-for="w in a.worlds" :key="w"><mc n="grass_block" :s="14"></mc> {{ w }}</span><span class="badge" v-if="!a.worlds.length">No world yet</span>
      </div>
      <div class="grid c2">
        <div class="field"><label>Name</label><input class="input" v-model="f.name"></div>
        <div class="field"><label>Type</label><select class="select" v-model="f.type"><option v-for="t in store.types" :key="t.id" :value="t.id">{{ t.name }}</option></select></div>
        <div class="field"><label>Minecraft version</label><input class="input" v-model="f.mc" placeholder="e.g. 1.21.1"></div>
        <div class="field"><label>Start file</label><select class="select" v-model="f.jar"><option v-if="a.launch?.kind==='argsfile'" value="">{{ a.launch.argsFile }}</option><option v-for="j in a.jars" :key="j" :value="j">{{ j }}</option></select></div>
      </div>
      <div class="field"><label>Memory: {{ f.memoryGb }} GB</label><range-slider v-model="f.memoryGb" :min="1" :max="Math.max(2, sysGb - 1)" :step="0.5"></range-slider></div>
      <label class="row" v-if="!a.staging"><toggle v-model="f.copy"></toggle><div><b>Copy it into my Servers folder</b><div class="hint">Off = use the files where they are now.</div></div></label>
      <label class="row" v-if="!a.eula" style="cursor:pointer"><input type="checkbox" v-model="f.acceptEula"> I agree to the Minecraft EULA (needed to start it)</label>
    </div>
    <template #foot v-if="step==='form'"><button class="btn ghost" @click="cancel">Cancel</button><button class="btn primary" @click="doImport"><ico n="check"></ico> Import</button></template>
  </modal>`,
};

export default {
  components: { ImportDialog },
  setup() {
    const splash = SPLASHES[Math.floor(Math.random() * SPLASHES.length)];
    const online = computed(() => store.servers.filter(s => s.status === "running").length);
    const players = computed(() => store.servers.reduce((a, s) => a + (s.players?.length || 0), 0));
    const busy = ref({});
    const typeColor = t => store.types.find(x => x.id === t)?.color || "#5ec44a";

    async function power(s, action, ev) {
      ev?.stopPropagation();
      busy.value[s.id] = action;
      sound.click();
      try {
        await api.post(`/api/servers/${s.id}/${action}`);
        if (action === "start") toast("Starting " + s.name, "The world is loading...", "info", "play");
      } catch (e) { errToast(e, "Could not " + action); }
      finally { busy.value[s.id] = null; }
    }

    const importing = ref(false);
    function importServer() { importing.value = true; }

    return { store, splash, online, players, busy, power, go, uptime, fmtBytes, typeColor, importServer, importing, api };
  },
  template: `
  <div class="page">
    <import-dialog v-if="importing" @close="importing=false"></import-dialog>
    <div class="hero">
      <img class="hero-block" src="app.png" draggable="false">
      <div class="grow">
        <h1>Your Minecraft servers <span class="splash">{{ splash }}</span></h1>
        <p class="muted mt4">Create, start and control servers that run right here on your PC.</p>
        <div class="hero-stats">
          <span class="badge green"><span class="status-dot running" style="width:8px;height:8px"></span> {{ online }} online</span>
          <span class="badge blue"><ico n="users"></ico> {{ players }} players playing</span>
          <span class="badge purple"><mc n="command_block" :s="14"></mc> {{ store.servers.length }} servers</span>
          <span class="badge gold" v-if="store.info?.bundle?.length"><mc n="redstone" :s="14"></mc> {{ store.info.bundle.length }} types ready offline</span>
        </div>
      </div>
      <div class="col" style="align-items:flex-end">
        <button class="btn primary lg" @click="go('create')"><ico n="plus"></ico> New server</button>
        <button class="pc-only btn ghost sm" @click="importServer"><ico n="folder"></ico> Import existing</button>
      </div>
    </div>

    <empty-state v-if="!store.servers.length" art="pickaxe" title="No servers yet!" text="Create your first server - it only takes a minute, and the most popular server types work even without internet.">
      <button class="btn primary xl" @click="go('create')"><ico n="plus"></ico> Create my first server</button>
    </empty-state>

    <div class="server-grid" v-else>
      <div v-for="s in store.servers" :key="s.id" class="server-card" :style="{'--tc': s.color || typeColor(s.type)}" @click="go('server', s.id)">
        <div class="banner">
          <span class="type-chip badge" style="background:rgba(0,0,0,.45);color:#fff">{{ s.typeName }} {{ s.mcVersion }}</span>
          <div class="sicon-wrap"><server-icon :server="s" :size="64"></server-icon></div>
        </div>
        <div class="body">
          <div class="row between">
            <div class="name ellipsis">{{ s.name }}</div>
            <status-pill :s="s"></status-pill>
          </div>
          <div v-if="s.status==='installing'" class="install-bar">
            <div class="progress striped"><div :style="{width: (s.install?.percent||0) + '%'}"></div></div>
            <div class="tiny muted mt4 ellipsis">{{ s.install?.step }}</div>
          </div>
          <div v-else-if="s.installState==='failed'" class="small bad mt8 ellipsis">{{ s.installError }}</div>
          <div v-else class="meta">
            <span class="badge" v-if="s.status==='running'"><ico n="users"></ico> {{ s.players.length }}/{{ s.maxPlayers }}</span>
            <span class="badge" v-if="s.status==='running'"><mc n="clock_00" :s="14"></mc> {{ uptime(s.startedAt) }}</span>
            <span class="badge" v-if="s.status==='running' && s.ram"><ico n="ram"></ico> {{ fmtBytes(s.ram) }}</span>
            <span class="badge" v-if="s.status!=='running'"><ico n="router"></ico> Port {{ s.port }}</span>
            <span class="badge diamond" v-if="s.networkMode==='playit'"><mc n="logo:playit" :s="14"></mc> playit.gg</span>
            <span class="badge gold" v-if="s.networkMode==='upnp'"><mc n="repeater" :s="14"></mc> Port forwarding</span>
          </div>
          <div class="foot" v-if="s.status!=='installing' && s.installState!=='failed'">
            <div class="players-mini grow">
              <player-head v-for="p in s.players.slice(0,6)" :key="p.name" :name="p.name" :size="22" :title="p.name"></player-head>
              <span class="tiny faint" v-if="!s.players.length">{{ s.status==='running' ? 'Nobody online yet' : 'Last played ' + (s.lastStarted ? new Date(s.lastStarted).toLocaleDateString() : 'never') }}</span>
            </div>
            <button v-if="s.status==='stopped' || s.status==='crashed'" class="btn primary sm" :class="{busy: busy[s.id]}" @click="power(s,'start',$event)"><ico n="play"></ico> Start</button>
            <template v-else>
              <button class="btn sm icon" title="Restart" @click="power(s,'restart',$event)" :disabled="s.status!=='running'"><ico n="restart"></ico></button>
              <button class="btn danger sm" :class="{busy: busy[s.id]}" @click="power(s,'stop',$event)" :disabled="s.status==='stopping'"><ico n="stop"></ico> Stop</button>
            </template>
          </div>
        </div>
      </div>
      <div class="server-card new" @click="go('create')">
        <div><div class="plus"><ico n="plus"></ico></div><h3>New server</h3><p class="small mt4">Vanilla, Paper, Fabric, Forge...</p></div>
      </div>
    </div>
  </div>`,
};
