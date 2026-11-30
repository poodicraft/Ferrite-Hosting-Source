import { store } from "./api.js";

// ------------------------------------------------------------------ routing
export function parseHash() {
  const parts = location.hash.replace(/^#\/?/, "").split("/").filter(Boolean).map(decodeURIComponent);
  const r = { name: parts[0] || "home", id: null, tab: "overview", sub: null };
  if (r.name === "server") { r.id = parts[1] || null; r.tab = parts[2] || "overview"; r.sub = parts[3] || null; }
  else if (r.name === "create") { r.sub = parts[1] || null; }
  return r;
}
export function go(name, id, tab, sub) {
  let h = "#/" + name;
  if (id) h += "/" + encodeURIComponent(id);
  if (tab) h += "/" + encodeURIComponent(tab);
  if (sub) h += "/" + encodeURIComponent(sub);
  if (location.hash !== h) location.hash = h;
}
export function syncRoute() { Object.assign(store.route, parseHash()); }

// ------------------------------------------------------------------ formatting
export function fmtBytes(b) {
  if (b == null) return "-";
  const u = ["B", "KB", "MB", "GB", "TB"]; let i = 0; let v = b;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return (v >= 100 || i === 0 ? Math.round(v) : v.toFixed(1)) + " " + u[i];
}
export function fmtNum(n) { return n == null ? "-" : Math.round(n).toLocaleString("en-US"); }
export function fmtDuration(sec) {
  if (sec == null || sec < 0) return "-";
  sec = Math.floor(sec);
  const d = Math.floor(sec / 86400), h = Math.floor(sec % 86400 / 3600), m = Math.floor(sec % 3600 / 60), s = sec % 60;
  if (d) return `${d}d ${h}h`;
  if (h) return `${h}h ${m}m`;
  if (m) return `${m}m ${s}s`;
  return `${s}s`;
}
export function fmtTicks(t) { return fmtDuration((t || 0) / 20); }
export function fmtDistance(cm) {
  const m = (cm || 0) / 100;
  return m >= 1000 ? (m / 1000).toFixed(m >= 100000 ? 0 : 1) + " km" : Math.round(m) + " m";
}
export function ago(date) {
  if (!date) return "never";
  const t = typeof date === "number" ? date : Date.parse(date);
  const s = (Date.now() - t) / 1000;
  if (s < 45) return "just now";
  if (s < 3600) return Math.round(s / 60) + " min ago";
  if (s < 86400) return Math.round(s / 3600) + " h ago";
  if (s < 86400 * 30) return Math.round(s / 86400) + " days ago";
  return new Date(t).toLocaleDateString();
}
export function uptime(startedAt) { return startedAt ? fmtDuration((Date.now() - Date.parse(startedAt)) / 1000) : "-"; }
export function titleCase(s) { return (s || "").replace(/[_\-]+/g, " ").replace(/\b\w/g, c => c.toUpperCase()); }
export function stripNs(id) { return (id || "").replace(/^minecraft:/, ""); }
export function esc(s) {
  return String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}

// ------------------------------------------------------------------ colors (ANSI + Minecraft § codes)
const MC = { 0: "#000000", 1: "#0000AA", 2: "#00AA00", 3: "#00AAAA", 4: "#AA0000", 5: "#AA00AA", 6: "#FFAA00", 7: "#AAAAAA",
  8: "#555555", 9: "#5555FF", a: "#55FF55", b: "#55FFFF", c: "#FF5555", d: "#FF55FF", e: "#FFFF55", f: "#FFFFFF" };
const ANSI = ["#000000", "#ff5f5f", "#5fd75f", "#ffd75f", "#5f87ff", "#d75fd7", "#5fd7d7", "#d0d0d0"];
const ANSI_BRIGHT = ["#808080", "#ff8787", "#87ff87", "#ffff87", "#87afff", "#ff87ff", "#87ffff", "#ffffff"];

/** Turns console text with ANSI escapes and § codes into safe HTML. */
export function colorize(text, dark = true) {
  let out = "", color = null, bold = false, italic = false, under = false, strike = false, open = false;
  const flush = () => { if (open) { out += "</span>"; open = false; } };
  const start = () => {
    flush();
    if (color || bold || italic || under || strike) {
      let st = "";
      if (color) st += `color:${color};`;
      if (bold) st += "font-weight:800;";
      if (italic) st += "font-style:italic;";
      if (under || strike) st += `text-decoration:${under ? "underline " : ""}${strike ? "line-through" : ""};`;
      out += `<span style="${st}">`; open = true;
    }
  };
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === "\x1b" && text[i + 1] === "[") {
      let j = i + 2; while (j < text.length && !/[A-Za-z]/.test(text[j])) j++;
      if (text[j] === "m") {
        const codes = text.slice(i + 2, j).split(";").map(x => parseInt(x || "0", 10));
        for (let k = 0; k < codes.length; k++) {
          const n = codes[k];
          if (n === 0) { color = null; bold = italic = under = strike = false; }
          else if (n === 1) bold = true; else if (n === 3) italic = true; else if (n === 4) under = true; else if (n === 9) strike = true;
          else if (n === 22) bold = false; else if (n === 23) italic = false; else if (n === 24) under = false;
          else if (n >= 30 && n <= 37) color = ANSI[n - 30];
          else if (n >= 90 && n <= 97) color = ANSI_BRIGHT[n - 90];
          else if (n === 39) color = null;
          else if (n === 38 && codes[k + 1] === 2) { color = `rgb(${codes[k + 2]},${codes[k + 3]},${codes[k + 4]})`; k += 4; }
          else if (n === 38 && codes[k + 1] === 5) { const v = codes[k + 2]; color = v < 8 ? ANSI[v] : v < 16 ? ANSI_BRIGHT[v - 8] : null; k += 2; }
        }
        start();
      }
      i = j; continue;
    }
    if (c === "§" && i + 1 < text.length) {
      const k = text[i + 1].toLowerCase();
      if (k === "x" && /^(§[0-9a-f]){6}$/i.test(text.slice(i + 2, i + 14))) { color = "#" + text.slice(i + 2, i + 14).replace(/§/g, ""); i += 13; start(); continue; }
      if (MC[k]) { color = MC[k]; bold = italic = under = strike = false; }
      else if (k === "l") bold = true; else if (k === "o") italic = true; else if (k === "n") under = true; else if (k === "m") strike = true;
      else if (k === "r") { color = null; bold = italic = under = strike = false; }
      i++; start(); continue;
    }
    out += c === "<" ? "&lt;" : c === ">" ? "&gt;" : c === "&" ? "&amp;" : c;
  }
  flush();
  return out;
}

/** MOTD (with § codes and \n) to HTML for the preview. */
export function motdHtml(motd) {
  return (motd || "").split(/\\n|\n/).slice(0, 2).map(l => `<div>${colorize("§7" + l)}</div>`).join("");
}

// ------------------------------------------------------------------ sounds (synthesized, no files needed)
let actx;
function ctx() { return actx || (actx = new (window.AudioContext || window.webkitAudioContext)()); }
function tone(freq, dur, type = "square", vol = .05, when = 0, slideTo = null) {
  try {
    const a = ctx(), o = a.createOscillator(), g = a.createGain(), t = a.currentTime + when;
    o.type = type; o.frequency.setValueAtTime(freq, t);
    if (slideTo) o.frequency.exponentialRampToValueAtTime(slideTo, t + dur);
    g.gain.setValueAtTime(vol, t); g.gain.exponentialRampToValueAtTime(.0001, t + dur);
    o.connect(g); g.connect(a.destination); o.start(t); o.stop(t + dur + .02);
  } catch {}
}
export const sound = {
  click() { if (store.info?.sounds) tone(700, .05, "square", .025, 0, 1100); },
  pop() { if (store.info?.sounds) { tone(520, .07, "triangle", .06); tone(780, .09, "triangle", .05, .06); } },
  success() { if (store.info?.sounds) [523, 659, 784, 1047].forEach((f, i) => tone(f, .16, "triangle", .06, i * .08)); },
  levelup() { if (store.info?.sounds) [392, 523, 659, 784, 1047, 1319].forEach((f, i) => tone(f, .22, "square", .035, i * .07)); },
  error() { if (store.info?.sounds) { tone(200, .16, "sawtooth", .05); tone(150, .22, "sawtooth", .04, .1); } },
  leave() { if (store.info?.sounds) { tone(600, .08, "triangle", .05); tone(400, .12, "triangle", .05, .07); } },
};

// ------------------------------------------------------------------ toasts
let toastId = 0;
export function toast(title, text = "", kind = "success", icon = null, ms = 4500) {
  const t = { id: ++toastId, title, text, kind, icon };
  store.toasts.push(t);
  if (store.toasts.length > 5) store.toasts.shift();
  setTimeout(() => dismissToast(t.id), ms);
  return t;
}
export function dismissToast(id) {
  const i = store.toasts.findIndex(t => t.id === id);
  if (i >= 0) store.toasts.splice(i, 1);
}
export function errToast(e, title = "Something went wrong") {
  sound.error();
  toast(title, e?.message || String(e), "error", "warning", 7000);
}

// ------------------------------------------------------------------ confetti
const CONFETTI = ["#5ec44a", "#42e3d3", "#ffcf3a", "#ff5d5d", "#ab72ff", "#4d7dff", "#ff9c3b"];
export function confetti(x = innerWidth / 2, y = innerHeight / 3, n = 46) {
  if (store.info && store.info.animations === false) return;
  const parts = [];
  for (let i = 0; i < n; i++) {
    const el = document.createElement("div");
    el.className = "confetti";
    el.style.background = CONFETTI[i % CONFETTI.length];
    document.body.appendChild(el);
    const ang = Math.random() * Math.PI * 2, sp = 4 + Math.random() * 9;
    parts.push({ el, x, y, vx: Math.cos(ang) * sp, vy: Math.sin(ang) * sp - 6, r: Math.random() * 360, vr: (Math.random() - .5) * 20 });
  }
  const start = performance.now();
  (function frame(now) {
    const t = now - start;
    for (const p of parts) {
      p.vy += .32; p.x += p.vx; p.y += p.vy; p.r += p.vr; p.vx *= .985;
      p.el.style.transform = `translate(${p.x}px, ${p.y}px) rotate(${p.r}deg)`;
      p.el.style.opacity = Math.max(0, 1 - t / 1600);
    }
    if (t < 1600) requestAnimationFrame(frame); else parts.forEach(p => p.el.remove());
  })(start);
}

// ------------------------------------------------------------------ misc
export async function copy(text, label = "Copied!") {
  try {
    await navigator.clipboard.writeText(text);
  } catch {
    const ta = document.createElement("textarea"); ta.value = text; document.body.appendChild(ta); ta.select(); document.execCommand("copy"); ta.remove();
  }
  sound.pop();
  toast(label, text, "info", "copy", 2500);
}
export function debounce(fn, ms = 300) {
  let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); };
}
export function hashColor(s) {
  let h = 0; for (const c of s || "") h = (h * 31 + c.charCodeAt(0)) | 0;
  return `hsl(${Math.abs(h) % 360} 55% 48%)`;
}
export function sparkPath(values, w = 100, h = 30, max = null) {
  if (!values || values.length < 2) return "";
  const mx = max ?? Math.max(1, ...values);
  const step = w / (values.length - 1);
  return values.map((v, i) => `${i ? "L" : "M"}${(i * step).toFixed(1)},${(h - (v / mx) * (h - 2) - 1).toFixed(1)}`).join(" ");
}
export const DIMENSIONS = {
  "minecraft:overworld": { name: "Overworld", cls: "dim-overworld", em: "grass_block" },
  "minecraft:the_nether": { name: "Nether", cls: "dim-the_nether", em: "fire_charge" },
  "minecraft:the_end": { name: "The End", cls: "dim-the_end", em: "ender_eye" },
};
export function dimInfo(d) { return DIMENSIONS[d] || { name: titleCase(stripNs(d)), cls: "dim-overworld", em: "grass_block" }; }
export const GAMEMODES = [
  { id: 0, key: "survival", name: "Survival", em: "iron_sword" },
  { id: 1, key: "creative", name: "Creative", em: "grass_block" },
  { id: 2, key: "adventure", name: "Adventure", em: "map" },
  { id: 3, key: "spectator", name: "Spectator", em: "ender_eye" },
];
