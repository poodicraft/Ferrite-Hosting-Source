import { api, store } from "../api.js";
import { errToast, toast, sound, fmtBytes, ago } from "../util.js";
import { confirmBox, promptBox } from "../components.js";

const { ref, computed, nextTick, onMounted, onBeforeUnmount } = Vue;

const ICONS = { jar: "enchanted_book", zip: "bundle", png: "painting", jpg: "painting", json: "comparator", yml: "comparator", yaml: "comparator", toml: "comparator", properties: "comparator", txt: "paper", log: "writable_book", gz: "bundle",
  dat: "map", nbt: "map", mca: "grass_block", bat: "command_block", sh: "command_block", lock: "barrier", conf: "comparator", cfg: "comparator", md: "writable_book", js: "writable_book", sk: "writable_book" };

export default {
  props: { s: Object },
  setup(props) {
    const path = ref("");
    const data = ref(null);
    const over = ref(false);
    const editor = ref(null);
    const saving = ref(false);
    const area = ref(null);
    const gutter = ref(null);
    const find = ref(null);
    const findText = ref("");

    async function load(p = path.value) {
      try { data.value = await api.get(`/api/servers/${props.s.id}/files?path=${encodeURIComponent(p)}`); path.value = data.value.path || ""; }
      catch (e) { errToast(e); }
    }
    onMounted(async () => {
      // opened with a file in the address (e.g. from a featured add-on's "Whole file" button): open it right away
      const want = store.route.sub;
      if (!want) { load(""); return; }
      const cut = want.lastIndexOf("/");
      await load(cut > 0 ? want.slice(0, cut) : "");
      open({ name: want.slice(cut + 1), dir: false });
    });
    const crumbs = computed(() => { const parts = path.value ? path.value.split("/") : []; return parts.map((n, i) => ({ n, p: parts.slice(0, i + 1).join("/") })); });
    const join = n => (path.value ? path.value + "/" : "") + n;
    const icon = e => e.dir ? "barrel" : ICONS[(e.name.split(".").pop() || "").toLowerCase()] || "paper";
    const lines = computed(() => editor.value ? editor.value.content.split("\n").length : 0);

    async function open(e) {
      if (e.dir) { load(join(e.name)); sound.click(); return; }
      if (e.kind === "binary") { binaryChoice(e); return; }
      try {
        const r = await api.get(`/api/servers/${props.s.id}/files/content?path=${encodeURIComponent(join(e.name))}`);
        editor.value = { path: join(e.name), name: e.name, content: r.content, orig: r.content, mode: r.mode, encoding: r.encoding };
        await nextTick(); area.value?.focus();
      } catch (err) {
        if (String(err.message).startsWith("BINARY:")) binaryChoice(e); else errToast(err, "Can't open this file");
      }
    }
    async function binaryChoice(e) {
      const r = await confirmBox({ title: e.name, icon: "file", text: "This file isn't text, so it can't be edited inside the app. Open it with the program Windows uses for it?", ok: "Open in Windows", cancel: "Close" });
      if (r) openNative(e);
    }
    function openNative(e) { api.post(`/api/servers/${props.s.id}/files/open-native`, { path: join(e.name) }).catch(err => errToast(err)); }
    async function save() {
      if (!editor.value) return;
      saving.value = true;
      try {
        await api.put(`/api/servers/${props.s.id}/files/content`, { path: editor.value.path, content: editor.value.content, mode: editor.value.mode, encoding: editor.value.encoding });
        editor.value.orig = editor.value.content; sound.success(); toast("Saved", editor.value.name, "success", "save", 2000);
        if (props.s.status === "running" && /\.(properties|yml|yaml|json|toml|cfg|conf)$/i.test(editor.value.name)) toast("Restart to apply", "The server reads most settings when it starts.", "info", "restart", 3500);
      } catch (e) { errToast(e, "Save failed"); }
      finally { saving.value = false; }
    }
    function onAreaKey(ev) {
      if (ev.key === "Tab") {
        ev.preventDefault();
        const el = ev.target, st = el.selectionStart, en = el.selectionEnd, v = editor.value.content;
        editor.value.content = v.slice(0, st) + "  " + v.slice(en);
        nextTick(() => { el.selectionStart = el.selectionEnd = st + 2; });
      }
    }
    function syncScroll() { if (gutter.value && area.value) gutter.value.scrollTop = area.value.scrollTop; }
    function findNext() {
      const el = area.value, t = findText.value;
      if (!el || !t) return;
      const v = editor.value.content.toLowerCase(), q = t.toLowerCase();
      let i = v.indexOf(q, el.selectionEnd);
      if (i < 0) i = v.indexOf(q);
      if (i < 0) { toast("Not found", t, "info", "search", 1500); return; }
      el.focus(); el.setSelectionRange(i, i + t.length);
      const line = editor.value.content.slice(0, i).split("\n").length;
      el.scrollTop = Math.max(0, (line - 5) * 19.5);
    }
    function onKey(e) {
      if (!editor.value) return;
      if (e.ctrlKey && e.key.toLowerCase() === "s") { e.preventDefault(); save(); }
      if (e.ctrlKey && e.key.toLowerCase() === "f") { e.preventDefault(); nextTick(() => find.value?.focus()); }
    }
    onMounted(() => window.addEventListener("keydown", onKey));
    onBeforeUnmount(() => window.removeEventListener("keydown", onKey));
    async function closeEditor() {
      if (editor.value && editor.value.content !== editor.value.orig && !await confirmBox({ title: "Discard changes?", text: "You have unsaved changes.", ok: "Discard", danger: true })) return;
      editor.value = null;
    }
    async function del(e) {
      if (!await confirmBox({ title: `Delete ${e.name}?`, text: e.dir ? "The folder and everything inside it will be deleted." : "This file will be deleted.", ok: "Delete", danger: true })) return;
      try { await api.post(`/api/servers/${props.s.id}/files/delete`, { paths: [join(e.name)] }); load(); } catch (err) { errToast(err); }
    }
    async function rename(e) {
      const n = await promptBox({ title: "Rename", value: e.name, ok: "Rename" });
      if (!n || n === e.name) return;
      try { await api.post(`/api/servers/${props.s.id}/files/rename`, { path: join(e.name), name: n }); load(); } catch (err) { errToast(err); }
    }
    async function mkdir() {
      const n = await promptBox({ title: "New folder", label: "Folder name", ok: "Create" });
      if (!n) return;
      try { await api.post(`/api/servers/${props.s.id}/files/mkdir`, { path: join(n) }); load(); } catch (err) { errToast(err); }
    }
    async function newFile() {
      const n = await promptBox({ title: "New file", label: "File name (for example config.yml)", ok: "Create" });
      if (!n) return;
      try { await api.post(`/api/servers/${props.s.id}/files/new`, { path: join(n) }); await load(); open({ name: n, dir: false, kind: "text" }); } catch (err) { errToast(err); }
    }
    async function upload(files) {
      if (!files.length) return;
      try { const r = await api.upload(`/api/servers/${props.s.id}/files/upload?path=${encodeURIComponent(path.value)}`, files); toast(`Uploaded ${r.saved} file(s)`, ""); load(); }
      catch (e) { errToast(e, "Upload failed"); }
    }
    function download(e) { window.open(api.u(`/api/servers/${props.s.id}/files/download?path=${encodeURIComponent(join(e.name))}`), "_blank"); }
    function explorer() { api.post(`/api/servers/${props.s.id}/open-folder`, { path: path.value }).catch(e => errToast(e)); }
    function up() { load(path.value.split("/").slice(0, -1).join("/")); }
    return { path, data, over, editor, saving, crumbs, icon, open, save, closeEditor, del, rename, mkdir, newFile, upload, download, explorer, up, load, fmtBytes, ago,
      area, gutter, lines, onAreaKey, syncScroll, find, findText, findNext, openNative };
  },
  template: `
  <div class="card" @dragover.prevent="over=true" @dragleave.self="over=false" @drop.prevent="over=false; upload([...$event.dataTransfer.files])" :style="over ? 'outline: 3px dashed var(--accent)' : ''">
    <div class="row mb12 wrap">
      <button class="btn sm icon" :disabled="!path" @click="up" title="Up"><ico n="left"></ico></button>
      <div class="crumbs grow"><a @click="load('')"><mc n="barrel" :s="16"></mc> {{ s.name }}</a><template v-for="c in crumbs" :key="c.p"><span class="faint">/</span><a @click="load(c.p)">{{ c.n }}</a></template></div>
      <button class="btn sm" @click="newFile"><ico n="file"></ico> New file</button>
      <button class="btn sm" @click="mkdir"><ico n="plus"></ico> Folder</button>
      <label class="btn sm"><ico n="upload"></ico> Upload files<input type="file" multiple hidden @change="upload([...$event.target.files]); $event.target.value=''"></label>
      <label class="btn sm pc-only"><ico n="folder"></ico> Upload folder<input type="file" webkitdirectory hidden @change="upload([...$event.target.files]); $event.target.value=''"></label>
      <button class="btn sm ghost icon" title="Refresh" @click="load()"><ico n="refresh"></ico></button>
      <button class="pc-only btn sm ghost" @click="explorer"><ico n="external"></ico> Explorer</button>
    </div>
    <div class="file-list">
      <div class="file-row head"><span></span><span>Name</span><span>Size</span><span>Changed</span><span></span></div>
      <div v-for="e in data?.entries || []" :key="e.name" class="file-row" @click="open(e)">
        <span class="ficon"><mc :n="icon(e)" :s="20"></mc></span>
        <span class="ellipsis" :class="{bold: e.dir}">{{ e.name }}</span>
        <span class="small muted">{{ e.dir ? '' : fmtBytes(e.size) }}</span>
        <span class="small muted">{{ ago(e.modified) }}</span>
        <span class="acts" @click.stop>
          <button v-if="!e.dir && e.kind!=='binary'" class="btn sm ghost icon" title="Edit" @click="open(e)"><ico n="edit"></ico></button>
          <button v-if="!e.dir" class="pc-only btn sm ghost icon" title="Open in Windows" @click="openNative(e)"><ico n="external"></ico></button>
          <button v-if="!e.dir" class="btn sm ghost icon" title="Download" @click="download(e)"><ico n="download"></ico></button>
          <button class="btn sm ghost icon" title="Rename" @click="rename(e)"><ico n="dots"></ico></button>
          <button class="btn sm ghost icon" title="Delete" @click="del(e)"><ico n="trash"></ico></button>
        </span>
      </div>
      <div v-if="data && !data.entries.length" class="muted center" style="padding:20px">This folder is empty. Drop files here to upload.</div>
    </div>
    <div class="tiny faint mt12">Click a file to edit it - configs, plugin/mod settings, scripts, and even Minecraft data files (.dat). Drag & drop to upload.</div>

    <modal v-if="editor" :title="editor.name" icon="edit" xwide @close="closeEditor">
      <div class="row mb8 wrap">
        <span class="badge" :class="editor.mode==='nbt' ? 'purple' : 'blue'">{{ editor.mode==='nbt' ? 'Minecraft data (NBT)' : 'Text · ' + (editor.encoding || 'utf-8') }}</span>
        <span class="small muted" v-if="editor.mode==='nbt'">Shown as text. Keep the { } and suffixes like 1b, 2.0f. A backup is made when you save.</span>
        <span class="grow"></span>
        <div class="input-icon" style="width:220px"><ico n="search"></ico><input ref="find" class="input sm" v-model="findText" placeholder="Find (Enter = next)" @keydown.enter.prevent="findNext"></div>
      </div>
      <div class="editor-wrap">
        <pre ref="gutter" class="gutter"><span v-for="n in lines" :key="n">{{ n }}\n</span></pre>
        <textarea ref="area" class="editor" v-model="editor.content" spellcheck="false" wrap="off" @keydown="onAreaKey" @scroll="syncScroll"></textarea>
      </div>
      <template #foot>
        <span class="grow small muted mono">{{ editor.path }}</span>
        <span class="small warn" v-if="editor.content!==editor.orig">● unsaved</span>
        <button class="btn ghost" @click="closeEditor">Close</button>
        <button class="btn primary" :class="{busy: saving}" @click="save"><ico n="save"></ico> Save <span class="kbd">Ctrl+S</span></button>
      </template>
    </modal>
  </div>`,
};
