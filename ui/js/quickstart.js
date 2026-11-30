// Quick start: one click (or tap) starts a server from the PC's desktop or the phone's home screen.
import { store, api, serverById, on } from "./api.js";
import { go, toast, sound, confetti, errToast } from "./util.js";
import { mcSrc, TYPE_ICON, CHOICE_TEX } from "./components.js";

const { ref, computed, watch, onMounted, onBeforeUnmount } = Vue;
const PHONE = window.MCSH || null;

// ------------------------------------------------------------------ launching
/** Opens a server's page with the launch screen, and starts it if it's off. */
export function quickLaunch(id, opts = {}) {
  const s = serverById(id);
  if (!s) { toast("Server not found", "It may have been deleted.", "error", "warning"); return; }
  go("server", id, "overview");
  store.quickLaunch = { id, at: Date.now(), error: null };
  if (opts.start && (s.status === "stopped" || s.status === "crashed"))
    api.post(`/api/servers/${id}/start`).catch(e => { if (store.quickLaunch?.id === id) store.quickLaunch = { ...store.quickLaunch, error: e.message }; });
}

/** The big, happy "Starting... / It's online!" screen. */
const QuickLaunch = {
  setup() {
    const ql = computed(() => store.quickLaunch);
    const s = computed(() => ql.value && serverById(ql.value.id));
    const phase = computed(() => {
      const v = s.value;
      if (!v) return "gone";
      if (ql.value.error || v.status === "crashed") return "error";
      if (v.status === "running") return "online";
      if (v.status === "stopping" || v.status === "stopped") return v.status === "stopped" && Date.now() - ql.value.at < 4000 ? "starting" : "stopped";
      return "starting";
    });
    let timer = null;
    const close = () => { clearTimeout(timer); store.quickLaunch = null; };
    watch(phase, p => {
      clearTimeout(timer);
      if (p === "online") { sound.levelup(); confetti(); timer = setTimeout(close, 5000); }
      else if (p === "error") sound.error();
    });
    const onKey = e => { if (e.key === "Escape" && store.quickLaunch) close(); };
    onMounted(() => window.addEventListener("keydown", onKey));
    onBeforeUnmount(() => window.removeEventListener("keydown", onKey));
    return { ql, s, phase, close };
  },
  template: `
  <div class="ql-back" v-if="ql && s" @click.self="close">
    <div class="ql-card" :class="phase" role="dialog" aria-modal="true" :aria-label="s.name">
      <div class="ql-orb">
        <span class="ql-ring"></span><span class="ql-ring r2"></span><span class="ql-ring r3"></span>
        <server-icon :server="s" :size="96"></server-icon>
        <span class="ql-badge" v-if="phase==='online'"><ico n="check"></ico></span>
      </div>
      <h2 aria-live="polite">{{ phase==='online' ? s.name + ' is online!' : phase==='error' ? "Couldn't start " + s.name : phase==='stopped' ? s.name + ' is off' : 'Starting ' + s.name + '...' }}</h2>
      <p class="muted">{{ phase==='online' ? 'Your friends can join now. Have fun!' : phase==='error' ? (ql.error || s.lastError || 'Check the console for the details.') : phase==='stopped' ? 'Press Start to turn it on.' : (s.statusText || 'Getting the world ready...') }}</p>
      <div class="ql-bar" v-if="phase==='starting'"><i></i></div>
      <div class="row mt16" style="justify-content:center">
        <button class="btn primary" @click="close"><ico :n="phase==='online' ? 'play' : 'check'"></ico> {{ phase==='online' ? "Let's play!" : 'OK' }}</button>
      </div>
    </div>
  </div>`,
};

// ------------------------------------------------------------------ the phone's home-screen picture
function loadImage(src) {
  return new Promise((resolve, reject) => { const i = new Image(); i.onload = () => resolve(i); i.onerror = reject; i.src = src; });
}
function mix(hex, to, t) {
  const p = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16));
  const a = p(/^#[0-9a-f]{6}$/i.test(hex) ? hex : "#5ec44a"), b = p(to);
  return "rgb(" + a.map((v, i) => Math.round(v + (b[i] - v) * t)).join(",") + ")";
}
/** A 432 px adaptive icon: the server's picture on its color, with a green play badge (all inside the launcher's safe zone). */
export async function shortcutIcon(s) {
  const N = 432, c = document.createElement("canvas");
  c.width = c.height = N;
  const g = c.getContext("2d");
  const bg = g.createLinearGradient(0, 0, 0, N);
  bg.addColorStop(0, mix(s.color, "#ffffff", 0.18));
  bg.addColorStop(1, mix(s.color, "#000000", 0.5));
  g.fillStyle = bg;
  g.fillRect(0, 0, N, N);
  let src = mcSrc(TYPE_ICON[s.icon] || CHOICE_TEX[s.icon] || "grass_block");
  if (s.hasServerIcon) {
    try { src = PHONE ? "data:image/png;base64," + await PHONE.request("GET", `/api/servers/${s.id}/icon`) : api.u(`/api/servers/${s.id}/icon`); } catch {}
  }
  try {
    const img = await loadImage(src);
    const sz = N * 0.4;
    g.imageSmoothingEnabled = img.width > 64;
    g.shadowColor = "rgba(0,0,0,.35)"; g.shadowOffsetY = 8; g.shadowBlur = 12;
    g.drawImage(img, (N - sz) / 2, (N - sz) / 2 - N * 0.03, sz, sz);
    g.shadowColor = "transparent";
  } catch {}
  const r = N * 0.085, x = N * 0.655, y = N * 0.655;
  const b = g.createLinearGradient(0, y - r, 0, y + r);
  b.addColorStop(0, "#78e66e"); b.addColorStop(1, "#289a3c");
  g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fillStyle = b; g.fill();
  g.lineWidth = N * 0.012; g.strokeStyle = "#fff"; g.stroke();
  g.beginPath(); g.moveTo(x - r * 0.3, y - r * 0.5); g.lineTo(x - r * 0.3, y + r * 0.5); g.lineTo(x + r * 0.5, y); g.closePath();
  g.fillStyle = "#fff"; g.fill();
  return c.toDataURL("image/png");
}

// ------------------------------------------------------------------ the settings panel (server tab + app settings)
const QuickStartPanel = {
  props: { s: Object },
  setup(props) {
    const st = ref(null);
    const busy = ref(null);
    const style = ref("button");
    const pop = ref(0);
    async function load(pickStyle) {
      try {
        st.value = await api.get("/api/quickstart");
        if (pickStyle === true) { const it = item.value; style.value = it.file && !it.button ? "file" : "button"; }
      } catch {}
    }
    const item = computed(() => st.value?.items?.find(i => i.id === props.s?.id) || {});
    // live: the desktop button's own menu (or deleting the shortcut file) changes things outside the app's screens
    const refresh = () => load(false);
    let off = null;
    onMounted(() => {
      load(true);
      off = on("quickstart", d => { st.value = d; });
      window.addEventListener("focus", refresh);
    });
    onBeforeUnmount(() => { if (off) off(); window.removeEventListener("focus", refresh); });
    watch(() => props.s?.id, () => load(true));

    const isPhone = !!PHONE;
    const canPin = !!PHONE?.canPin;
    const statusLine = computed(() => {
      const s = props.s;
      if (s.status === "running") return s.players.length ? `Online · ${s.players.length} player${s.players.length === 1 ? "" : "s"}` : "Online · waiting for players";
      return { starting: "Starting...", stopping: "Stopping...", crashed: "Crashed · click to start", installing: "Installing..." }[s.status] || "Click to start";
    });
    const shortName = computed(() => (props.s.name || "").length > 12 ? props.s.name.slice(0, 11) + "…" : props.s.name);
    const tile = computed(() => `linear-gradient(180deg, ${mix(props.s.color, "#ffffff", 0.18)}, ${mix(props.s.color, "#000000", 0.5)})`);

    async function setButton(on, onTop) {
      busy.value = "button";
      try {
        st.value = await api.post(`/api/servers/${props.s.id}/desktop-button`, { on, onTop: onTop ?? item.value.onTop ?? false });
        if (on && onTop === undefined) { sound.levelup(); confetti(); toast("Button added!", `Look at your desktop: click it to start ${props.s.name}.`, "success", "rocket", 6000); }
        else sound.click();
      } catch (e) { errToast(e, "Could not add the button"); }
      finally { busy.value = null; }
    }
    async function setFile(on) {
      busy.value = "file";
      try {
        st.value = await api.post(`/api/servers/${props.s.id}/desktop-file`, { on });
        if (on) { sound.levelup(); confetti(); toast("Shortcut added!", `Double-click "Start ${props.s.name}" on your desktop.`, "success", "rocket", 6000); }
        else sound.click();
      } catch (e) { errToast(e, "Could not make the shortcut"); }
      finally { busy.value = null; }
    }
    async function setStartup(v) {
      try {
        await api.put("/api/app/settings", { startWithWindows: v });
        st.value = { ...st.value, startWithWindows: v };
        if (store.info) store.info.startWithWindows = v;
        sound.click();
      } catch (e) { errToast(e); }
    }
    async function addToPhone() {
      busy.value = "phone";
      try {
        const icon = await shortcutIcon(props.s);
        await PHONE.pinShortcut({ server: props.s.id, label: props.s.name, icon });
        sound.levelup();
        toast("Almost there!", `Tap "Add" to put ${props.s.name} on your home screen.`, "success", "phone", 6000);
      } catch (e) { errToast(e, "Could not add it"); }
      finally { busy.value = null; }
    }
    function demo(e) {
      pop.value++;
      sound.pop();
      const r = e.currentTarget.getBoundingClientRect();
      confetti(r.left + r.width / 2, r.top + r.height / 2, 18);
    }
    return { st, busy, style, item, isPhone, canPin, statusLine, shortName, tile, pop, setButton, setFile, setStartup, addToPhone, demo };
  },
  template: `
  <div class="qs" v-if="s">
    <div class="qs-hero">
      <div class="qs-hero-art"><server-icon :server="s" :size="58"></server-icon><span class="qs-zap"><ico n="zap"></ico></span></div>
      <div class="grow">
        <h3>Start {{ s.name }} with one click</h3>
        <p class="muted">Put a start button on your PC's desktop or on your phone's home screen. No need to open the app first.</p>
      </div>
    </div>

    <div class="qs-grid" :class="{ 'phone-first': isPhone }">
      <section class="card qs-card">
        <div class="card-title"><ico n="monitor"></ico><h3>On your PC's desktop</h3></div>
        <div class="seg mb12" role="radiogroup" aria-label="What to put on the desktop">
          <button role="radio" :aria-checked="style==='button'" :class="{on: style==='button'}" @click="style='button'"><ico n="gamepad"></ico> A real button</button>
          <button role="radio" :aria-checked="style==='file'" :class="{on: style==='file'}" @click="style='file'"><ico n="file"></ico> A shortcut file</button>
        </div>

        <template v-if="style==='button'">
          <div class="qs-stage desk" aria-hidden="true">
            <div class="qs-btn-wrap" :key="pop">
              <div class="qs-btn" :class="s.status" :style="{'--c': s.color || '#5ec44a'}" @click="demo" title="Try it! (this is just a preview)">
                <div class="qs-face"><server-icon :server="s" :size="50"></server-icon></div>
                <span class="qs-play" v-if="!['running','starting','stopping','installing'].includes(s.status)"><ico n="play"></ico></span>
                <span class="qs-count" v-if="s.status==='running'"><ico n="users"></ico>{{ s.players.length }}</span>
              </div>
            </div>
            <div class="qs-label" :class="s.status"><b>{{ s.name }}</b><span>{{ statusLine }}</span></div>
          </div>
          <ul class="qs-points">
            <li><ico n="play"></ico> Click it to start {{ s.name }}</li>
            <li><ico n="users"></ico> It glows green and shows how many players are on</li>
            <li><ico n="dots"></ico> Drag it anywhere, right-click it for more</li>
          </ul>
          <div class="row wrap gap8 mt12">
            <button v-if="!item.button" class="btn primary" :class="{busy: busy==='button'}" :disabled="st && !st.canButton" @click="setButton(true)"><ico n="plus"></ico> Add the button to my desktop</button>
            <template v-else>
              <span class="badge green"><ico n="check"></ico> It's on your desktop</span>
              <button class="btn sm" :class="{busy: busy==='button'}" @click="setButton(false)"><ico n="trash"></ico> Remove it</button>
            </template>
          </div>
          <label class="row mt12" v-if="item.button"><toggle :model-value="item.onTop" @change="v => setButton(true, v)"></toggle>
            <div><b>Keep it on top of other windows</b><div class="hint">When off, it stays on the desktop behind your windows.</div></div></label>
          <label class="row mt12" v-if="st"><toggle :model-value="st.startWithWindows" @change="setStartup"></toggle>
            <div><b>Start Ferrite Hosting with Windows</b><div class="hint">So the button is there every time you turn on your PC.</div></div></label>
          <div class="hint mt8" v-if="st && !st.canButton">Open Ferrite Hosting's window on the PC to add the button.</div>
        </template>

        <template v-else>
          <div class="qs-stage desk" aria-hidden="true">
            <div class="qs-file" @click="demo">
              <div class="qs-file-ico" :style="{background: tile}"><server-icon :server="s" :size="40"></server-icon><span class="qs-mini-play"><ico n="play"></ico></span><span class="qs-arrow"><ico n="external"></ico></span></div>
              <span class="qs-file-name">Start {{ s.name }}</span>
            </div>
          </div>
          <ul class="qs-points">
            <li><ico n="play"></ico> Double-click it to start {{ s.name }}</li>
            <li><ico n="home"></ico> Ferrite Hosting opens on the server's page</li>
            <li><ico n="check"></ico> Works even when the app is closed</li>
          </ul>
          <div class="row wrap gap8 mt12">
            <button v-if="!item.file" class="btn primary" :class="{busy: busy==='file'}" @click="setFile(true)"><ico n="plus"></ico> Add the shortcut to my desktop</button>
            <template v-else>
              <span class="badge green"><ico n="check"></ico> It's on your desktop</span>
              <button class="btn sm" :class="{busy: busy==='file'}" @click="setFile(false)"><ico n="trash"></ico> Remove it</button>
            </template>
          </div>
        </template>
      </section>

      <section class="card qs-card phone-card">
        <div class="card-title"><ico n="phone"></ico><h3>On your phone's home screen</h3></div>
        <div class="qs-stage phone" aria-hidden="true">
          <div class="qs-phone">
            <div class="qs-apps">
              <i></i><i></i><i></i>
              <div class="qs-app" @click="demo"><div class="qs-app-ico" :style="{background: tile}"><server-icon :server="s" :size="30"></server-icon><span class="qs-mini-play"><ico n="play"></ico></span></div><span>{{ shortName }}</span></div>
              <i></i><i></i><i></i><i></i>
            </div>
          </div>
        </div>
        <ul class="qs-points">
          <li><ico n="play"></ico> Tap it to start {{ s.name }} from anywhere</li>
          <li><ico n="check"></ico> You see when it's online, and who's playing</li>
        </ul>
        <div class="row wrap gap8 mt12" v-if="canPin">
          <button class="btn primary" :class="{busy: busy==='phone'}" @click="addToPhone"><ico n="plus"></ico> Add to my home screen</button>
        </div>
        <div class="callout mt12" v-else><ico n="phone"></ico>
          <div>On your phone, open the <b>Ferrite Hosting</b> app, go to this server's <b>Quick start</b> tab and tap <b>Add to my home screen</b>.</div></div>
      </section>
    </div>
  </div>`,
};

export function registerQuickStart(app) {
  app.component("quick-start-panel", QuickStartPanel);
  app.component("quick-launch", QuickLaunch);
}
