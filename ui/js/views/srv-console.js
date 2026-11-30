import { api, on } from "../api.js";
import { colorize, errToast, sound } from "../util.js";
import { COMMANDS, QUICK_CMDS } from "../data.js";

const { ref, computed, onMounted, onBeforeUnmount, nextTick, watch } = Vue;
const MAX = 2500;

export default {
  props: { s: Object },
  setup(props) {
    const lines = ref([]);
    const box = ref(null);
    const input = ref(null);
    const cmd = ref("");
    const filter = ref("");
    const level = ref("all");
    const follow = ref(true);
    const showTime = ref(false);
    const unseen = ref(0);
    const history = JSON.parse(localStorage.getItem("mcsh-cmd-history") || "[]");
    let hIndex = -1;
    const sugIndex = ref(0);

    const shown = computed(() => {
      let l = lines.value;
      if (level.value === "warn") l = l.filter(x => x.l === 1 || x.l === 2);
      else if (level.value === "error") l = l.filter(x => x.l === 2);
      else if (level.value === "cmd") l = l.filter(x => x.l >= 3);
      if (filter.value.trim()) {
        const f = filter.value.toLowerCase();
        l = l.filter(x => x.s.toLowerCase().includes(f));
      }
      return l;
    });

    function atBottom() { const b = box.value; return !b || b.scrollHeight - b.scrollTop - b.clientHeight < 40; }
    async function scrollDown(force) {
      await nextTick();
      if (box.value && (force || follow.value)) { box.value.scrollTop = box.value.scrollHeight; unseen.value = 0; }
    }
    function onScroll() { follow.value = atBottom(); if (follow.value) unseen.value = 0; }

    async function load() {
      try { lines.value = await api.get(`/api/servers/${props.s.id}/console`); scrollDown(true); } catch (e) { errToast(e); }
    }
    const offs = [];
    onMounted(() => {
      load();
      offs.push(on("console", d => {
        if (d.id !== props.s.id) return;
        const arr = lines.value.concat(d.lines);
        lines.value = arr.length > MAX ? arr.slice(arr.length - MAX) : arr;
        if (follow.value) scrollDown(); else unseen.value += d.lines.length;
      }));
      offs.push(on("console.clear", d => { if (d.id === props.s.id) lines.value = []; }));
      input.value?.focus();
    });
    onBeforeUnmount(() => offs.forEach(o => o()));
    watch(() => props.s.id, load);

    const suggestions = computed(() => {
      const t = cmd.value;
      if (!t || t.includes("  ")) return [];
      const words = t.split(" ");
      if (words.length === 1) return COMMANDS.filter(c => c[0].startsWith(t.toLowerCase()) && c[0].trim() !== t).slice(0, 8);
      const last = words[words.length - 1].toLowerCase();
      const head = words.slice(0, -1).join(" ") + " ";
      const names = (props.s.players || []).map(p => p.name).filter(n => n.toLowerCase().startsWith(last) && n.toLowerCase() !== last);
      return names.slice(0, 8).map(n => [head + n + " ", "player"]);
    });
    watch(suggestions, () => sugIndex.value = 0);

    async function send() {
      const text = cmd.value.trim();
      if (!text) return;
      try {
        await api.post(`/api/servers/${props.s.id}/console`, { command: text });
        history.unshift(text);
        if (history.length > 60) history.pop();
        localStorage.setItem("mcsh-cmd-history", JSON.stringify(history));
        hIndex = -1;
        cmd.value = "";
        follow.value = true;
        scrollDown(true);
        sound.click();
      } catch (e) { errToast(e, "Command failed"); }
    }
    function onKey(e) {
      const sg = suggestions.value;
      if (e.key === "Tab" && sg.length) { e.preventDefault(); cmd.value = sg[sugIndex.value][0]; return; }
      if (e.key === "ArrowUp") {
        e.preventDefault();
        if (sg.length && hIndex < 0) { sugIndex.value = (sugIndex.value + sg.length - 1) % sg.length; return; }
        if (hIndex < history.length - 1) { hIndex++; cmd.value = history[hIndex]; }
      } else if (e.key === "ArrowDown") {
        e.preventDefault();
        if (sg.length && hIndex < 0) { sugIndex.value = (sugIndex.value + 1) % sg.length; return; }
        if (hIndex > 0) { hIndex--; cmd.value = history[hIndex]; } else { hIndex = -1; cmd.value = ""; }
      } else if (e.key === "Enter") {
        if (sg.length && hIndex < 0 && sg[sugIndex.value][0].trim() !== cmd.value.trim() && sg[sugIndex.value][0].endsWith(" ")) { e.preventDefault(); cmd.value = sg[sugIndex.value][0]; return; }
        send();
      } else if (e.key === "Escape") { cmd.value = ""; }
    }
    async function clear() { try { await api.post(`/api/servers/${props.s.id}/console/clear`); } catch (e) { errToast(e); } }
    function quick(c) { cmd.value = c; send(); }
    function fmtTime(t) { return new Date(t).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" }); }
    function openLogs() { api.post(`/api/servers/${props.s.id}/open-folder`, { path: "logs" }).catch(e => errToast(e)); }

    return { lines, shown, box, input, cmd, filter, level, follow, showTime, unseen, onScroll, scrollDown, send, onKey, suggestions, sugIndex, clear, quick, fmtTime, colorize, QUICK_CMDS, openLogs };
  },
  template: `
  <div class="col gap16">
    <div class="row wrap">
      <div class="input-icon" style="width:260px"><ico n="search"></ico><input class="input sm" v-model="filter" placeholder="Search the console..."></div>
      <div class="seg">
        <button :class="{on: level==='all'}" @click="level='all'">All</button>
        <button :class="{on: level==='warn'}" @click="level='warn'"><ico n="warning"></ico> Warnings</button>
        <button :class="{on: level==='error'}" @click="level='error'"><mc n="barrier" :s="14"></mc> Errors</button>
        <button :class="{on: level==='cmd'}" @click="level='cmd'"><mc n="command_block" :s="14"></mc> Commands</button>
      </div>
      <span class="grow"></span>
      <label class="row small"><toggle v-model="showTime"></toggle> Time</label>
      <button class="pc-only btn sm ghost" @click="openLogs"><ico n="folder"></ico> Log files</button>
      <button class="btn sm ghost" @click="clear"><ico n="trash"></ico> Clear view</button>
    </div>

    <div class="console" style="height: calc(100vh - 380px); min-height: 380px; position:relative">
      <div class="console-bar"><span class="dots"><i></i><i></i><i></i></span><b class="small">{{ s.name }}</b><span class="small" style="color:#7c82ad">— {{ shown.length }} lines</span><span class="grow"></span>
        <span class="small" :style="{color: follow ? '#5ec44a' : '#ffd76a'}">{{ follow ? '● following' : 'paused (scrolled up)' }}</span></div>
      <div class="console-lines" ref="box" @scroll="onScroll">
        <div v-for="l in shown" :key="l.n" class="ln" :class="'l'+l.l"><span class="ts" v-if="showTime">{{ fmtTime(l.t) }}</span><span v-html="colorize(l.s)"></span></div>
        <div v-if="!lines.length" style="color:#5d6390;padding:20px 0">Nothing here yet. Press <b>Start</b> and watch the server boot up!</div>
      </div>
      <button v-if="unseen" class="btn sm primary" style="position:absolute;right:20px;bottom:70px" @click="follow=true; scrollDown(true)">{{ unseen }} new lines ↓</button>
      <div class="console-input">
        <div class="suggest" v-if="suggestions.length">
          <div v-for="(sg,i) in suggestions" :key="sg[0]" :class="{on: i===sugIndex}" @mousedown.prevent="cmd = sg[0]; input.focus()">{{ sg[0] }}<span>{{ sg[1] }}</span></div>
        </div>
        <span class="prompt">&gt;</span>
        <input ref="input" v-model="cmd" :disabled="s.status!=='running' && s.status!=='starting'" :placeholder="s.status==='running' ? 'Type a command, Tab = autocomplete, ↑ = history' : 'Start the server to type commands'" @keydown="onKey" spellcheck="false" autocomplete="off">
        <button class="btn sm primary" :disabled="s.status!=='running'" @click="send"><ico n="send"></ico> Send</button>
      </div>
    </div>
    <div class="quick-cmds"><button class="btn sm" v-for="q in QUICK_CMDS" :key="q.c" :disabled="s.status!=='running'" @click="quick(q.c)"><mc :n="q.i" :s="14"></mc> {{ q.l }}</button></div>
  </div>`,
};
