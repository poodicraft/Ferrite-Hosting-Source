import { store, api, boot, on, serverById, launchParams } from "./api.js";
import { go, syncRoute, toast, sound, confetti, errToast } from "./util.js";
import { registerCommon } from "./components.js";
import { registerQuickStart, quickLaunch } from "./quickstart.js";
import Dashboard from "./views/dashboard.js";
import Create from "./views/create.js";
import Server from "./views/server.js";
import Network from "./views/network.js";
import Settings from "./views/settings.js";
import Remote from "./views/remote.js";

const { createApp, computed, ref, onMounted, watch } = Vue;

function buildBackground() {
  const bg = document.getElementById("bg");
  bg.innerHTML = `<div class="stars"></div><div class="stars2"></div><div class="cloud"></div><div class="cloud c2"></div><div class="cloud c3"></div>
  <div class="embers">${Array.from({ length: 18 }, (_, i) => `<i style="left:${(i * 53) % 100}%;animation-delay:${-(i * 1.7) % 14}s;animation-duration:${10 + (i % 5) * 2}s"></i>`).join("")}</div>
  <div class="hills"><svg viewBox="0 0 1200 120" preserveAspectRatio="none">
    <path fill="var(--hill2)" d="M0 70 h80 v-16 h60 v-12 h90 v20 h70 v-30 h110 v18 h80 v-8 h120 v22 h90 v-26 h100 v14 h90 v-10 h120 v20 h110 v-12 h80 V120 H0z"/>
    <path fill="var(--hill1)" d="M0 92 h120 v-10 h90 v-14 h110 v18 h80 v-8 h140 v12 h100 v-20 h120 v16 h90 v-6 h130 v10 h100 v-12 h120 V120 H0z"/></svg></div>`;
}

const App = {
  components: { Dashboard, Create, Server, Network, Settings, Remote },
  setup() {
    const view = computed(() => ({ home: "dashboard", create: "create", server: "server", network: "network", settings: "settings", phone: "remote" }[store.route.name] || "dashboard"));
    const remember = ref(false);
    const failed = ref(null);

    async function exitApp(mode) {
      const running = store.closeRequest?.running?.length;
      store.closeRequest = null;
      try { await api.post("/api/app/exit", { mode, remember: remember.value }); if (mode === "stop" && running) store.shuttingDown = { stopping: running }; }
      catch (e) { errToast(e); }
    }
    const pairBusy = ref(false);
    async function answerPair(ok) {
      const p = store.pairPrompt;
      if (!p) return;
      pairBusy.value = true;
      try {
        store.remote = await api.post(`/api/remote/pair/${encodeURIComponent(p.id)}/${ok ? "approve" : "deny"}`);
        if (ok) { sound.levelup(); confetti(); toast("Phone connected!", p.phoneName + " can now control your servers.", "success", "check"); }
      } catch (e) { errToast(e); }
      finally { pairBusy.value = false; store.pairPrompt = (store.remote?.pending || [])[0] || null; }
    }
    function cancelExit() { store.closeRequest = null; api.post("/api/app/cancel-exit").catch(() => {}); }
    async function toggleSounds() {
      const v = !store.info.sounds;
      store.info.sounds = v;
      api.put("/api/app/settings", { sounds: v }).catch(() => {});
      if (v) sound.pop();
    }
    async function cycleTheme() {
      const order = ["night", "day", "nether", "end"];
      const next = order[(order.indexOf(store.info.theme) + 1) % order.length];
      store.info.theme = next;
      document.documentElement.dataset.theme = next;
      api.put("/api/app/settings", { theme: next }).catch(() => {});
      sound.click();
    }
    const themeIcon = computed(() => ({ night: "moon", day: "sun", nether: "bolt", end: "star" }[store.info?.theme] || "moon"));
    // new page -> start at the top
    watch(() => [store.route.name, store.route.id, store.route.tab, store.route.sub].join("/"), () => {
      const m = document.querySelector(".main");
      if (m) m.scrollTop = 0;
    });

    onMounted(async () => {
      buildBackground();
      syncRoute();
      window.addEventListener("hashchange", syncRoute);
      try {
        await boot();
        document.documentElement.dataset.theme = store.info.theme || "night";
        const phoneQs = window.MCSH?.takeQuickStart?.();
        if (phoneQs) quickLaunch(phoneQs, { start: true });          // a home-screen shortcut: ask the PC to start it
        else if (launchParams.qs) quickLaunch(launchParams.qs);      // the desktop shortcut: the PC already started it
        else if (launchParams.open) go("server", launchParams.open, "overview");
        document.body.classList.toggle("no-anim", store.info.animations === false);
      } catch (e) { failed.value = e.message; }
    });

    // one-click starts: the desktop shortcut file (PC window) and home-screen shortcuts (phone)
    window.__quickLaunch = id => quickLaunch(id);   // the PC window: it starts the server itself
    on("quickLaunchError", d => { if (store.quickLaunch?.id === d.id) store.quickLaunch = { ...store.quickLaunch, error: d.error }; });
    window.__openServer = id => go("server", id, "overview");
    window.addEventListener("mcsh-quickstart", e => quickLaunch(e.detail, { start: true }));

    // global notifications
    on("ready", d => {
      sound.levelup();
      toast("Server online!", d.name + " is ready - time to play!", "success", "play", 5000);
      if (store.route.id === d.id) confetti();
    });
    on("stopped", d => { if (d.crashed) { sound.error(); toast("Server crashed", d.name + " stopped unexpectedly. Check the console.", "error", "warning", 8000); } });
    on("player", d => {
      const s = serverById(d.id);
      if (d.joined) { sound.pop(); toast(d.name + " joined", s ? s.name : "", "info", "users", 3500); }
      else { sound.leave(); toast(d.name + " left", s ? s.name : "", "info", "door", 2500); }
    });
    on("toast", d => toast(d.title, d.text, d.kind || "success"));
    on("installed", d => toast("Server created!", d.name, "success", "check"));

    on("remotePair", () => { sound.pop(); });
    const phoneExit = () => window.MCSH && window.MCSH.exit();
    return { phoneExit, store, view, go, exitApp, cancelExit, remember, failed, toggleSounds, cycleTheme, themeIcon, answerPair, pairBusy };
  },
  template: `
  <div v-if="failed" class="close-overlay"><div><mc n="redstone_torch_off" :s="64"></mc><h2>Could not connect</h2><p class="muted mt8">{{ failed }}</p><button class="btn primary mt16" onclick="location.reload()">Try again</button></div></div>
  <div class="shell" v-else-if="store.ready">
    <aside class="sidebar">
      <div class="brand"><img src="app.png" draggable="false"><div class="txt"><div class="t1">Ferrite</div><div class="t2">Hosting</div></div></div>
      <nav class="nav">
        <a :class="{active: store.route.name==='home'}" @click="go('home')"><ico n="home"></ico><span class="label">My servers</span></a>
        <a :class="{active: store.route.name==='create'}" @click="go('create')"><ico n="plus"></ico><span class="label">New server</span></a>
        <a :class="{active: store.route.name==='network'}" @click="go('network')"><ico n="globe"></ico><span class="label">Connect & IP</span></a>
        <a class="pc-only" :class="{active: store.route.name==='phone'}" @click="go('phone')"><ico n="phone"></ico><span class="label">Phone remote</span><span class="nav-dot" v-if="store.remote && store.remote.status==='online'"></span></a>
        <a :class="{active: store.route.name==='settings'}" @click="go('settings')"><ico n="gear"></ico><span class="label">Settings</span></a>
      </nav>
      <div class="side-title">Servers</div>
      <div class="side-servers">
        <div v-for="s in store.servers" :key="s.id" class="side-server" :class="{active: store.route.id===s.id}" @click="go('server', s.id)">
          <server-icon :server="s" :size="26"></server-icon>
          <span class="ellipsis grow">{{ s.name }}</span>
          <span class="status-dot" :class="s.status" :title="s.status"></span>
        </div>
        <div v-if="!store.servers.length" class="tiny faint" style="padding:6px 12px">No servers yet</div>
      </div>
      <div class="side-foot">
        <button class="btn sm ghost icon" :title="'Theme: ' + store.info.theme" @click="cycleTheme"><ico :n="themeIcon"></ico></button>
        <button class="btn sm ghost icon" :title="store.info.sounds ? 'Sounds on' : 'Sounds off'" @click="toggleSounds"><ico :n="store.info.sounds ? 'sound' : 'mute'"></ico></button>
        <span class="grow"></span>
        <span class="tiny" :class="store.connected ? 'ok' : 'bad'" :title="store.connected ? 'Connected' : 'Reconnecting...'">{{ store.connected ? '● live' : '○ ...' }}</span>
      </div>
    </aside>
    <main class="main">
      <div class="phone-bar" v-if="store.phone">
        <button class="btn ghost sm icon" title="My PCs" @click="phoneExit"><ico n="left"></ico></button>
        <img src="app.png" draggable="false">
        <div class="grow"><b>{{ store.phonePc }}</b><div class="tiny" :class="store.connected ? 'ok' : 'bad'">{{ store.connected ? '● connected' : '○ reconnecting...' }}</div></div>
        <button class="btn ghost sm icon" @click="cycleTheme"><ico :n="themeIcon"></ico></button>
      </div>
      <component :is="view" :key="store.route.name + (store.route.id||'')"></component></main>
  </div>
  <div v-else class="close-overlay" style="background:transparent"><div><spinner></spinner><p class="muted mt12 pixel">Loading...</p></div></div>

  <toasts></toasts>
  <global-modal></global-modal>
  <quick-launch></quick-launch>

  <modal v-if="store.closeRequest" title="Close the app?" icon="power" @close="cancelExit">
    <p class="muted" style="line-height:1.5">These servers are still running: <b>{{ store.closeRequest.running.join(', ') }}</b>.</p>
    <div class="col gap6 mt16">
      <button class="btn primary lg" @click="exitApp('stop')"><ico n="stop"></ico> Stop them safely and exit</button>
      <button class="btn lg" @click="exitApp('background')"><ico n="power"></ico> Keep them running in the background</button>
      <button class="btn lg" @click="exitApp('tray')"><ico n="phone"></ico> Hide to the tray (phone remote keeps working)</button>
    </div>
    <label class="row mt16 small" style="cursor:pointer"><input type="checkbox" v-model="remember"> Remember my choice</label>
    <template #foot><button class="btn ghost" @click="cancelExit">Cancel</button></template>
  </modal>

  <modal v-if="store.pairPrompt" title="A phone wants to connect" icon="phone" @close="answerPair(false)">
    <div class="pair-prompt">
      <div class="pair-phone"><ico n="phone"></ico></div>
      <div><b style="font-size:18px">{{ store.pairPrompt.phoneName }}</b><div class="muted small" v-if="store.pairPrompt.model">{{ store.pairPrompt.model }}</div></div>
    </div>
    <p class="muted mt12" style="line-height:1.5">If you allow it, this phone can start, stop and manage your servers from anywhere. Check that the phone shows the same code:</p>
    <div class="pair-code">{{ store.pairPrompt.code }}</div>
    <p class="tiny muted">Didn't ask from your phone? Press Deny.</p>
    <template #foot><button class="btn ghost" :disabled="pairBusy" @click="answerPair(false)">Deny</button><button class="btn primary" :class="{busy: pairBusy}" @click="answerPair(true)"><ico n="check"></ico> Allow</button></template>
  </modal>

  <div v-if="store.shuttingDown" class="close-overlay"><div><spinner></spinner><h2 class="mt16">Saving your worlds...</h2><p class="muted mt8">Stopping {{ store.shuttingDown.stopping || '' }} server(s) safely. The app closes by itself.</p></div></div>`,
};

const app = createApp(App);
registerCommon(app);
registerQuickStart(app);
app.config.errorHandler = (err) => { console.error(err); };
app.mount("#app");
