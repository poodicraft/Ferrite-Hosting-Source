import { store, api } from "./api.js";
import { icon, pixelSvg } from "./pixel.js";
import { hashColor, titleCase, stripNs, sparkPath, sound, dismissToast } from "./util.js";

const { reactive, computed, ref, watch, onMounted, onBeforeUnmount, nextTick } = Vue;

// ------------------------------------------------------------------ dialogs (promise based)
export function confirmBox(opts) {
  return new Promise(resolve => {
    store.modal = { kind: "confirm", ...opts, resolve: v => { store.modal = null; resolve(v); } };
  });
}
export function promptBox(opts) {
  return new Promise(resolve => {
    store.modal = { kind: "prompt", value: opts.value || "", ...opts, resolve: v => { store.modal = null; resolve(v); } };
  });
}

// ------------------------------------------------------------------ item icons
// The PC draws every item's inventory picture once from Minecraft's own files (in the background on the app's first start).
let iconIdsLoad = null;
/** The ids of every item that has a picture (the real items), or null while there are no pictures yet. */
export function iconIds() {
  return iconIdsLoad ||= api.get("/api/icons").then(r => {
    if (!r.items?.length) { iconIdsLoad = null; return null; }   // not ready yet: ask again next time
    return new Set(r.items);
  }).catch(() => { iconIdsLoad = null; return null; });
}
const MATERIAL_COLORS = [
  ["netherite", "#4d4249"], ["diamond", "#36d6c6"], ["emerald", "#37c96a"], ["gold", "#f1c232"], ["iron", "#cfcfcf"], ["copper", "#d8794a"],
  ["redstone", "#d92e25"], ["lapis", "#3a5fd9"], ["amethyst", "#a970ff"], ["quartz", "#ece6dc"], ["coal", "#3a3a3a"], ["obsidian", "#2a1d3d"],
  ["leather", "#a06540"], ["chain", "#9aa0a6"], ["wool", "#eeeeee"], ["glass", "#bfe9f5"], ["sand", "#e3d39a"], ["dirt", "#8b5a3c"],
  ["grass", "#5ec44a"], ["stone", "#8a8a8a"], ["cobble", "#7a7a7a"], ["deepslate", "#4f4f55"], ["oak", "#b08a52"], ["spruce", "#7a5a3a"],
  ["birch", "#d8c98a"], ["jungle", "#a77a4f"], ["acacia", "#c2693a"], ["dark_oak", "#4f3620"], ["mangrove", "#7a3a30"], ["cherry", "#e7a3b3"],
  ["bamboo", "#c9c25a"], ["crimson", "#7a2a40"], ["warped", "#2a8a7a"], ["log", "#8a6a42"], ["planks", "#b08a52"], ["potion", "#c13cff"],
  ["apple", "#e2302a"], ["bread", "#d9a35a"], ["beef", "#c0503a"], ["pork", "#e88a8a"], ["chicken", "#e8c8a0"], ["cooked", "#b5652d"],
  ["carrot", "#ff8a1f"], ["potato", "#d9b25a"], ["fish", "#7ab0d6"], ["salmon", "#e86a4a"], ["cod", "#c9b48a"], ["bone", "#eee8d8"],
  ["arrow", "#bfbfbf"], ["torch", "#ffcf3a"], ["tnt", "#db3a2e"], ["slime", "#6fd35a"], ["ender", "#1f8a7a"], ["blaze", "#ffaa00"],
  ["snow", "#ffffff"], ["ice", "#a8d8ff"], ["clay", "#a4a8b8"], ["terracotta", "#b56a4a"], ["concrete", "#cfcfcf"], ["book", "#8b5a3c"],
];
export function itemColor(id) {
  const k = stripNs(id);
  for (const [m, c] of MATERIAL_COLORS) if (k.includes(m)) return c;
  return hashColor(k);
}
export function itemName(id, lang) {
  const k = stripNs(id);
  return (lang && (lang["item.minecraft." + k] || lang["block.minecraft." + k])) || titleCase(k);
}

export const ItemIcon = {
  props: { id: String, ver: String, size: { type: Number, default: 32 } },
  setup(props) {
    const failed = ref(false);
    const pack = computed(() => store.icons?.id || "");
    const building = computed(() => !pack.value && !!store.icons?.building);
    const src = computed(() => api.u(`/api/icons/${encodeURIComponent((props.id || "").replace(/^minecraft:/, ""))}?p=${encodeURIComponent(pack.value)}`));
    watch(src, () => { failed.value = false; });
    const abbr = computed(() => {
      const w = stripNs(props.id).split("_").filter(Boolean);
      return ((w[0] || "?")[0] + (w[1] ? w[1][0] : (w[0] || "")[1] || "")).toUpperCase();
    });
    return { failed, pack, building, src, abbr, itemColor, style: computed(() => ({ width: props.size + "px", height: props.size + "px" })) };
  },
  template: `
    <img v-if="pack && !failed" class="item-icon" :src="src" :style="style" alt="" draggable="false" @error="failed=true">
    <span v-else-if="building" class="item-icon loading" :style="style"></span>
    <span v-else class="item-icon fallback" :style="{...style, background: itemColor(id), fontSize: (size*0.38)+'px'}">{{ abbr }}</span>`,
};

// ------------------------------------------------------------------ small building blocks
export const Ico = {
  props: { n: String, cls: { type: String, default: "ico" } },
  computed: { svg() { return icon(this.n, this.cls); } },
  template: `<span style="display:inline-flex" v-html="svg"></span>`,
};

// Real Minecraft textures (img/mc) and server-type logos (img/logos): the same icons as the Ferrite Hosting website.
const LOGO_FILES = { paper: "paper.png", purpur: "purpur.svg", fabric: "fabric.png", forge: "forge.jpg", neoforge: "neoforge.png", folia: "folia.png", modrinth: "modrinth.jpg", playit: "playit.png" };
const ISO = new Set(["grass_block", "barrel", "bricks", "command_block", "furnace", "tnt", "crafting_table", "chain_command_block", "repeating_command_block", "spawner", "obsidian", "crying_obsidian", "stone", "cobblestone", "note_block", "oak_planks"]);
export const mcSrc = n => n && n.startsWith("logo:") ? "img/logos/" + LOGO_FILES[n.slice(5)] : "img/mc/" + n + ".png";
export const Mc = {
  props: { n: String, s: { type: [Number, String], default: 18 } },
  computed: {
    src() { return mcSrc(this.n); },
    cls() { return this.n && this.n.startsWith("logo:") ? "mc logo" : ISO.has(this.n) ? "mc iso" : "mc"; },
  },
  template: `<img v-if="n" :class="cls" :src="src" :style="{width: s+'px', height: s+'px'}" alt="" draggable="false">`,
};
// server types use their real logos; server icon choices use real item/block textures
export const TYPE_ICON = { vanilla: "grass_block", paper: "logo:paper", purpur: "logo:purpur", fabric: "logo:fabric", forge: "logo:forge", neoforge: "logo:neoforge", folia: "logo:folia" };
export const CHOICE_TEX = { grass: "grass_block", diamond: "diamond", sword: "diamond_sword", pickaxe: "iron_pickaxe", tnt: "tnt", chest: "barrel", heart: "heart", cake: "cake", star: "nether_star", potion: "potion", apple: "golden_apple", skull: "bone", fire: "fire_charge", crown: "golden_helmet", slime: "slime_ball", pearl: "ender_pearl" };

export const Pix = {
  props: { n: String, size: { type: [Number, String], default: 32 } },
  computed: {
    tex() { return TYPE_ICON[this.n] || CHOICE_TEX[this.n] || null; },
    svg() { return this.tex ? "" : pixelSvg(this.n); },
  },
  template: `<mc v-if="tex" :n="tex" :s="size"></mc><span v-else class="pixw" :style="{display:'inline-flex', width: size+'px', height: size+'px'}" v-html="svg"></span>`,
};

export const ServerIcon = {
  props: { server: Object, size: { type: Number, default: 40 } },
  setup() { return { api }; },
  template: `
    <span class="sicon" :style="{width: size+'px', height: size+'px', display:'grid', placeItems:'center', borderRadius: (size/4.5)+'px', overflow:'hidden', background: (server?.color||'#5ec44a') + '33', flex: 'none'}">
      <img v-if="server?.hasServerIcon" :src="api.u('/api/servers/' + server.id + '/icon?v=' + server.iconStamp)" style="width:100%;height:100%;image-rendering:pixelated">
      <pix-art v-else :n="server?.icon || 'grass'" :size="size*0.78"></pix-art>
    </span>`,
};

export const PlayerHead = {
  props: { name: String, uuid: String, size: { type: Number, default: 40 } },
  setup(props) {
    const failed = ref(false);
    const src = computed(() => api.u("/api/head/" + encodeURIComponent(props.name || props.uuid || "Steve")));
    watch(() => props.name, () => failed.value = false);
    return { failed, src };
  },
  template: `
    <img v-if="!failed" class="head" :src="src" :style="{width: size+'px', height: size+'px'}" @error="failed=true" draggable="false">
    <span v-else class="head" :style="{width: size+'px', height: size+'px', display:'inline-block', overflow:'hidden'}"><pix-art n="steve" :size="size"></pix-art></span>`,
};

export const Toggle = {
  props: { modelValue: Boolean, disabled: Boolean },
  emits: ["update:modelValue", "change"],
  template: `<label class="toggle" :class="{disabled}" @click.stop><input type="checkbox" :checked="modelValue" @change="$emit('update:modelValue', $event.target.checked); $emit('change', $event.target.checked)"><span class="track"></span><span class="knob"></span></label>`,
};

export const RangeSlider = {
  props: { modelValue: Number, min: { type: Number, default: 0 }, max: { type: Number, default: 100 }, step: { type: Number, default: 1 } },
  emits: ["update:modelValue", "change"],
  computed: { pct() { return ((this.modelValue - this.min) / (this.max - this.min) * 100) + "%"; } },
  template: `<input class="range" type="range" :min="min" :max="max" :step="step" :value="modelValue" :style="{'--p': pct}"
    @input="$emit('update:modelValue', Number($event.target.value))" @change="$emit('change', Number($event.target.value))">`,
};

export const Modal = {
  props: { title: String, wide: Boolean, xwide: Boolean, icon: String },
  emits: ["close"],
  setup(props, { emit }) {
    const onKey = e => { if (e.key === "Escape") emit("close"); };
    onMounted(() => window.addEventListener("keydown", onKey));
    onBeforeUnmount(() => window.removeEventListener("keydown", onKey));
    return {};
  },
  // Always drawn on top of the whole app (a dialog opened inside a card would otherwise be stuck inside the card's layer).
  template: `
    <teleport to="body">
    <div class="modal-back" @mousedown.self="$emit('close')">
      <div class="modal" :class="{wide, xwide}">
        <div class="modal-head"><ico v-if="icon" :n="icon"></ico><h2>{{ title }}</h2><button class="btn ghost sm icon" @click="$emit('close')"><ico n="x"></ico></button></div>
        <div class="modal-body"><slot></slot></div>
        <div class="modal-foot" v-if="$slots.foot"><slot name="foot"></slot></div>
      </div>
    </div>
    </teleport>`,
};

export const GlobalModal = {
  setup() {
    const input = ref(null);
    watch(() => store.modal, async m => { if (m?.kind === "prompt") { await nextTick(); input.value?.focus(); input.value?.select(); } });
    return { store, input };
  },
  template: `
    <modal v-if="store.modal && (store.modal.kind==='confirm' || store.modal.kind==='prompt')" :title="store.modal.title" :icon="store.modal.icon || (store.modal.danger ? 'warning' : 'info')" @close="store.modal.resolve(null)">
      <p class="muted" style="line-height:1.5" v-if="store.modal.text" v-html="store.modal.text"></p>
      <div v-if="store.modal.kind==='prompt'" class="field mt12">
        <label v-if="store.modal.label">{{ store.modal.label }}</label>
        <input ref="input" class="input" v-model="store.modal.value" :placeholder="store.modal.placeholder || ''" @keydown.enter="store.modal.resolve(store.modal.value)">
      </div>
      <label v-if="store.modal.check" class="row mt12" style="cursor:pointer"><input type="checkbox" v-model="store.modal.checked"> <span>{{ store.modal.check }}</span></label>
      <template #foot>
        <button class="btn ghost" @click="store.modal.resolve(null)">{{ store.modal.cancel || 'Cancel' }}</button>
        <button class="btn" :class="store.modal.danger ? 'danger' : 'primary'" @click="store.modal.resolve(store.modal.kind==='prompt' ? store.modal.value : (store.modal.check ? {ok:true, checked: !!store.modal.checked} : true))">{{ store.modal.ok || 'OK' }}</button>
      </template>
    </modal>`,
};

export const Toasts = {
  setup() { return { store, dismissToast, icon }; },
  template: `
    <div class="toasts">
      <div v-for="t in store.toasts" :key="t.id" class="toast" :class="t.kind" @click="dismissToast(t.id)">
        <div class="t-icon"><span v-html="icon(t.icon || (t.kind==='error' ? 'warning' : t.kind==='info' ? 'info' : 'star'))" :style="{color: t.kind==='error' ? '#ff7070' : t.kind==='info' ? '#6fe9ff' : '#ffff55', display:'flex'}"></span></div>
        <div style="min-width:0"><div class="t-title">{{ t.title }}</div><div class="t-text" v-if="t.text">{{ t.text }}</div></div>
      </div>
    </div>`,
};

export const Sparkline = {
  props: { values: Array, max: Number, color: { type: String, default: "var(--accent)" } },
  computed: { d() { return sparkPath(this.values || [], 100, 30, this.max); } },
  template: `<svg class="spark" viewBox="0 0 100 30" preserveAspectRatio="none"><path v-if="d" :d="d + ' L100,30 L0,30 Z'" :fill="color" opacity=".25"/><path v-if="d" :d="d" fill="none" :stroke="color" stroke-width="1.6" vector-effect="non-scaling-stroke"/></svg>`,
};

export const Hearts = {
  props: { value: Number, max: { type: Number, default: 20 } },
  computed: {
    list() {
      const n = Math.min(30, Math.ceil((this.max || 20) / 2));
      const v = this.value || 0;
      return Array.from({ length: n }, (_, i) => v >= i * 2 + 2 ? "heart_full" : v >= i * 2 + 1 ? "heart_half" : "heart_empty");
    },
  },
  template: `<div class="icons-row"><pix-art v-for="(h,i) in list" :key="i" :n="h" :size="16"></pix-art></div>`,
};

export const Hunger = {
  props: { value: Number },
  computed: {
    list() {
      const v = this.value || 0;
      return Array.from({ length: 10 }, (_, i) => v >= i * 2 + 2 ? "food_full" : v >= i * 2 + 1 ? "food_half" : "food_empty").reverse();
    },
  },
  template: `<div class="icons-row"><pix-art v-for="(h,i) in list" :key="i" :n="h" :size="16"></pix-art></div>`,
};

export const Empty = {
  props: { art: { type: String, default: "grass" }, title: String, text: String },
  template: `<div class="empty"><div class="big"><pix-art :n="art" :size="96"></pix-art></div><h2>{{ title }}</h2><p v-if="text">{{ text }}</p><div class="mt16"><slot></slot></div></div>`,
};

export const Spinner = {
  props: { sm: Boolean },
  template: `<span class="spinner" :class="{sm}"><span class="cube"><i></i><i></i><i></i><i></i><i></i><i></i></span></span>`,
};

export const StatusPill = {
  props: { s: Object },
  computed: {
    label() {
      const s = this.s;
      if (!s) return "";
      if (s.status === "installing") return "Installing " + Math.round(s.install?.percent || 0) + "%";
      if (s.installState === "failed") return "Install failed";
      return { running: "Online", starting: "Starting...", stopping: "Stopping...", crashed: "Crashed", stopped: "Offline" }[s.status] || s.status;
    },
  },
  template: `<span class="status-pill" :class="s?.status"><span class="status-dot" :class="s?.status"></span>{{ label }}</span>`,
};

export function registerCommon(app) {
  app.component("ico", Ico);
  app.component("pix-art", Pix);
  app.component("mc", Mc);
  app.component("server-icon", ServerIcon);
  app.component("player-head", PlayerHead);
  app.component("toggle", Toggle);
  app.component("range-slider", RangeSlider);
  app.component("modal", Modal);
  app.component("global-modal", GlobalModal);
  app.component("toasts", Toasts);
  app.component("sparkline", Sparkline);
  app.component("hearts", Hearts);
  app.component("hunger", Hunger);
  app.component("empty-state", Empty);
  app.component("spinner", Spinner);
  app.component("status-pill", StatusPill);
  app.component("item-icon", ItemIcon);
}
