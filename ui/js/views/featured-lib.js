// Shared pieces for the featured add-on pages: settings forms bound to the add-on's own files, server commands, helpers.
import { api, store } from "../api.js";
import { errToast, toast, sound, go } from "../util.js";

const { ref, reactive, computed, onMounted, watch } = Vue;

/** Removes color codes (§a, terminal colors) from a server's answer. */
export const clean = t => (t || "").replace(/\x1b\[[0-9;?]*[A-Za-z]/g, "").replace(/§./g, "").replace(/\r/g, "").replace(/\n{3,}/g, "\n\n").trim();

/** Runs a server command. capture = also catch what the add-on prints a moment later (LuckPerms, WorldGuard, spark...). */
export async function run(s, command, capture = false, wait = 6000) {
  const r = await api.post(`/api/servers/${s.id}/command`, { command, capture, wait, echo: false });
  return clean(r?.result);
}
/** Runs commands one after another, a little apart (some add-ons handle one command at a time). */
export async function runAll(s, commands, gap = 120) {
  let out = "";
  for (const c of commands) { out += (await run(s, c)) + "\n"; await new Promise(r => setTimeout(r, gap)); }
  return out.trim();
}
export const cfgGet = (s, path) => api.get(`/api/servers/${s.id}/addon-config?path=${encodeURIComponent(path)}`);
export const cfgDir = (s, dir, ext = "") => api.get(`/api/servers/${s.id}/addon-config?dir=${encodeURIComponent(dir)}&ext=${encodeURIComponent(ext)}`);
export const cfgSet = (s, path, edits, create = false) => api.post(`/api/servers/${s.id}/addon-config`, { path, edits, create });
export const P = k => Array.isArray(k) ? k : String(k).split(".");
export function getAt(o, path) { for (const k of P(path)) { if (o == null || typeof o !== "object") return undefined; o = o[k]; } return o; }
/** A command argument: quoted when it has spaces or quotes. */
export const q = v => { v = String(v ?? ""); return /^[^\s"']+$/.test(v) ? v : '"' + v.replace(/\\/g, "\\\\").replace(/"/g, '\\"') + '"'; };
export const isName = v => /^[A-Za-z0-9_\-]{1,40}$/.test(v || "");
export const isPlayer = v => /^[A-Za-z0-9_.]{1,20}$/.test(v || "");
export const running = s => s.status === "running";
export async function startServer(s) {
  try { await api.post(`/api/servers/${s.id}/start`); sound.click(); toast("Starting the server...", "This page works fully once it's running.", "info", "play", 3000); }
  catch (e) { errToast(e, "Couldn't start"); }
}
export function openFile(s, path) { go("server", s.id, "files", path); }

/** Player names for UUIDs, from the server's own list of players who joined. */
export async function playerNames(s) {
  const map = {};
  try {
    const r = await api.get(`/api/servers/${s.id}/files/content?path=usercache.json`);
    for (const p of JSON.parse(r.content || "[]")) if (p.uuid && p.name) { map[p.uuid] = p.name; map[p.name.toLowerCase()] = p.uuid; }
  } catch { }
  return map;
}

/** The server's world names (main world + nether + end + Multiverse worlds). */
export async function worldNames(s) {
  // mod servers name their worlds by dimension (Paper's world_nether is minecraft:the_nether there)
  if (s.addons === "mods") return ["minecraft:overworld", "minecraft:the_nether", "minecraft:the_end"];
  const names = [];
  try { const p = await api.get(`/api/servers/${s.id}/properties`); const w = p.values?.["level-name"] || "world"; names.push(w, w + "_nether", w + "_the_end"); }
  catch { names.push("world", "world_nether", "world_the_end"); }
  try {
    const r = await cfgGet(s, "plugins/Multiverse-Core/worlds.yml");
    for (const [k, w] of Object.entries(r.values || {})) names.push(w?.["read-only"]?.["legacy-world-name"] || k.replace(/^minecraft:/, ""));
  } catch { }
  return [...new Set(names)];
}

/**
 * The app's other servers whose copy of an add-on uses a port, e.g. Geyser's Bedrock port. Two servers can't use the
 * same port at the same time (the second one can even freeze), so pages warn about it.
 * files: settings file per server type/kind; read: settings -> port.
 */
export async function otherPorts(s, files, read) {
  const res = [];
  for (const o of store.servers || []) {
    const path = o.id !== s.id && (files[o.type] || files[o.addons]);
    if (!path) continue;
    try { const r = await cfgGet(o, path); if (r.exists) res.push({ id: o.id, name: o.name, port: Number(read(r.values || {})) }); } catch { }
  }
  return res;
}

// ------------------------------------------------------------------ small building blocks

/** "Start the server to ..." with a Start button. */
export const FNeedRun = {
  props: { s: Object, what: String },
  setup(props) { return { start: () => startServer(props.s) }; },
  template: `
    <div class="callout warn" v-if="s.status!=='running'"><ico n="info"></ico>
      <div class="grow">{{ s.status==='starting' ? 'The server is starting...' : 'Start the server to ' + (what || 'use this') + '.' }}</div>
      <button class="btn sm primary" v-if="s.status==='stopped' || s.status==='crashed'" @click="start"><ico n="play"></ico> Start</button>
    </div>`,
};

/** What the server answered. */
export const FOut = {
  props: { text: String, title: String },
  emits: ["close"],
  template: `<div class="fout" v-if="text"><div class="row"><b class="grow small">{{ title || 'The server says' }}</b><button class="btn ghost sm icon" @click="$emit('close')"><ico n="x"></ico></button></div><pre>{{ text }}</pre></div>`,
};

/**
 * A settings card bound to one of the add-on's files. fields: [{ h: "Heading" } | { k: "a.b", n: "Name", d: "Help",
 * t: "bool"|"num"|"text"|"select"|"list"|"color", o: [...options], def, min, max, step, u: "unit", ph }].
 * Saving changes only those values in the file (its comments stay); with reload, the add-on is told to read it again.
 */
export const FSettings = {
  props: { s: Object, file: String, fields: Array, title: String, icon: { type: String, default: "sliders" }, reload: String, note: String, open: { type: Boolean, default: true } },
  emits: ["saved", "loaded"],
  setup(props, { emit }) {
    const st = reactive({ loading: true, exists: false, error: null, values: {} });
    const draft = reactive({}), orig = reactive({});
    const saving = ref(false);
    const shown = ref(props.open);
    const keyOf = f => P(f.k).join("\u0001");
    const toForm = (f, v) => {
      if (v === undefined || v === null) v = f.def ?? (f.t === "bool" ? false : f.t === "list" ? [] : f.t === "num" ? 0 : "");
      if (f.t === "list") return Array.isArray(v) ? v.join("\n") : v === "" ? "" : String(v);
      if (f.t === "csv") return String(v ?? "").split(",").map(x => x.trim()).filter(Boolean).join("\n");
      if (f.t === "bool") return v === true || v === "true";
      if (f.t === "num") return Number(v);
      return typeof v === "object" ? JSON.stringify(v) : String(v);
    };
    const fromForm = (f, v) => {
      if (f.t === "list") return String(v || "").split("\n").map(x => x.trim()).filter(Boolean);
      if (f.t === "csv") return String(v || "").split("\n").map(x => x.trim()).filter(Boolean).join(",");
      if (f.t === "num") return v === "" || v == null || isNaN(Number(v)) ? 0 : Number(v);
      if (f.t === "bool") return !!v;
      if (f.t === "select" && typeof f.def === "number") return Number(v);
      return v == null ? "" : String(v);
    };
    async function load() {
      st.loading = true;
      try {
        const r = await cfgGet(props.s, props.file);
        Object.assign(st, { exists: r.exists, error: r.error || null, values: r.values || {} });
        for (const f of props.fields) if (f.k) { orig[keyOf(f)] = toForm(f, getAt(st.values, f.k)); draft[keyOf(f)] = orig[keyOf(f)]; }
        emit("loaded", st.values);
      } catch (e) { st.error = e.message; }
      finally { st.loading = false; }
    }
    onMounted(load);
    watch(() => props.file, load);
    const changed = computed(() => props.fields.filter(f => f.k && draft[keyOf(f)] !== orig[keyOf(f)]));
    const opts = f => {
      const list = (typeof f.o === "function" ? f.o(st.values) : f.o || []).map(o => Array.isArray(o) ? o : [o, o]);
      const cur = draft[keyOf(f)];
      return cur !== "" && cur != null && !list.some(o => String(o[0]) === String(cur)) ? [[cur, cur], ...list] : list;
    };
    async function save() {
      saving.value = true;
      try {
        const list = changed.value;
        const r = await cfgSet(props.s, props.file, list.map(f => ({ path: P(f.k), value: fromForm(f, draft[keyOf(f)]) })));
        for (const f of list) orig[keyOf(f)] = draft[keyOf(f)];
        if (r?.values) { st.values = r.values; emit("loaded", r.values); }
        let applied = false;
        if (props.reload && props.s.status === "running") { try { await run(props.s, props.reload, true, 5000); applied = true; } catch { } }
        sound.success();
        toast("Saved!", applied ? "The add-on is using the new settings now." : props.s.status === "running" ? (props.note || "Restart the server to use them.") : "They're used when the server starts.");
        emit("saved");
      } catch (e) { errToast(e, "Couldn't save"); }
      finally { saving.value = false; }
    }
    const undo = () => { for (const f of props.fields) if (f.k) draft[keyOf(f)] = orig[keyOf(f)]; };
    const hex = v => /^#[0-9a-f]{6}$/i.test(v || "") ? v : "#000000";
    return { st, draft, orig, keyOf, changed, save, undo, saving, opts, hex, shown, load, edit: () => openFile(props.s, props.file) };
  },
  template: `
  <div class="card fsettings">
    <div class="card-title" @click="shown=!shown" style="cursor:pointer"><ico :n="icon"></ico><h3>{{ title || 'Settings' }}</h3>
      <button class="btn sm ghost pc-only" title="Open the whole file in the file editor" @click.stop="edit"><ico n="file"></ico> Whole file</button>
      <ico :n="shown ? 'down' : 'right'"></ico></div>
    <template v-if="shown">
      <div v-if="st.loading" class="center" style="padding:20px"><spinner></spinner></div>
      <div v-else-if="!st.exists" class="callout warn"><ico n="info"></ico><div>This settings file isn't there yet. <b>Start the server once</b> and the add-on makes it.</div></div>
      <div v-else-if="st.error" class="callout bad"><ico n="warning"></ico><div>{{ st.error }}</div></div>
      <template v-else>
        <template v-for="(f, i) in fields" :key="i">
          <div v-if="f.h" class="fs-h">{{ f.h }}</div>
          <div v-else-if="!f.if || f.if(draft, st.values)" class="prop" :class="{changed: draft[keyOf(f)] !== orig[keyOf(f)]}">
            <div><div class="pk">{{ f.n }}</div><div class="pd" v-if="f.d">{{ f.d }}</div></div>
            <div class="row" style="justify-content:flex-end">
              <toggle v-if="f.t==='bool'" v-model="draft[keyOf(f)]"></toggle>
              <select v-else-if="f.t==='select'" class="select sm" v-model="draft[keyOf(f)]"><option v-for="o in opts(f)" :key="o[0]" :value="o[0]">{{ o[1] }}</option></select>
              <template v-else-if="f.t==='num'"><input class="input sm" type="number" :min="f.min" :max="f.max" :step="f.step || 'any'" v-model.number="draft[keyOf(f)]" style="max-width:140px"><span v-if="f.u" class="small muted">{{ f.u }}</span></template>
              <textarea v-else-if="f.t==='list' || f.t==='csv'" class="textarea mono small" rows="3" v-model="draft[keyOf(f)]" :placeholder="f.ph || 'One per line'"></textarea>
              <template v-else-if="f.t==='color'"><input type="color" class="colorpick" :value="hex(draft[keyOf(f)])" @input="draft[keyOf(f)] = $event.target.value"><input class="input sm mono" v-model="draft[keyOf(f)]" style="max-width:110px"></template>
              <input v-else class="input sm" v-model="draft[keyOf(f)]" :placeholder="f.ph">
            </div>
          </div>
        </template>
        <div class="row mt12 fs-save" v-if="changed.length"><span class="grow small warn">{{ changed.length }} unsaved change{{ changed.length > 1 ? 's' : '' }}</span>
          <button class="btn ghost sm" @click="undo">Undo</button><button class="btn primary sm" :class="{busy: saving}" @click="save"><ico n="check"></ico> Save</button></div>
      </template>
    </template>
  </div>`,
};

/** A list of names (players, groups...) with add and remove. */
export const FChips = {
  props: { modelValue: Array, ph: String, list: String },
  emits: ["update:modelValue", "add", "remove"],
  setup(props, { emit }) {
    const v = ref("");
    function add() { const x = v.value.trim(); if (!x) return; if (!(props.modelValue || []).includes(x)) { emit("update:modelValue", [...(props.modelValue || []), x]); emit("add", x); } v.value = ""; }
    function remove(x) { emit("update:modelValue", (props.modelValue || []).filter(y => y !== x)); emit("remove", x); }
    return { v, add, remove };
  },
  template: `
    <div class="chips">
      <span class="chip" v-for="x in modelValue || []" :key="x">{{ x }}<button @click="remove(x)" title="Remove"><ico n="x"></ico></button></span>
      <span class="row gap6"><input class="input sm" v-model="v" :placeholder="ph || 'Add...'" @keydown.enter.prevent="add" :list="list" style="width:150px"><button class="btn sm" @click="add"><ico n="plus"></ico></button></span>
    </div>`,
};

export const LIB = { FSettings, FNeedRun, FOut, FChips };
