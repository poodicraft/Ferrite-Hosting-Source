import { store, api } from "../api.js";
import { errToast, toast, copy, ago, confetti, sound } from "../util.js";
import { confirmBox } from "../components.js";

const { ref, reactive, computed, onMounted, watch, nextTick } = Vue;

export default {
  setup() {
    const r = computed(() => store.remote);
    const busy = ref(null);
    const setup = reactive({ text: "", databaseUrl: "", webClientId: "" });
    const login = reactive({ mode: "signin", email: "", password: "" });
    const showSetup = ref(false);
    const deviceName = ref("");
    const qrSvg = ref("");
    const webClient = ref("");

    async function load() {
      try { store.remote = await api.get("/api/remote"); } catch (e) { errToast(e); }
    }
    onMounted(load);
    watch(() => store.remote?.deviceName, (n) => { if (n) deviceName.value = n; }, { immediate: true });
    watch(() => store.remote?.webClientId, (n) => { webClient.value = n || ""; }, { immediate: true });
    watch(() => store.remote?.setupCode, async (code) => {
      qrSvg.value = "";
      if (!code || !window.qrcode) return;
      const q = window.qrcode(0, "M");
      q.addData(code);
      q.make();
      qrSvg.value = q.createSvgTag({ cellSize: 4, margin: 3, scalable: true });
    }, { immediate: true });

    async function run(key, fn, okMsg) {
      busy.value = key;
      try { const res = await fn(); if (okMsg) toast(okMsg); return res; }
      catch (e) { errToast(e); }
      finally { busy.value = null; }
    }
    const saveConfig = () => run("config", async () => {
      const res = await api.post("/api/remote/config", { ...setup });
      store.remote = res.status;
      showSetup.value = false;
      if (res.warning) toast("Almost there", res.warning, "error", "warning", 12000);
      else { toast("Firebase connected!", "Now sign in.", "success"); sound.levelup(); }
    });
    const signIn = () => run("login", async () => {
      store.remote = await api.post("/api/remote/login", { email: login.email, password: login.password, create: login.mode === "signup" });
      login.password = "";
      sound.levelup(); confetti();
    });
    const google = () => run("google", async () => { await api.post("/api/remote/google"); toast("Finish in your browser", "A sign-in page opened in your web browser.", "success", "external", 7000); });
    const forgot = () => run("forgot", async () => {
      if (!login.email) throw new Error("Type your email first.");
      await api.post("/api/remote/reset-password", { email: login.email });
      toast("Email sent", "Check your inbox to reset the password.");
    });
    async function signOut() {
      if (!await confirmBox({ title: "Sign out?", text: "Phones can't reach this PC until you sign in again. Connected phones are forgotten.", ok: "Sign out", danger: true })) return;
      run("logout", async () => { store.remote = await api.post("/api/remote/logout"); });
    }
    const rename = () => run("rename", async () => { store.remote = await api.post("/api/remote/device", { name: deviceName.value }); }, "Name saved");
    const setEnabled = (v) => run("enabled", async () => { store.remote = await api.post("/api/remote/enabled", { enabled: v }); });
    const saveWebClient = () => run("webclient", async () => { store.remote = await api.post("/api/remote/web-client-id", { webClientId: webClient.value }); }, "Saved. Scan the new QR code on your phone.");
    async function removePhone(p) {
      if (!await confirmBox({ title: `Remove ${p.name}?`, text: "That phone won't be able to control this PC anymore (it can ask again).", ok: "Remove", danger: true })) return;
      run("rm" + p.id, async () => { store.remote = await api.del("/api/remote/phones/" + encodeURIComponent(p.id)); });
    }
    async function resetFirebase() {
      if (!await confirmBox({ title: "Change Firebase project?", text: "This signs you out and forgets connected phones.", ok: "Change", danger: true })) return;
      run("clear", async () => { store.remote = await api.post("/api/remote/config/clear"); showSetup.value = true; });
    }
    const revealApk = () => run("apk", () => api.post("/api/remote/apk/reveal"));
    const setStartup = (v) => run("startup", async () => { await api.put("/api/app/settings", { startWithWindows: v }); await load(); store.info.startWithWindows = v; }, v ? "The app will start hidden in the tray when Windows starts." : "");
    const setTray = (v) => run("tray", async () => { await api.put("/api/app/settings", { onClose: v ? "tray" : "ask" }); store.info.onClose = v ? "tray" : "ask"; await load(); });
    const openFirebase = () => api.post("/api/app/open-url", { url: "https://console.firebase.google.com/" }).catch(errToast);
    const statusInfo = computed(() => ({
      online: { cls: "good", icon: "check", text: "Ready! Your phone can reach this PC from anywhere." },
      connecting: { cls: "", icon: "refresh", text: "Connecting to Firebase..." },
      reconnecting: { cls: "warn", icon: "warning", text: "Reconnecting... " + (r.value?.error || "") },
      error: { cls: "bad", icon: "warning", text: r.value?.error || "Something went wrong." },
      off: { cls: "warn", icon: "power", text: "Phone remote is turned off." },
    }[r.value?.status] || { cls: "", icon: "info", text: r.value?.status }));
    return { store, r, busy, setup, login, showSetup, deviceName, qrSvg, webClient, saveConfig, signIn, google, forgot, signOut, rename, setEnabled, saveWebClient,
      removePhone, resetFirebase, revealApk, setStartup, setTray, openFirebase, statusInfo, copy, ago };
  },
  template: `
  <div class="page">
    <div class="page-head"><div class="grow"><h1>Phone remote</h1><div class="sub">Start, stop and manage your servers from your phone - from anywhere.</div></div></div>
    <div v-if="!r" class="center" style="padding:40px"><spinner></spinner></div>

    <!-- 1. not in this build -->
    <div v-else-if="!r.configured" class="card"><div class="callout warn"><ico n="warning"></ico><div><b>The phone remote is not set up in this version of the app yet.</b><div class="small muted mt4">The app's Firebase project (firebase-config.json) is missing. See README.md.</div></div></div></div>

    <!-- 2. Sign in -->
    <div v-else-if="!r.signedIn" class="grid c2" style="align-items:start">
      <div class="card">
        <div class="card-title"><ico n="key"></ico><h3>Sign in on this PC</h3></div>
        <p class="muted small mb12">Use the same account on your phone. Your phone will then list this PC.</p>
        <button class="btn lg google-btn" :class="{busy: busy==='google'}" @click="google">
          <svg width="20" height="20" viewBox="0 0 48 48"><path fill="#FFC107" d="M43.6 20.5H42V20H24v8h11.3C33.7 32.7 29.2 36 24 36c-6.6 0-12-5.4-12-12s5.4-12 12-12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 12.9 4 4 12.9 4 24s8.9 20 20 20 20-8.9 20-20c0-1.3-.1-2.4-.4-3.5z"/><path fill="#FF3D00" d="M6.3 14.7l6.6 4.8C14.7 15.1 19 12 24 12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 16.3 4 9.7 8.3 6.3 14.7z"/><path fill="#4CAF50" d="M24 44c5.2 0 9.9-2 13.4-5.2l-6.2-5.2C29.2 35.1 26.7 36 24 36c-5.2 0-9.6-3.3-11.3-8l-6.5 5C9.5 39.6 16.2 44 24 44z"/><path fill="#1976D2" d="M43.6 20.5H42V20H24v8h11.3c-.8 2.2-2.2 4.2-4.1 5.6l6.2 5.2C37 39.2 44 34 44 24c0-1.3-.1-2.4-.4-3.5z"/></svg>
          Continue with Google</button>
        <div class="or-line"><span>or with email</span></div>
        <div class="seg mb12"><button :class="{on: login.mode==='signin'}" @click="login.mode='signin'">Sign in</button><button :class="{on: login.mode==='signup'}" @click="login.mode='signup'">Create account</button></div>
        <form class="col gap10" @submit.prevent="signIn">
          <input class="input" type="email" v-model="login.email" placeholder="Email" autocomplete="email">
          <input class="input" type="password" v-model="login.password" placeholder="Password (6+ characters)" autocomplete="current-password">
          <div class="row"><button class="btn primary" :class="{busy: busy==='login'}" :disabled="!login.email || !login.password"><ico n="check"></ico> {{ login.mode==='signup' ? 'Create account' : 'Sign in' }}</button>
            <span class="grow"></span><a class="small" v-if="login.mode==='signin'" @click="forgot">Forgot password?</a></div>
        </form>
      </div>
      <div class="card">
        <div class="card-title"><ico n="phone"></ico><h3>How it works</h3></div>
        <ol class="setup-steps"><li>Sign in here.</li><li>Install the phone app (from the <b>release</b> folder) and sign in with the same account.</li><li>Tap this PC on the phone, then press <b>Allow</b> here.</li></ol>
      </div>
    </div>

    <!-- 3. Ready -->
    <div v-else class="grid c2" style="align-items:start">
      <div class="col gap16">
        <div class="card">
          <div class="card-title"><ico n="phone"></ico><h3>This PC</h3><span class="grow"></span><toggle :model-value="r.enabled" @change="setEnabled"></toggle></div>
          <div class="callout" :class="statusInfo.cls"><ico :n="statusInfo.icon"></ico><div>{{ statusInfo.text }}<div class="tiny muted" v-if="r.phoneLive"><ico n="phone"></ico> A phone is looking right now.</div></div></div>
          <div class="field mt12"><label>PC name (shown on your phone)</label>
            <div class="input-group"><input class="input" v-model="deviceName" maxlength="40" @keyup.enter="rename"><button class="btn" :class="{busy: busy==='rename'}" :disabled="deviceName===r.deviceName" @click="rename">Save</button></div></div>
          <div class="row mt12 small"><span class="muted">Signed in as</span>&nbsp;<b>{{ r.email || r.displayName }}</b><span class="grow"></span><button class="btn sm ghost" @click="signOut"><ico n="door"></ico> Sign out</button></div>
        </div>
        <div class="card">
          <div class="card-title"><ico n="users"></ico><h3>Connected phones</h3><span class="badge">{{ r.phones.length }}</span></div>
          <div v-if="!r.phones.length" class="muted small">No phones yet. Connect one with the steps on the right.</div>
          <div v-for="p in r.phones" :key="p.id" class="phone-row">
            <div class="phone-ico"><ico n="phone"></ico></div>
            <div class="grow"><b>{{ p.name }}</b><div class="tiny muted">Added {{ ago(p.approvedAt) }}<span v-if="p.lastUsed"> · used {{ ago(p.lastUsed) }}</span></div></div>
            <button class="btn sm ghost" :class="{busy: busy==='rm'+p.id}" @click="removePhone(p)"><ico n="trash"></ico> Remove</button>
          </div>
          <div v-for="q in r.pending" :key="q.id" class="phone-row pending">
            <div class="phone-ico"><ico n="clock"></ico></div>
            <div class="grow"><b>{{ q.phoneName }}</b><div class="tiny muted">wants to connect · code {{ q.code }}</div></div>
            <button class="btn sm primary" @click="store.pairPrompt = q">Review</button>
          </div>
        </div>
        <div class="card">
          <div class="card-title"><ico n="power"></ico><h3>Keep this PC reachable</h3></div>
          <p class="muted small mb12">Your phone can only reach this PC while the app is running.</p>
          <label class="row mb12"><toggle :model-value="r.startWithWindows" @change="setStartup"></toggle><div><b>Start with Windows</b><div class="hint">Starts hidden in the tray, so your phone works after a restart.</div></div></label>
          <label class="row"><toggle :model-value="r.onClose==='tray'" @change="setTray"></toggle><div><b>Closing the window hides it to the tray</b><div class="hint">Servers and the phone remote keep working. Exit from the tray icon.</div></div></label>
        </div>
      </div>
      <div class="col gap16">
        <div class="card">
          <div class="card-title"><ico n="qr"></ico><h3>Connect your phone</h3></div>
          <ol class="setup-steps">
            <li><b>Install the phone app</b> (Android).
              <div class="hint" v-if="r.apk">It's in the <b>release</b> folder: <span class="mono">{{ r.apk.split(/[\\\\/]/).pop() }}</span>. Copy it to your phone (USB, Google Drive, WhatsApp to yourself...) and open it. Allow "install unknown apps" if Android asks.</div>
              <div class="hint" v-else>Find <b>Ferrite Hosting.apk</b> in the <b>release</b> folder next to this app.</div>
              <button class="btn sm mt8" v-if="r.apk" :class="{busy: busy==='apk'}" @click="revealApk"><ico n="folder"></ico> Show the APK file</button></li>
            <li><b>Open it and sign in</b> with <b>{{ r.email || 'the same account' }}</b>.</li>
            <li><b>Tap "{{ r.deviceName }}"</b>, then press <b>Allow</b> here when this PC asks.</li>
          </ol>
        </div>
        </div>
    </div>
  </div>`,
};
