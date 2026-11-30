// API client + live event socket + shared reactive state
const { reactive } = Vue;

// In the phone app the same screens run on the phone and reach this PC through the phone's secure relay (bridge.js).
const PHONE = window.MCSH || null;
const params = new URLSearchParams(location.search);
// set by the desktop shortcut file / button: open a server's page (qs = with the launch screen)
export const launchParams = { qs: params.get("qs"), open: params.get("open") };
let token = params.get("t") || sessionStorage.getItem("mcsh-token") || "";
if (params.get("t")) {
  sessionStorage.setItem("mcsh-token", token);
  history.replaceState(null, "", location.pathname + location.hash);
}

export const store = reactive({
  ready: false,
  phone: !!PHONE,        // running inside the phone app
  phonePc: PHONE ? PHONE.pcName : null,
  connected: false,
  info: null,            // /api/app/info
  servers: [],           // server snapshots
  types: [],
  playit: null,
  dns: null,
  network: null,
  route: { name: "home", id: null, tab: "overview", sub: null },
  toasts: [],
  modal: null,           // { kind, ... }
  closeRequest: null,
  remote: null,          // phone remote status
  pairPrompt: null,      // a phone asking to connect
  shuttingDown: false,
  stats: {},             // id -> [{t,cpu,ram,players}]
  install: {},           // id -> {step, percent}
  lang: {},              // ver -> dictionary
  icons: {},             // item pictures: {id, building, progress, failed}
  quickLaunch: null,     // {id, at, error}: the launch screen after a one-click start
});

export class ApiError extends Error {
  constructor(msg, status) { super(msg); this.status = status; }
}

async function request(method, url, body, opts = {}) {
  if (PHONE) {
    try { return await PHONE.request(method, url, body); }
    catch (e) { throw new ApiError(e.message || "Your PC did not answer.", e.status || 0); }
  }
  const headers = { "X-Token": token };
  let payload;
  if (body instanceof FormData || body instanceof Blob) payload = body;
  else if (body !== undefined) { headers["Content-Type"] = "application/json"; payload = JSON.stringify(body); }
  let res;
  try {
    res = await fetch(url, { method, headers, body: payload, signal: opts.signal });
  } catch (e) {
    if (e.name === "AbortError") throw e;
    throw new ApiError("The app's background service is not responding.", 0);
  }
  const text = await res.text();
  let data = null;
  if (text) { try { data = JSON.parse(text); } catch { data = text; } }
  if (!res.ok) throw new ApiError((data && data.error) || `Request failed (${res.status})`, res.status);
  return data;
}

export const api = {
  get: (url, opts) => request("GET", url, undefined, opts),
  post: (url, body) => request("POST", url, body ?? {}),
  put: (url, body) => request("PUT", url, body ?? {}),
  patch: (url, body) => request("PATCH", url, body ?? {}),
  del: (url) => request("DELETE", url),
  upload: (url, files) => {
    if (PHONE) return PHONE.upload(url, [...files]).catch(e => { throw new ApiError(e.message, e.status || 0); });
    const fd = new FormData();
    for (const f of files) fd.append("files", f, f.webkitRelativePath || f.name);
    return request("POST", url, fd);
  },
  token: () => token,
  // url for <img src> etc. (cookie auth also works, token keeps it robust)
  u: (path) => PHONE ? PHONE.img(path) : path + (path.includes("?") ? "&" : "?") + "t=" + encodeURIComponent(token),
};

// ------------------------------------------------------------------ events
const listeners = new Map();
export function on(type, fn) {
  if (!listeners.has(type)) listeners.set(type, new Set());
  listeners.get(type).add(fn);
  return () => listeners.get(type).delete(fn);
}
function emit(type, data) {
  (listeners.get(type) || []).forEach(fn => { try { fn(data); } catch (e) { console.error(e); } });
  (listeners.get("*") || []).forEach(fn => { try { fn(type, data); } catch (e) { console.error(e); } });
}

let ws, wsTimer;
export function connect() {
  if (PHONE) {
    PHONE.onEvent((t, d) => emit(t, d));
    PHONE.onConnection(c => { const was = store.connected; store.connected = c; if (c && !was) emit("connected"); });
    return;
  }
  clearTimeout(wsTimer);
  ws = new WebSocket(`ws://${location.host}/ws?t=${encodeURIComponent(token)}`);
  ws.onopen = () => { store.connected = true; emit("connected"); };
  ws.onclose = () => { store.connected = false; wsTimer = setTimeout(connect, 1500); };
  ws.onerror = () => { try { ws.close(); } catch {} };
  ws.onmessage = (m) => {
    let msg;
    try { msg = JSON.parse(m.data); } catch { return; }
    emit(msg.type, msg.data);
  };
}

// ------------------------------------------------------------------ store sync
export async function refreshServers() {
  store.servers = await api.get("/api/servers");
}

export function serverById(id) { return store.servers.find(s => s.id === id); }

function upsertServer(snap) {
  const i = store.servers.findIndex(s => s.id === snap.id);
  if (i >= 0) store.servers[i] = snap; else store.servers.push(snap);
}

on("server", upsertServer);
on("servers", () => refreshServers().catch(() => {}));
on("install", d => {
  store.install[d.id] = { step: d.step, percent: d.percent };
  const s = serverById(d.id);
  if (s) { s.status = "installing"; s.install = { step: d.step, percent: d.percent }; }
});
on("stats", d => {
  const s = serverById(d.id);
  if (s) { s.cpu = d.cpu; s.ram = d.ram; s.tps = d.tps; s.mspt = d.mspt; }
  const arr = store.stats[d.id] || (store.stats[d.id] = []);
  arr.push({ t: d.t, cpu: d.cpu, ram: d.ram / 1048576, players: d.players });
  if (arr.length > 180) arr.splice(0, arr.length - 180);
});
on("playit", d => { store.playit = d; });
on("dns", d => { store.dns = d; });
on("icons", d => { store.icons = d; });
on("closeRequest", d => { store.closeRequest = d; });
on("remote", d => {
  store.remote = d;
  if (store.pairPrompt && !(d.pending || []).some(p => p.id === store.pairPrompt.id)) store.pairPrompt = null;
  if (!store.pairPrompt && d.pending && d.pending.length) store.pairPrompt = d.pending[0];
});
on("remotePair", d => { store.pairPrompt = d; });
on("shutdown", d => { store.shuttingDown = d || {}; });
on("connected", () => { refreshServers().catch(() => {}); });

export async function boot() {
  const [info, servers, types] = await Promise.all([api.get("/api/app/info"), api.get("/api/servers"), api.get("/api/types")]);
  store.info = info;
  store.icons = info.icons || {};
  store.servers = servers;
  store.types = types;
  store.ready = true;
  api.get("/api/playit").then(p => store.playit = p).catch(() => {});
  api.get("/api/dns").then(d => store.dns = d).catch(() => {});
  api.get("/api/remote").then(d => { store.remote = d; if (d.pending && d.pending.length) store.pairPrompt = d.pending[0]; }).catch(() => {});
  connect();
}
