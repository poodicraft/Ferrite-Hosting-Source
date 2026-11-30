// Ferrite Hosting - phone remote for "Ferrite Hosting" on your PC.
// Talks to the PC through the user's own Firebase project (set up on the PC, shared by QR code).
import { initializeApp, deleteApp } from "firebase/app";
import {
  initializeAuth, indexedDBLocalPersistence, browserLocalPersistence, onAuthStateChanged, signInWithEmailAndPassword,
  createUserWithEmailAndPassword, sendPasswordResetEmail, signInWithCredential, GoogleAuthProvider, signOut, connectAuthEmulator,
} from "firebase/auth";
import { getDatabase, ref as dbRef, onValue, set, remove, connectDatabaseEmulator, onDisconnect, goOffline, goOnline } from "firebase/database";
import jsQR from "jsqr";
import BUILTIN from "../../firebase-config.json";
import { Capacitor, registerPlugin, SystemBars, SystemBarsStyle } from "@capacitor/core";
import { App as CapApp } from "@capacitor/app";

const { createApp, reactive, computed, watch, ref, onMounted, onBeforeUnmount, nextTick } = Vue;
const native = Capacitor.isNativePlatform();
const GoogleSignIn = registerPlugin("GoogleSignIn");

// ------------------------------------------------------------------ helpers
const b64 = (u8) => { let s = ""; for (const x of u8) s += String.fromCharCode(x); return btoa(s); };
const b64d = (s) => Uint8Array.from(atob(s), (c) => c.charCodeAt(0));
const rid = (n = 20) => Array.from(crypto.getRandomValues(new Uint8Array(n)), (x) => "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"[x % 62]).join("");
const LS = {
  get(k, d = null) { try { const v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch { return d; } },
  set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch {} },
  del(k) { try { localStorage.removeItem(k); } catch {} },
};
const esc = (s) => String(s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
const clean = (s) => String(s ?? "").replace(/\x1b\[[0-9;]*[A-Za-z]/g, "").replace(/§./g, "");
const list = (x) => (Array.isArray(x) ? x : Object.values(x || {})).filter(Boolean);
function ago(ms) {
  const s = Math.max(0, Math.round((Date.now() + S.offset - ms) / 1000));
  if (s < 60) return "just now";
  if (s < 3600) return Math.round(s / 60) + " min ago";
  if (s < 86400) return Math.round(s / 3600) + " h ago";
  return Math.round(s / 86400) + " days ago";
}
function uptime(iso) {
  if (!iso) return "";
  const s = Math.max(0, (Date.now() - new Date(iso).getTime()) / 1000);
  const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60);
  return h ? `${h}h ${m}m` : `${m}m`;
}
const fmtMb = (b) => (b > 1073741824 ? (b / 1073741824).toFixed(1) + " GB" : Math.round(b / 1048576) + " MB");

function decodeSetup(text) {
  const m = String(text || "").match(/MCSH1\.[A-Za-z0-9_-]+/);
  if (!m) throw new Error("That is not a setup code. On your PC open Ferrite Hosting → Phone remote.");
  let b = m[0].slice(6).replace(/-/g, "+").replace(/_/g, "/");
  while (b.length % 4) b += "=";
  const j = JSON.parse(new TextDecoder().decode(b64d(b)));
  if (!j.k || !j.d || !j.p) throw new Error("The setup code is incomplete. Scan it again.");
  return j;
}

function phoneModel() {
  const m = navigator.userAgent.match(/Android [\d.]+; ([^;)]+?)(?: Build\/[^;)]*)?[;)]/);
  const name = m && m[1] && m[1] !== "K" ? m[1].trim() : "";
  return name || "Android phone";
}

// The shared Firebase project built into the app. (A setup code with an emulator host is only for testing.)
const builtIn = BUILTIN && BUILTIN.apiKey && !/^PASTE/.test(BUILTIN.apiKey) && BUILTIN.projectId
  ? { k: BUILTIN.apiKey, a: BUILTIN.authDomain || BUILTIN.projectId + ".firebaseapp.com", d: (BUILTIN.databaseURL || `https://${BUILTIN.projectId}-default-rtdb.firebaseio.com`).replace(/\/$/, ""), p: BUILTIN.projectId, i: BUILTIN.appId, w: BUILTIN.webClientId || undefined }
  : null;
function pickConfig() { const dev = LS.get("mcsh.cfg"); return dev && dev.e ? dev : builtIn || dev; }

// ------------------------------------------------------------------ state
const S = reactive({
  screen: "boot",          // boot | setup | login | pcs | pair | servers | server | create
  cfg: pickConfig(),
  builtIn: !!builtIn,
  user: null,
  pcs: [],
  pcsLoaded: false,
  device: null,            // { id, name }
  state: null,             // live server list from the PC
  serverId: null,
  tab: "overview",
  pair: null,
  toasts: [],
  sheet: null,
  offset: 0,
  connected: true,
  now: Date.now(),
  busy: {},
  icons: {},
  heads: {},
  scanning: false,
});
setInterval(() => (S.now = Date.now()), 10000);

let phoneId = LS.get("mcsh.phoneId");
if (!phoneId) { phoneId = "ph" + rid(14); LS.set("mcsh.phoneId", phoneId); }

function toast(title, text = "", kind = "info", ms = 3500) {
  const t = { id: Math.random(), title, text, kind };
  S.toasts.push(t);
  setTimeout(() => { const i = S.toasts.indexOf(t); if (i >= 0) S.toasts.splice(i, 1); }, ms);
}
const errToast = (e, title = "Something went wrong") => toast(title, e?.message || String(e), "error", 6000);

function authMessage(e) {
  const c = e?.code || "";
  if (/invalid-credential|wrong-password|user-not-found|invalid-login/.test(c)) return "Wrong email or password.";
  if (c.includes("email-already-in-use")) return "That email already has an account. Sign in instead.";
  if (c.includes("weak-password")) return "The password must be at least 6 characters.";
  if (c.includes("invalid-email")) return "That email address is not valid.";
  if (c.includes("missing-password")) return "Type your password.";
  if (c.includes("network-request-failed")) return "No internet connection.";
  if (c.includes("too-many-requests")) return "Too many tries. Wait a few minutes and try again.";
  if (c.includes("operation-not-allowed")) return "This sign-in method is turned off in your Firebase project.";
  if (c.includes("configuration-not-found")) return "Authentication is not set up in your Firebase project yet.";
  if (c.includes("api-key")) return "The setup code looks wrong. Scan it again from your PC.";
  return e?.message || String(e);
}
const dbMessage = (e) => (/permission/i.test(e?.message || e?.code || "") ? "Firebase blocked access. Check the database rules (Phone remote page on your PC, step 4)." : e?.message || String(e));

// ------------------------------------------------------------------ firebase
let fbApp = null, auth = null, db = null, authUnsub = null;

async function startFirebase(cfg) {
  if (fbApp) { try { authUnsub?.(); await deleteApp(fbApp); } catch {} fbApp = null; }
  fbApp = initializeApp({ apiKey: cfg.k, authDomain: cfg.a, databaseURL: cfg.d, projectId: cfg.p, appId: cfg.i }, "mcsh-" + cfg.p);
  auth = initializeAuth(fbApp, { persistence: [indexedDBLocalPersistence, browserLocalPersistence] });
  db = getDatabase(fbApp, cfg.d);
  if (cfg.e) {
    connectAuthEmulator(auth, `http://${cfg.e}:9099`, { disableWarnings: true });
    connectDatabaseEmulator(db, cfg.e, 9000);
  }
  onValue(dbRef(db, ".info/serverTimeOffset"), (s) => (S.offset = s.val() || 0));
  onValue(dbRef(db, ".info/connected"), (s) => (S.connected = !!s.val()));
  await new Promise((resolve) => {
    let first = true;
    authUnsub = onAuthStateChanged(auth, (u) => {
      S.user = u ? { uid: u.uid, email: u.email, name: u.displayName } : null;
      if (first) { first = false; resolve(); return; }
      if (!u) { S.screen = "login"; S.device = null; }
      else if (S.screen === "login") {
        S.screen = "pcs";
        const waiting = LS.get(QS_KEY);
        if (waiting && Date.now() - waiting.at < 600000) setTimeout(() => runQuick(waiting), 0);
      }
    });
  });
}

const keyName = (pcId) => `mcsh.key.${S.user?.uid}.${pcId}`;
const secretFor = (pcId) => LS.get(keyName(pcId));

let pcsUnsub = null;
watch(() => S.user?.uid, (uid) => {
  pcsUnsub?.(); pcsUnsub = null;
  S.pcs = []; S.pcsLoaded = false;
  if (!uid) return;
  pcsUnsub = onValue(dbRef(db, `users/${uid}/pcs`), (snap) => {
    const v = snap.val() || {};
    S.pcs = Object.entries(v).map(([id, x]) => ({ id, ...x })).sort((a, b) => (b.lastSeen || 0) - (a.lastSeen || 0));
    S.pcsLoaded = true;
  }, (e) => { S.pcsLoaded = true; toast("Can't load your PCs", dbMessage(e), "error", 8000); });
});

const pcOnline = (pc) => !!pc && pc.online !== false && S.now + S.offset - (pc.lastSeen || 0) < 150000;
const currentPc = computed(() => S.pcs.find((p) => p.id === S.device?.id));

// ------------------------------------------------------------------ talking to the PC
/** Sends a signed API call to the PC and waits for its answer. */
async function call(method, path, body, opts = {}) {
  const pcId = S.device?.id;
  const secret = pcId && secretFor(pcId);
  if (!secret) throw Object.assign(new Error("This phone is not connected to that PC."), { unpaired: true });
  const id = rid(20);
  const ts = Date.now() + Math.round(S.offset);
  const b = body === undefined ? null : JSON.stringify(body);
  const key = await crypto.subtle.importKey("raw", b64d(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const sig = b64(new Uint8Array(await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(`${id}\n${ts}\n${method}\n${path}\n${b ?? ""}`))));
  const base = `users/${S.user.uid}/devices/${pcId}`;
  const cmd = { p: phoneId, m: method, u: path, ts, sig };
  if (b !== null) cmd.b = b;
  await set(dbRef(db, `${base}/in/cmd/${id}`), cmd);
  return new Promise((resolve, reject) => {
    let unsub = () => {};
    const timer = setTimeout(() => {
      unsub();
      remove(dbRef(db, `${base}/in/cmd/${id}`)).catch(() => {});
      reject(new Error(pcOnline(currentPc.value) ? "Your PC did not answer in time. Try again." : "Your PC is offline. Open Ferrite Hosting on it."));
    }, opts.timeout || 25000);
    unsub = onValue(dbRef(db, `${base}/res/${id}`), (snap) => {
      const v = snap.val();
      if (!v) return;
      clearTimeout(timer);
      unsub();
      remove(dbRef(db, `${base}/res/${id}`)).catch(() => {});
      let data = v.b64 !== undefined ? v.b64 : v.b;
      if (v.b !== undefined && String(v.ct || "").includes("json")) { try { data = JSON.parse(v.b || "null"); } catch {} }
      if (v.s >= 400) {
        const err = new Error((data && data.error) || `The PC answered with error ${v.s}.`);
        err.status = v.s;
        if (data && data.unpaired) { err.unpaired = true; LS.del(keyName(pcId)); }
        reject(err);
      } else resolve(data);
    }, (e) => { clearTimeout(timer); reject(new Error(dbMessage(e))); });
  });
}

async function guard(fn, title) {
  try { return await fn(); }
  catch (e) {
    if (e.unpaired) { toast("Connect again", "This phone was removed from the PC. Ask to connect again.", "error", 6000); S.screen = "pcs"; S.device = null; return; }
    errToast(e, title);
  }
}

// live state + heartbeat while a PC is open
// ------------------------------------------------------------------ pairing
async function pairCode(a, b) {
  const h = new Uint8Array(await crypto.subtle.digest("SHA-256", new Uint8Array([...a, ...b])));
  const n = ((h[0] << 16) | (h[1] << 8) | h[2]) % 1000000;
  const s = String(n).padStart(6, "0");
  return s.slice(0, 3) + " " + s.slice(3);
}

let pairUnsub = null;
async function sendPairRequest() {
  const p = S.pair;
  const name = (p.phoneName || "").trim() || phoneModel();
  LS.set("mcsh.phoneName", name);
  p.status = "sending"; p.code = null; p.error = null;
  try {
    const keys = await crypto.subtle.generateKey({ name: "ECDH", namedCurve: "P-256" }, false, ["deriveBits"]);
    const pub = new Uint8Array(await crypto.subtle.exportKey("raw", keys.publicKey));
    const reqId = rid(16);
    const path = `users/${S.user.uid}/devices/${p.pc.id}/in/pair/${reqId}`;
    await set(dbRef(db, path), { phoneId, phoneName: name, model: phoneModel(), phoneKey: b64(pub), at: Date.now() + Math.round(S.offset), status: "pending" });
    p.status = "waiting";
    p.reqId = reqId;
    pairUnsub?.();
    pairUnsub = onValue(dbRef(db, path), async (snap) => {
      const v = snap.val();
      if (!v || S.pair !== p) return;
      if (v.pcKey && !p.code) p.code = await pairCode(pub, b64d(v.pcKey));
      if (v.status === "approved" && v.pcKey) {
        pairUnsub?.(); pairUnsub = null;
        const pcPub = await crypto.subtle.importKey("raw", b64d(v.pcKey), { name: "ECDH", namedCurve: "P-256" }, false, []);
        const bits = await crypto.subtle.deriveBits({ name: "ECDH", public: pcPub }, keys.privateKey, 256);
        const secret = new Uint8Array(await crypto.subtle.digest("SHA-256", bits));
        LS.set(keyName(p.pc.id), b64(secret));
        remove(dbRef(db, path)).catch(() => {});
        p.status = "approved";
        setTimeout(() => { if (S.pair === p) goPc(p.pc); }, 1400);
      } else if (v.status === "denied" || v.status === "expired") {
        pairUnsub?.(); pairUnsub = null;
        remove(dbRef(db, path)).catch(() => {});
        p.status = v.status;
      }
    }, (e) => { p.status = "error"; p.error = dbMessage(e); });
  } catch (e) { p.status = "error"; p.error = dbMessage(e); }
}

// ------------------------------------------------------------------ home-screen shortcuts (ferritehosting://start?pc=..&server=..)
const QS_KEY = "mcsh.quickstart";
function parseQuick(url) {
  try {
    const u = new URL(url);
    if (u.protocol !== "ferritehosting:") return null;
    const pc = u.searchParams.get("pc"), server = u.searchParams.get("server");
    return pc && server ? { pc, server, name: u.searchParams.get("n") || "" } : null;
  } catch { return null; }
}
/** Opens the shortcut's PC (the PC's screens then start the server and show the launch screen). */
function runQuick(q) {
  if (!q) return false;
  if (!S.user) { LS.set(QS_KEY, { ...q, at: Date.now() }); return false; }   // after signing in
  if (!secretFor(q.pc)) {
    LS.del(QS_KEY);
    toast("Not connected to that PC", "Connect this phone to it first, then tap the shortcut again.", "error", 7000);
    return false;
  }
  LS.set(QS_KEY, { ...q, at: Date.now() });
  const pc = S.pcs.find((p) => p.id === q.pc);
  LS.set("mcsh.current", { id: q.pc, name: (pc && pc.name) || q.name || "" });
  location.replace("pc/index.html");
  return true;
}

// The PC's own screens (bundled in www/pc) do everything the PC app can, through bridge.js.
function goPc(pc) { LS.set("mcsh.current", { id: pc.id, name: pc.name }); location.href = "pc/index.html"; }

function openPc(pc) {
  if (secretFor(pc.id)) { goPc(pc); return; }
  S.pair = { pc, status: "ready", phoneName: LS.get("mcsh.phoneName") || phoneModel(), code: null };
  S.screen = "pair";
}
function cancelPair() {
  pairUnsub?.(); pairUnsub = null;
  const p = S.pair;
  if (p?.reqId && p.status === "waiting") remove(dbRef(db, `users/${S.user.uid}/devices/${p.pc.id}/in/pair/${p.reqId}`)).catch(() => {});
  S.pair = null;
  S.screen = "pcs";
}

// ------------------------------------------------------------------ navigation
function back() {
  if (S.sheet) { S.sheet = null; return true; }
  if (S.scanning) { S.scanning = false; return true; }
  if (S.screen === "server" || S.screen === "create") { S.screen = "servers"; return true; }
  if (S.screen === "servers") { S.device = null; S.screen = "pcs"; return true; }
  if (S.screen === "pair") { cancelPair(); return true; }
  return false;
}

// ------------------------------------------------------------------ components
const Icon = {
  props: { n: String, s: { type: Number, default: 22 } },
  computed: {
    d() {
      return {
        back: '<path d="M15 18l-6-6 6-6"/>', play: '<path d="M7 4.5v15l13-7.5z" fill="currentColor" stroke="none"/>', stop: '<rect x="6" y="6" width="12" height="12" rx="2" fill="currentColor" stroke="none"/>',
        restart: '<path d="M20 11a8 8 0 1 0-2.3 5.7M20 4v7h-7"/>', power: '<path d="M12 3v9M6.3 7.3a8 8 0 1 0 11.4 0"/>', plus: '<path d="M12 5v14M5 12h14"/>',
        terminal: '<path d="M4 6l6 6-6 6M12 18h8"/>', users: '<circle cx="9" cy="8" r="4"/><path d="M2 21c0-4 3-7 7-7s7 3 7 7M17 4a4 4 0 0 1 0 8M22 21c0-3-2-5-4-6"/>',
        gear: '<circle cx="12" cy="12" r="3.2"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/>',
        home: '<path d="M3 11l9-8 9 8v9a1 1 0 0 1-1 1h-5v-6h-6v6H4a1 1 0 0 1-1-1z"/>', pc: '<rect x="2" y="4" width="20" height="13" rx="2"/><path d="M8 21h8M12 17v4"/>', phone: '<rect x="6" y="2" width="12" height="20" rx="2.5"/><path d="M11 18h2"/>',
        send: '<path d="M22 2L11 13M22 2l-7 20-4-9-9-4z"/>', copy: '<rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15V5a2 2 0 0 1 2-2h10"/>',
        qr: '<rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><path d="M14 14h3v3h-3zM20 14v.01M14 20h.01M17 17h4v4h-4"/>',
        x: '<path d="M18 6L6 18M6 6l12 12"/>', user: '<circle cx="12" cy="8" r="4"/><path d="M4 21c0-4.4 3.6-8 8-8s8 3.6 8 8"/>', logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9"/>',
        refresh: '<path d="M21 12a9 9 0 1 1-2.6-6.4M21 3v6h-6"/>', heart: '<path d="M12 21s-8-5.3-8-11a5 5 0 0 1 8-4 5 5 0 0 1 8 4c0 5.7-8 11-8 11z" fill="currentColor" stroke="none"/>',
        globe: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/>', chev: '<path d="M9 6l6 6-6 6"/>',
        check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>', link: '<path d="M10 14a5 5 0 0 0 7 0l3-3a5 5 0 0 0-7-7l-1 1M14 10a5 5 0 0 0-7 0l-3 3a5 5 0 0 0 7 7l1-1"/>',
        mail: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 7l9 6 9-6"/>', paste: '<rect x="6" y="4" width="12" height="17" rx="2"/><path d="M9 4V3h6v1M9 11h6M9 15h4"/>',
      }[this.n] || "";
    },
  },
  template: `<svg :width="s" :height="s" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" v-html="d"></svg>`,
};

// ---- QR scanner (camera)
const Scanner = {
  emits: ["code", "close"],
  setup(_, { emit }) {
    const video = ref(null);
    const err = ref("");
    let stream = null, raf = 0, last = 0;
    const canvas = document.createElement("canvas");
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    function tick(t) {
      raf = requestAnimationFrame(tick);
      const v = video.value;
      if (!v || v.readyState < 2 || t - last < 140) return;
      last = t;
      const w = 520, h = Math.round((v.videoHeight / v.videoWidth) * w) || 520;
      canvas.width = w; canvas.height = h;
      ctx.drawImage(v, 0, 0, w, h);
      const img = ctx.getImageData(0, 0, w, h);
      const code = jsQR(img.data, w, h, { inversionAttempts: "dontInvert" });
      if (code && code.data && code.data.includes("MCSH1.")) { stop(); emit("code", code.data); }
    }
    function stop() { cancelAnimationFrame(raf); stream?.getTracks().forEach((t) => t.stop()); stream = null; }
    onMounted(async () => {
      try {
        stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment", width: { ideal: 1280 } }, audio: false });
        video.value.srcObject = stream;
        await video.value.play();
        raf = requestAnimationFrame(tick);
      } catch (e) {
        err.value = /denied|NotAllowed/i.test(e.name + e.message) ? "The camera permission was denied. Allow the camera for Ferrite Hosting in your phone settings, or paste the code instead." : "Could not open the camera: " + (e.message || e.name);
      }
    });
    onBeforeUnmount(stop);
    return { video, err, close: () => { stop(); emit("close"); } };
  },
  template: `<div class="scanner">
    <video ref="video" playsinline muted></video>
    <div class="scan-frame"><i></i><i></i><i></i><i></i></div>
    <div class="scan-top"><button class="icon-btn glass" @click="close"><ico n="x"></ico></button></div>
    <div class="scan-hint">{{ err || 'Point the camera at the QR code on your PC' }}</div>
  </div>`,
};

// ---- screens
const Setup = {
  setup() {
    const code = ref("");
    const busy = ref(false);
    async function use(text) {
      busy.value = true;
      try {
        const cfg = decodeSetup(text);
        await startFirebase(cfg);
        S.cfg = cfg;
        LS.set("mcsh.cfg", cfg);
        S.scanning = false;
        S.screen = S.user ? "pcs" : "login";
        toast("Connected to your Firebase", "Now sign in with the same account as on your PC.", "success");
      } catch (e) { errToast(e, "That code did not work"); }
      finally { busy.value = false; }
    }
    return { S, code, busy, use };
  },
  template: `<div class="screen center-screen">
    <div class="hero">
      <img src="logo.png" class="hero-logo">
      <h1 class="pixel">Ferrite Hosting</h1>
      <p class="muted">Control the Minecraft servers on your PC, from anywhere.</p>
    </div>
    <div class="card">
      <div class="steps">
        <div><b>1</b><span>On your PC, open <b>Ferrite Hosting</b> and go to <b>Phone remote</b>.</span></div>
        <div><b>2</b><span>Scan the QR code it shows (or copy its setup code).</span></div>
      </div>
      <button class="btn primary xl mt16 full" @click="S.scanning = true"><ico n="qr"></ico> Scan the QR code</button>
      <details class="mt12">
        <summary class="muted">Paste the setup code instead</summary>
        <textarea v-model="code" class="input mt8" rows="3" placeholder="MCSH1...."></textarea>
        <button class="btn mt8 full" :disabled="!code.trim() || busy" @click="use(code)"><ico n="check"></ico> Use this code</button>
      </details>
    </div>
    <scanner v-if="S.scanning" @code="use" @close="S.scanning = false"></scanner>
  </div>`,
};

const Login = {
  setup() {
    const mode = ref("signin");
    const email = ref(LS.get("mcsh.email") || "");
    const pass = ref("");
    const busy = ref("");
    const err = ref("");
    const canGoogle = computed(() => !!S.cfg?.w);
    async function submit() {
      err.value = ""; busy.value = "email";
      try {
        LS.set("mcsh.email", email.value.trim());
        if (mode.value === "signup") await createUserWithEmailAndPassword(auth, email.value.trim(), pass.value);
        else await signInWithEmailAndPassword(auth, email.value.trim(), pass.value);
        S.screen = "pcs";
      } catch (e) { err.value = authMessage(e); }
      finally { busy.value = ""; }
    }
    async function google() {
      err.value = "";
      if (!native) { err.value = "Google sign-in works in the installed phone app."; return; }
      if (!S.cfg?.w) { err.value = "Google sign-in is not set up in this version of the app. Use email for now."; return; }
      busy.value = "google";
      try {
        const r = await GoogleSignIn.signIn({ webClientId: S.cfg.w });
        await signInWithCredential(auth, GoogleAuthProvider.credential(r.idToken));
        S.screen = "pcs";
      } catch (e) {
        const m = e?.message || "";
        if (/cancel/i.test(m)) err.value = "";
        else if (/developer console|28444|\[10\]|not set up/i.test(m)) err.value = "Google sign-in is not fully set up: in Firebase, add the Android app com.ferrite.hosting with the SHA-1 from README.txt.";
        else if (/no credential|no account/i.test(m)) err.value = "No Google account was found on this phone. Add one in Android settings, or use email.";
        else err.value = authMessage(e);
      } finally { busy.value = ""; }
    }
    async function forgot() {
      if (!email.value.trim()) { err.value = "Type your email first."; return; }
      try { await sendPasswordResetEmail(auth, email.value.trim()); toast("Email sent", "Check your inbox to reset the password.", "success", 5000); }
      catch (e) { err.value = authMessage(e); }
    }
    function resetSetup() { if (confirm("Scan a new setup code?")) { LS.del("mcsh.cfg"); S.cfg = null; S.screen = "setup"; } }
    return { S, mode, email, pass, busy, err, canGoogle, submit, google, forgot, resetSetup };
  },
  template: `<div class="screen center-screen">
    <div class="hero small">
      <img src="logo.png" class="hero-logo">
      <h1 class="pixel">Sign in</h1>
      <p class="muted">Use the same account you use in the PC app.</p>
    </div>
    <div class="card">
      <button class="btn google xl" :disabled="!!busy" @click="google">
        <span v-if="busy==='google'" class="spin"></span>
        <svg v-else width="22" height="22" viewBox="0 0 48 48"><path fill="#FFC107" d="M43.6 20.5H42V20H24v8h11.3C33.7 32.7 29.2 36 24 36c-6.6 0-12-5.4-12-12s5.4-12 12-12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 12.9 4 4 12.9 4 24s8.9 20 20 20 20-8.9 20-20c0-1.3-.1-2.4-.4-3.5z"/><path fill="#FF3D00" d="M6.3 14.7l6.6 4.8C14.7 15.1 19 12 24 12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 16.3 4 9.7 8.3 6.3 14.7z"/><path fill="#4CAF50" d="M24 44c5.2 0 9.9-2 13.4-5.2l-6.2-5.2C29.2 35.1 26.7 36 24 36c-5.2 0-9.6-3.3-11.3-8l-6.5 5C9.5 39.6 16.2 44 24 44z"/><path fill="#1976D2" d="M43.6 20.5H42V20H24v8h11.3c-.8 2.2-2.2 4.2-4.1 5.6l6.2 5.2C37 39.2 44 34 44 24c0-1.3-.1-2.4-.4-3.5z"/></svg>
        Continue with Google
      </button>
      <div class="or"><span>or with email</span></div>
      <div class="seg mb12"><button :class="{on: mode==='signin'}" @click="mode='signin'">Sign in</button><button :class="{on: mode==='signup'}" @click="mode='signup'">Create account</button></div>
      <form @submit.prevent="submit" class="col gap10">
        <input class="input" type="email" v-model="email" placeholder="Email" autocomplete="email" inputmode="email">
        <input class="input" type="password" v-model="pass" placeholder="Password" :autocomplete="mode==='signup' ? 'new-password' : 'current-password'">
        <button class="btn primary xl" :disabled="!!busy || !email || !pass"><span v-if="busy==='email'" class="spin"></span><ico v-else n="mail"></ico> {{ mode==='signup' ? 'Create account' : 'Sign in' }}</button>
      </form>
      <div class="err mt12" v-if="err">{{ err }}</div>
      <div class="row between mt16 small">
        <a @click="forgot" v-if="mode==='signin'">Forgot password?</a><span v-else></span>
        <a @click="resetSetup" class="muted" v-if="!S.builtIn">Scan a new code</a>
      </div>
      <p class="hint mt12" v-if="!canGoogle && !S.builtIn">To use Google here, add the Web client ID on your PC (Phone remote → Firebase setup → step 5), then scan the new code.</p>
    </div>
  </div>`,
};

const Pcs = {
  setup() {
    const menu = ref(false);
    async function logout() { menu.value = false; if (!confirm("Sign out?")) return; await signOut(auth); }
    function rescan() { menu.value = false; if (confirm("Scan a new setup code?")) { signOut(auth).catch(() => {}); LS.del("mcsh.cfg"); S.cfg = null; S.screen = "setup"; } }
    return { S, menu, logout, rescan, pcOnline, ago, secretFor };
  },
  template: `<div class="screen">
    <header class="top">
      <img src="logo.png" class="top-logo">
      <div class="grow"><div class="t1 pixel">My PCs</div><div class="t2">{{ S.user?.email || S.user?.name }}</div></div>
      <button class="icon-btn" @click="menu = !menu"><ico n="user"></ico></button>
    </header>
    <div class="menu" v-if="menu" @click.self="menu=false">
      <div class="menu-box">
        <div class="menu-head"><ico n="user"></ico><div><b>{{ S.user?.name || 'Signed in' }}</b><div class="small muted">{{ S.user?.email }}</div></div></div>
        <button @click="rescan" v-if="!S.builtIn"><ico n="qr"></ico> Scan a new setup code</button>
        <button @click="logout" class="danger"><ico n="logout"></ico> Sign out</button>
      </div>
    </div>
    <div class="content">
      <div v-if="!S.pcsLoaded" class="loading"><span class="spin big"></span></div>
      <div v-else-if="!S.pcs.length" class="empty">
        <img class="empty-img" src="pc/img/mc/command_block.png" alt="">
        <h3>No PCs yet</h3>
        <p class="muted">On your PC, open <b>Ferrite Hosting → Phone remote</b> and sign in with <b>{{ S.user?.email || 'this account' }}</b>. It will show up here.</p>
      </div>
      <div class="col gap12" v-else>
        <div class="pc-card" v-for="pc in S.pcs" :key="pc.id" @click="$root.openPc(pc)">
          <div class="pc-ico" :class="{on: pcOnline(pc)}"><ico n="pc" :s="28"></ico></div>
          <div class="grow">
            <div class="name">{{ pc.name || 'PC' }}</div>
            <div class="small muted"><span class="dot" :class="pcOnline(pc) ? 'g' : 'r'"></span>{{ pcOnline(pc) ? 'Online' : 'Offline · seen ' + ago(pc.lastSeen) }}<template v-if="pc.servers !== undefined"> · {{ pc.running || 0 }}/{{ pc.servers }} running</template></div>
          </div>
          <span class="badge" :class="secretFor(pc.id) ? 'ok' : 'warn'">{{ secretFor(pc.id) ? 'Connected' : 'Connect' }}</span>
        </div>
        <p class="hint center mt8">Tap a PC to control its servers. A new phone has to be allowed on the PC once.</p>
      </div>
    </div>
  </div>`,
};

const Pair = {
  setup() { return { S, send: sendPairRequest, cancel: cancelPair }; },
  template: `<div class="screen">
    <header class="top"><button class="icon-btn" @click="cancel"><ico n="back"></ico></button><div class="grow"><div class="t1">Connect this phone</div><div class="t2">{{ S.pair.pc.name }}</div></div></header>
    <div class="content center-col">
      <template v-if="S.pair.status==='ready' || S.pair.status==='sending'">
        <div class="pair-art"><ico n="phone" :s="52"></ico><i></i><ico n="pc" :s="52"></ico></div>
        <h2 class="center">Ask {{ S.pair.pc.name }} for access</h2>
        <p class="muted center">Your PC will show a request. Allow it there, once.</p>
        <label class="label mt16">Name of this phone</label>
        <input class="input" v-model="S.pair.phoneName" maxlength="40">
        <button class="btn primary xl mt16 full" :disabled="S.pair.status==='sending'" @click="send"><span v-if="S.pair.status==='sending'" class="spin"></span><ico v-else n="send"></ico> Send request</button>
      </template>
      <template v-else-if="S.pair.status==='waiting'">
        <div class="pair-art pulse"><ico n="phone" :s="52"></ico><i></i><ico n="pc" :s="52"></ico></div>
        <h2 class="center">Check your PC</h2>
        <p class="muted center">On <b>{{ S.pair.pc.name }}</b>, a window asks to allow this phone. Make sure it shows the same code, then press <b>Allow</b>.</p>
        <div class="code" v-if="S.pair.code">{{ S.pair.code }}</div>
        <div class="code wait" v-else><span class="spin"></span> waiting for the PC...</div>
        <p class="hint center">The PC must be on with Ferrite Hosting open (or in the tray).</p>
        <button class="btn ghost mt16" @click="cancel">Cancel</button>
      </template>
      <template v-else-if="S.pair.status==='approved'">
        <div class="big-check"><ico n="check" :s="64"></ico></div>
        <h2 class="center">Connected!</h2>
        <p class="muted center">This phone can now control {{ S.pair.pc.name }}.</p>
      </template>
      <template v-else>
        <img class="empty-img" :src="S.pair.status==='denied' ? 'pc/img/mc/barrier.png' : 'pc/img/mc/redstone_torch_off.png'" alt="">
        <h2 class="center">{{ S.pair.status==='denied' ? 'The PC said no' : S.pair.status==='expired' ? 'The request expired' : 'Could not send the request' }}</h2>
        <p class="muted center">{{ S.pair.error || 'You can try again.' }}</p>
        <button class="btn primary xl mt16 full" @click="send"><ico n="refresh"></ico> Try again</button>
      </template>
    </div>
  </div>`,
};

// ------------------------------------------------------------------ root
const Root = {
  components: { Setup, Login, Pcs, Pair },
  setup() {
    onMounted(async () => {
      try { if (native) await SystemBars.setStyle({ style: SystemBarsStyle.Dark }); } catch {}
      if (native) {
        CapApp.addListener("backButton", () => { if (!back()) CapApp.exitApp(); });
        CapApp.addListener("appUrlOpen", ({ url }) => { const q = parseQuick(url); if (q) runQuick(q); });
        CapApp.addListener("appStateChange", ({ isActive }) => {
          if (!db) return;
          if (isActive) goOnline(db); else goOffline(db);
        });
      }
      if (!S.cfg) { S.screen = "setup"; return; }
      try {
        await startFirebase(S.cfg);
        const flash = LS.get("mcsh.flash");
        if (flash) { LS.del("mcsh.flash"); toast(flash, "", "error", 6000); }
        // opened from a home-screen shortcut (or one is waiting for the sign-in)
        let launch = null;
        if (native) {
          try {
            const url = (await CapApp.getLaunchUrl())?.url;
            if (url && sessionStorage.getItem("mcsh.launch") !== url) { sessionStorage.setItem("mcsh.launch", url); launch = parseQuick(url); }
          } catch {}
        }
        const waiting = LS.get(QS_KEY);
        const quick = launch || (waiting && Date.now() - waiting.at < 600000 ? waiting : null);
        if (quick && S.user && runQuick(quick)) return;
        if (launch && !S.user) runQuick(launch);
        const last = LS.get("mcsh.current");
        if (S.user && location.hash !== "#pcs" && last && secretFor(last.id)) { location.replace("pc/index.html"); return; }
        S.screen = S.user ? "pcs" : "login";
      }
      catch (e) { errToast(e, "Setup problem"); S.screen = "setup"; }
    });
    return { S, back, openPc };
  },
  template: `
    <div v-if="S.screen==='boot'" class="screen center-screen"><img src="logo.png" class="hero-logo bob"></div>
    <setup v-else-if="S.screen==='setup'"></setup>
    <login v-else-if="S.screen==='login'"></login>
    <pcs v-else-if="S.screen==='pcs'"></pcs>
    <pair v-else-if="S.screen==='pair' && S.pair"></pair>
    <pcs v-else></pcs>
    <div class="offline-bar" v-if="S.user && !S.connected && S.screen!=='boot'">No connection to the internet</div>
    <div class="toasts"><div v-for="t in S.toasts" :key="t.id" class="toast" :class="t.kind"><b>{{ t.title }}</b><span v-if="t.text">{{ t.text }}</span></div></div>`,
};

const app = createApp(Root);
app.component("ico", Icon);
app.component("scanner", Scanner);
app.config.errorHandler = (e) => console.error(e);
app.mount("#app");
