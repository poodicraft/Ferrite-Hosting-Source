// Runs the PC app's own screens (www/pc) inside the phone app.
// Every API call goes to the PC as a signed command through Firebase, and the PC's live events come back
// the same way (see RemoteService.cs). The PC screens use this through window.MCSH (ui/js/api.js).
import { initializeApp } from "firebase/app";
import { initializeAuth, indexedDBLocalPersistence, browserLocalPersistence, onAuthStateChanged, connectAuthEmulator } from "firebase/auth";
import {
  getDatabase, ref as dbRef, onValue, set, remove, connectDatabaseEmulator, onDisconnect, onChildAdded, query, orderByKey, startAt, goOffline, goOnline,
} from "firebase/database";
import { Capacitor, registerPlugin } from "@capacitor/core";
import { App as CapApp } from "@capacitor/app";
import { Browser } from "@capacitor/browser";
import { Filesystem, Directory } from "@capacitor/filesystem";
import { Share } from "@capacitor/share";
import BUILTIN from "../../firebase-config.json";

const native = Capacitor.isNativePlatform();
const LS = {
  get(k, d = null) { try { const v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch { return d; } },
  set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch {} },
  del(k) { try { localStorage.removeItem(k); } catch {} },
};
const b64 = (u8) => { let s = ""; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000)); return btoa(s); };
const b64d = (s) => Uint8Array.from(atob(s), (c) => c.charCodeAt(0));
const rid = (n = 20) => Array.from(crypto.getRandomValues(new Uint8Array(n)), (x) => "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"[x % 62]).join("");

document.documentElement.classList.add("phone");

const builtIn = BUILTIN && BUILTIN.apiKey && !/^PASTE/.test(BUILTIN.apiKey) && BUILTIN.projectId
  ? { k: BUILTIN.apiKey, a: BUILTIN.authDomain || BUILTIN.projectId + ".firebaseapp.com", d: (BUILTIN.databaseURL || `https://${BUILTIN.projectId}-default-rtdb.firebaseio.com`).replace(/\/$/, ""), p: BUILTIN.projectId, i: BUILTIN.appId }
  : null;
const devCfg = LS.get("mcsh.cfg");
const cfg = devCfg && devCfg.e ? devCfg : builtIn || devCfg;
const cur = LS.get("mcsh.current");
const phoneId = LS.get("mcsh.phoneId");

function exit(msg) { if (msg) LS.set("mcsh.flash", msg); location.replace("../index.html#pcs"); }

let db = null, offset = 0, base = null, keyName = null, connected = false;
const evHandlers = new Set(), connHandlers = new Set();
let ready;

if (!cfg || !cur || !phoneId) { ready = new Promise(() => {}); exit(); }
else {
  const app = initializeApp({ apiKey: cfg.k, authDomain: cfg.a, databaseURL: cfg.d, projectId: cfg.p, appId: cfg.i }, "mcsh-" + cfg.p);
  const auth = initializeAuth(app, { persistence: [indexedDBLocalPersistence, browserLocalPersistence] });
  db = getDatabase(app, cfg.d);
  if (cfg.e) { connectAuthEmulator(auth, `http://${cfg.e}:9099`, { disableWarnings: true }); connectDatabaseEmulator(db, cfg.e, 9000); }
  onValue(dbRef(db, ".info/serverTimeOffset"), (s) => (offset = s.val() || 0));
  onValue(dbRef(db, ".info/connected"), (s) => { connected = !!s.val(); connHandlers.forEach((f) => f(connected)); });
  ready = new Promise((resolve) => {
    const un = onAuthStateChanged(auth, (u) => {
      un();
      if (!u) { exit(); return; }
      base = `users/${u.uid}/devices/${cur.id}`;
      keyName = `mcsh.key.${u.uid}.${cur.id}`;
      if (!LS.get(keyName)) { exit("Connect this phone to the PC again."); return; }
      startLive();
      resolve(u);
    });
  });
}

// ---- live events + "a phone is watching" heartbeat
let liveTimer = null, liveRef = null, evUnsub = null;
function startLive() {
  liveRef = dbRef(db, `${base}/in/live/${phoneId}`);
  const beat = () => set(liveRef, Date.now() + Math.round(offset)).catch(() => {});
  beat();
  clearInterval(liveTimer);
  liveTimer = setInterval(beat, 20000);
  onDisconnect(liveRef).remove().catch(() => {});
  if (evUnsub) evUnsub();
  const since = String(Date.now() + Math.round(offset) - 2000).padStart(13, "0");
  evUnsub = onChildAdded(query(dbRef(db, `${base}/ev`), orderByKey(), startAt(since)), (snap) => {
    let arr;
    try { arr = JSON.parse(snap.val()); } catch { return; }
    for (const e of arr || []) evHandlers.forEach((h) => { try { h(e.type, e.data); } catch {} });
  });
}
function stopLive() {
  clearInterval(liveTimer); liveTimer = null;
  if (evUnsub) { evUnsub(); evUnsub = null; }
  if (liveRef) remove(liveRef).catch(() => {});
}
const emitToast = (title, text, kind) => evHandlers.forEach((h) => { try { h("toast", { title, text, kind }); } catch {} });

// ---- signed API calls
async function call(method, path, body, opts = {}) {
  await ready;
  const secret = LS.get(keyName);
  if (!secret) { exit("Connect this phone to the PC again."); throw Object.assign(new Error("Not connected"), { status: 403 }); }
  const id = opts.id || rid(20);
  const ts = Date.now() + Math.round(offset);
  const b = body === undefined || body === null ? null : JSON.stringify(body);
  const key = await crypto.subtle.importKey("raw", b64d(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const sig = b64(new Uint8Array(await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(`${id}\n${ts}\n${method}\n${path}\n${b ?? ""}`))));
  const cmd = { p: phoneId, m: method, u: path, ts, sig };
  if (b !== null) cmd.b = b;
  await set(dbRef(db, `${base}/in/cmd/${id}`), cmd);
  return new Promise((resolve, reject) => {
    let unsub = () => {}, timer = null;
    const fail = (msg, status = 0) => {
      unsub(); clearTimeout(timer);
      remove(dbRef(db, `${base}/in/cmd/${id}`)).catch(() => {});
      reject(Object.assign(new Error(msg), { status }));
    };
    const arm = (ms) => { clearTimeout(timer); timer = setTimeout(() => fail("Your PC did not answer. Is Ferrite Hosting running on it?"), ms); };
    arm(opts.timeout || 25000);
    unsub = onValue(dbRef(db, `${base}/res/${id}`), (snap) => {
      const v = snap.val();
      if (!v) return;
      if (v.s === undefined) { if (v.a) arm(15 * 60000); return; } // the PC got it and is still working
      clearTimeout(timer); unsub();
      remove(dbRef(db, `${base}/res/${id}`)).catch(() => {});
      let data = v.b64 !== undefined ? v.b64 : v.b;
      if (v.b !== undefined && String(v.ct || "").includes("json")) { try { data = JSON.parse(v.b || "null"); } catch {} }
      if (v.s >= 400) {
        if (data && data.unpaired) { LS.del(keyName); exit("This phone was removed from the PC. Connect again."); }
        reject(Object.assign(new Error((data && data.error) || `The PC answered with error ${v.s}.`), { status: v.s }));
      } else resolve(opts.raw ? v : data);
    }, (e) => fail(e.message));
  });
}

function openUrl(u) {
  if (!u) return;
  if (native) Browser.open({ url: u }).catch(() => window.open(u, "_blank"));
  else window.open(u, "_blank");
}

// things that open windows or pick files on the PC itself
const PC_ONLY = /^\/api\/(app\/(pick-folder|pick-file|open|popup|exit|cancel-exit|servers-folder)$|servers\/import|network\/firewall|remote(\/|$))|\/(open-folder|open-native|world\/add|backups\/reveal)$/;

async function request(method, url, body) {
  const bare = url.split("?")[0];
  if (bare === "/api/app/open-url") { openUrl(body && body.url); return { ok: true }; }
  if (bare === "/api/playit/login") { openUrl("https://playit.gg/login"); return { ok: true }; }
  if (PC_ONLY.test(bare)) throw Object.assign(new Error("That only works on the PC itself."), { status: 400 });
  if (bare === "/api/playit/claim") {
    const r = await call(method, url, { ...(body || {}), popup: false });
    if (r && r.claim && r.claim.url) openUrl(r.claim.url);
    return r;
  }
  return call(method, url, body, { timeout: method === "GET" ? 45000 : 25000 });
}

// ---- uploads: files go up in parts, their SHA-256 is part of the signed command
async function upload(url, files) {
  await ready;
  const id = rid(20), metas = [];
  for (let i = 0; i < files.length; i++) {
    const f = files[i];
    const buf = new Uint8Array(await f.arrayBuffer());
    if (buf.length > 64 * 1048576) throw Object.assign(new Error(`${f.name} is too big to send from the phone (64 MB max).`), { status: 413 });
    const h = b64(new Uint8Array(await crypto.subtle.digest("SHA-256", buf)));
    const s = b64(buf);
    const CH = 2000000, n = Math.max(1, Math.ceil(s.length / CH));
    for (let c = 0; c < n; c++) await set(dbRef(db, `${base}/blob/${id}/${i}_${c}`), s.slice(c * CH, (c + 1) * CH));
    metas.push({ n: f.webkitRelativePath || f.name, c: n, h });
  }
  return call("POST", url, { __files: metas }, { id, timeout: 60000 });
}

// ---- images: the screens get a blank placeholder; the real picture is fetched from the PC and swapped in
const PIXEL = "data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";
const imgs = new Map();
let active = 0;
const waiting = [];
const slot = () => new Promise((r) => { if (active < 6) { active++; r(); } else waiting.push(r); });
const release = () => { const n = waiting.shift(); if (n) n(); else active--; };
function loadImg(path) {
  let p = imgs.get(path);
  if (!p) {
    p = (async () => {
      const k = "mcsh.img." + path, cached = LS.get(k);
      if (cached) return cached;
      await slot();
      try {
        const b = await call("GET", path, undefined, { timeout: 30000 });
        if (typeof b !== "string" || !b) throw new Error("no image");
        const url = "data:image/png;base64," + b;
        if (url.length < 50000) LS.set(k, url);
        return url;
      } finally { release(); }
    })();
    p.catch(() => imgs.delete(path));
    imgs.set(path, p);
  }
  return p;
}
function fixImg(img) {
  const s = img.getAttribute("src") || "";
  const i = s.indexOf("#mcsh:");
  if (i < 0) return;
  loadImg(s.slice(i + 6))
    .then((u) => { if (img.getAttribute("src") === s) img.setAttribute("src", u); })
    .catch(() => { if (img.getAttribute("src") === s) img.dispatchEvent(new Event("error")); });
}
new MutationObserver((muts) => {
  for (const m of muts) {
    if (m.type === "attributes") { if (m.target.tagName === "IMG") fixImg(m.target); continue; }
    m.addedNodes.forEach((n) => {
      if (n.nodeType !== 1) return;
      if (n.tagName === "IMG") fixImg(n);
      else if (n.querySelectorAll) n.querySelectorAll("img").forEach(fixImg);
    });
  }
}).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ["src"] });

// ---- downloads: saved through Android's share sheet (Files, Drive, WhatsApp...)
async function download(path) {
  emitToast("Downloading...", "", "info");
  try {
    const v = await call("GET", path, undefined, { timeout: 120000, raw: true });
    const data = v.b64 !== undefined ? v.b64 : b64(new TextEncoder().encode(v.b || ""));
    const name = decodeURIComponent((path.match(/[?&]path=([^&]+)/) || [])[1] || "download").split(/[\\/]/).pop() || "download";
    if (!native) { const a = document.createElement("a"); a.href = "data:application/octet-stream;base64," + data; a.download = name; a.click(); return; }
    const w = await Filesystem.writeFile({ path: name, data, directory: Directory.Cache });
    await Share.share({ title: name, files: [w.uri], dialogTitle: "Save or send " + name });
  } catch (e) {
    if (!/cancel/i.test(e.message || "")) emitToast("Download failed", e.message, "error");
  }
}
const openOrig = window.open.bind(window);
window.open = (u, t, f) => {
  const s = String(u || "");
  const i = s.indexOf("#mcsh:");
  if (i >= 0) { download(s.slice(i + 6)); return null; }
  if (/^https?:/i.test(s) && native) { openUrl(s); return null; }
  return openOrig(u, t, f);
};

// ---- Android back button and app switching
if (native) {
  CapApp.addListener("backButton", () => {
    const close = document.querySelector(".modal-back .modal-head .btn");
    if (close) { close.click(); return; }
    const h = location.hash;
    if (h && h !== "#/" && h !== "#/home" && h !== "#") history.back();
    else exit();
  });
  CapApp.addListener("appStateChange", ({ isActive }) => {
    if (!db) return;
    if (isActive) { goOnline(db); if (base) startLive(); }
    else { stopLive(); goOffline(db); }
  });
}

// ---- home-screen shortcuts: one tap starts a server (Android pinned shortcuts opening ferritehosting:// links)
const QuickShortcuts = registerPlugin("QuickShortcuts");
const QS_KEY = "mcsh.quickstart";
function parseQuick(url) {
  try {
    const u = new URL(url);
    if (u.protocol !== "ferritehosting:") return null;
    const pc = u.searchParams.get("pc"), server = u.searchParams.get("server");
    return pc && server ? { pc, server, name: u.searchParams.get("n") || "" } : null;
  } catch { return null; }
}
async function pinShortcut({ server, label, icon }) {
  if (!native) throw new Error("This works in the Ferrite Hosting phone app.");
  const url = `ferritehosting://start?pc=${encodeURIComponent(cur.id)}&server=${encodeURIComponent(server)}&n=${encodeURIComponent(cur.name || "")}`;
  return QuickShortcuts.pin({ id: ("start-" + cur.id + "-" + server).slice(0, 64), url, label, longLabel: "Start " + label, icon });
}
/** The server a home-screen shortcut asked to start (once), if it's for this PC. */
function takeQuickStart() {
  const q = LS.get(QS_KEY);
  if (!q) return null;
  LS.del(QS_KEY);
  return cur && q.pc === cur.id && Date.now() - q.at < 120000 ? q.server : null;
}
if (native) CapApp.addListener("appUrlOpen", ({ url }) => {
  const q = parseQuick(url);
  if (!q) return;
  if (cur && q.pc === cur.id) window.dispatchEvent(new CustomEvent("mcsh-quickstart", { detail: q.server }));
  else { LS.set(QS_KEY, { ...q, at: Date.now() }); location.replace("../index.html"); }   // another PC: the start screen switches to it
});

window.MCSH = {
  canPin: native,
  pinShortcut,
  takeQuickStart,
  pcName: cur ? cur.name : "",
  request,
  upload,
  img: (path) => PIXEL + "#mcsh:" + path,
  onEvent: (f) => evHandlers.add(f),
  onConnection: (f) => { connHandlers.add(f); f(connected); },
  exit: () => exit(),
};
