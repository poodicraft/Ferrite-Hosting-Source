import { store, api } from "../api.js";
import { errToast, toast, sound, fmtBytes } from "../util.js";
import { confirmBox } from "../components.js";

const { ref, computed, onMounted, watch } = Vue;

const THEMES = [
  { id: "night", n: "Overworld Night", a: "#0b0d1f", b: "#2b2463", c: "#1a3b2a" },
  { id: "day", n: "Overworld Day", a: "#7ec8ff", b: "#e1f4ff", c: "#6fbf4e" },
  { id: "nether", n: "The Nether", a: "#1a0505", b: "#6b1c10", c: "#4a1210" },
  { id: "end", n: "The End", a: "#07050d", b: "#2c1b4f", c: "#d8d49a" },
];

export default {
  setup() {
    const javaBusy = ref(null);
    const moving = ref(false);
    async function setSetting(k, v) {
      try {
        await api.put("/api/app/settings", { [k]: v });
        store.info[k] = v;
        if (k === "theme") document.documentElement.dataset.theme = v;
        if (k === "animations") document.body.classList.toggle("no-anim", !v);
        sound.click();
      } catch (e) { errToast(e); }
    }
    async function changeFolder() {
      try {
        const r = await api.post("/api/app/pick-folder", { title: "Where should your servers be saved?", initial: store.info.serversFolder });
        if (!r.path) return;
        let move = false;
        if (store.servers.length) {
          const c = await confirmBox({ title: "Move your existing servers?", text: `New servers will be created in:<br><b>${r.path}</b><br><br>Do you also want to <b>move</b> your existing servers there? (Otherwise they stay where they are and still show up in the app.)`, ok: "Move them", cancel: "Keep them where they are" });
          move = !!c;
        }
        moving.value = true;
        const res = await api.post("/api/app/servers-folder", { path: r.path, move });
        store.info.serversFolder = res.serversFolder;
        toast("Servers folder changed", res.serversFolder, "success", "folder");
      } catch (e) { errToast(e, "Could not change the folder"); }
      finally { moving.value = false; }
    }
    async function downloadJava(major) {
      javaBusy.value = major;
      try { await api.post(`/api/java/${major}/download`); store.info = await api.get("/api/app/info"); toast(`Java ${major} installed`, ""); }
      catch (e) { errToast(e, "Java download failed"); }
      finally { javaBusy.value = null; }
    }
    const open = what => api.post("/api/app/open", { what }).catch(e => errToast(e));
    const typeName = id => store.types.find(t => t.id === id)?.name || id;
    const bundleSize = computed(() => (store.info?.bundle || []).reduce((a, b) => a + b.size, 0));
    const haveJava = m => (store.info?.javas || []).some(j => j.major === m);
    // quick start buttons: which server they're for
    const qsId = ref((() => { try { return localStorage.getItem("mcsh-qs-server"); } catch { return null; } })());
    const qsServer = computed(() => store.servers.find(s => s.id === qsId.value) || store.servers[0] || null);
    watch(qsId, v => { try { localStorage.setItem("mcsh-qs-server", v); } catch {} });
    return { store, THEMES, setSetting, changeFolder, moving, downloadJava, javaBusy, open, typeName, fmtBytes, bundleSize, haveJava, qsId, qsServer };
  },
  template: `
  <div class="page" v-if="store.info">
    <div class="page-head"><div class="grow"><h1>Settings</h1><div class="sub">Make the app yours.</div></div></div>
    <div class="grid c2" style="align-items:start">
      <div class="col gap16">
        <div class="card">
          <div class="card-title"><ico n="folder"></ico><h3>Servers folder</h3></div>
          <p class="muted small mb12">New servers are created here. You can change it any time.</p>
          <div class="copy-box"><span class="addr" style="font-size:13.5px">{{ store.info.serversFolder }}</span><button class="pc-only btn sm" @click="open('servers')"><ico n="external"></ico> Open</button></div>
          <button class="pc-only btn primary mt12" :class="{busy: moving}" @click="changeFolder"><ico n="folder"></ico> Change folder...</button>
        </div>
        <div class="card">
          <div class="card-title"><ico n="palette"></ico><h3>Theme</h3></div>
          <div class="theme-cards">
            <div v-for="t in THEMES" :key="t.id" class="theme-card" :class="{on: store.info.theme===t.id}" @click="setSetting('theme', t.id)">
              <div class="pv" :style="{background: 'linear-gradient(180deg,' + t.a + ',' + t.b + ')'}"><i :style="{background: t.c}"></i></div>
              <div class="tn small">{{ t.n }}</div>
            </div>
          </div>
          <div class="divider"></div>
          <label class="row mb12"><toggle :model-value="store.info.sounds" @change="v => setSetting('sounds', v)"></toggle><div><b>Sound effects</b><div class="hint">Little blips and dings.</div></div></label>
          <label class="row"><toggle :model-value="store.info.animations" @change="v => setSetting('animations', v)"></toggle><div><b>Animations</b><div class="hint">Moving background, confetti and bouncing blocks.</div></div></label>
        </div>
        <div class="card">
          <div class="card-title"><ico n="power"></ico><h3>When I close the app</h3></div>
          <p class="muted small mb12">What should happen to servers that are still running?</p>
          <div class="seg">
            <button :class="{on: store.info.onClose==='ask'}" @click="setSetting('onClose','ask')">Ask me</button>
            <button :class="{on: store.info.onClose==='stop'}" @click="setSetting('onClose','stop')">Stop them safely</button>
            <button :class="{on: store.info.onClose==='background'}" @click="setSetting('onClose','background')">Keep running</button>
            <button :class="{on: store.info.onClose==='tray'}" @click="setSetting('onClose','tray')">Hide to tray</button>
          </div>
          <div class="hint mt8">"Keep running" lets servers stay online in the background. "Hide to tray" keeps the whole app running in the tray, so the phone remote still works.</div>
        </div>
      </div>
      <div class="col gap16">
        <div class="card">
          <div class="card-title"><ico n="zap"></ico><h3>Built-in server files (offline)</h3><span class="badge gold">{{ fmtBytes(bundleSize) }}</span></div>
          <p class="muted small mb12">These are inside the app, so creating them needs no internet. Other versions are downloaded when you pick them.</p>
          <table class="table small">
            <tr v-for="b in store.info.bundle" :key="b.type"><td><pix-art :n="b.type" :size="20"></pix-art></td><td><b>{{ typeName(b.type) }}</b></td><td>{{ b.mc }}</td><td class="muted">{{ b.loader || '' }}</td><td class="right muted">{{ fmtBytes(b.size) }}</td></tr>
          </table>
        </div>
        <div class="card">
          <div class="card-title"><ico n="cpu"></ico><h3>Java</h3></div>
          <p class="muted small mb12">Servers need Java. The right version is picked automatically.</p>
          <table class="table small">
            <tr v-for="j in store.info.javas" :key="j.home"><td><b>Java {{ j.major }}</b></td><td class="muted">{{ j.version }}</td><td><span class="badge" :class="j.source==='bundled' ? 'gold' : 'blue'">{{ j.source==='bundled' ? 'built in' : 'downloaded' }}</span></td></tr>
          </table>
          <div class="row mt12 wrap"><span class="small muted">Older Minecraft versions need older Java:</span>
            <button v-for="m in [21, 17, 8]" :key="m" class="btn sm" :disabled="haveJava(m)" :class="{busy: javaBusy===m}" @click="downloadJava(m)"><ico :n="haveJava(m) ? 'check' : 'download'"></ico> Java {{ m }}</button></div>
        </div>
        <div class="card">
          <div class="card-title"><ico n="info"></ico><h3>About</h3></div>
          <div class="row"><img src="app.png" style="width:56px;height:56px"><div><b class="pixel" style="font-size:18px">Ferrite Hosting</b><div class="small muted">Version {{ store.info.version }} · {{ store.info.system.cpus }} CPU threads · {{ Math.round(store.info.system.ramMb/1024) }} GB RAM</div></div></div>
          <div class="row mt12 wrap"><button class="pc-only btn sm" @click="open('root')"><ico n="folder"></ico> App folder</button><button class="pc-only btn sm" @click="open('logs')"><ico n="file"></ico> App logs</button></div>
          <div class="hint mt12">Not affiliated with Mojang or Microsoft. Minecraft is a trademark of Mojang Synergies AB.</div>
        </div>
      </div>
    </div>
    <div class="card mt16">
      <div class="card-title"><ico n="rocket"></ico><h3>Quick start buttons</h3></div>
      <p class="muted small mb12">Start a server in one click, right from your PC's desktop or your phone's home screen.</p>
      <div class="row mb16" v-if="store.servers.length">
        <label class="label" for="qs-server">Server</label>
        <select id="qs-server" class="select" style="max-width:340px" :value="qsServer && qsServer.id" @change="e => qsId = e.target.value">
          <option v-for="s in store.servers" :key="s.id" :value="s.id">{{ s.name }}</option>
        </select>
      </div>
      <quick-start-panel v-if="qsServer" :s="qsServer"></quick-start-panel>
      <p v-else class="muted">Create a server first, then you can add a button for it here.</p>
    </div>
  </div>`,
};
