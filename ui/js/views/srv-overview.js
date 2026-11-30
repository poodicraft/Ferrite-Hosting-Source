import { store, api, on } from "../api.js";
import { go, fmtBytes, uptime, errToast, toast, sound, colorize, copy } from "../util.js";
import { promptBox } from "../components.js";
import { QUICK_CMDS } from "../data.js";

const { computed, ref, onMounted, onBeforeUnmount, watch } = Vue;

export default {
  props: { s: Object },
  setup(props) {
    const lines = ref([]);
    const cmd = ref("");
    const now = ref(Date.now());
    let tick;
    const hist = computed(() => store.stats[props.s.id] || []);
    const cpuVals = computed(() => hist.value.map(h => h.cpu));
    const ramVals = computed(() => hist.value.map(h => h.ram));
    const ramPct = computed(() => props.s.ram ? Math.min(100, props.s.ram / 1048576 / props.s.memoryMb * 100) : 0);

    async function load() {
      try {
        const [c, h] = await Promise.all([api.get(`/api/servers/${props.s.id}/console`), api.get(`/api/servers/${props.s.id}/history`)]);
        lines.value = c.slice(-14);
        if (!store.stats[props.s.id]?.length) store.stats[props.s.id] = h.map(x => ({ t: x[0], cpu: x[1], ram: x[2], players: x[3] }));
      } catch {}
    }
    const offs = [];
    onMounted(() => {
      load();
      tick = setInterval(() => now.value = Date.now(), 1000);
      offs.push(on("console", d => { if (d.id === props.s.id) lines.value = [...lines.value, ...d.lines].slice(-14); }));
      offs.push(on("console.clear", d => { if (d.id === props.s.id) lines.value = []; }));
    });
    onBeforeUnmount(() => { clearInterval(tick); offs.forEach(o => o()); });
    watch(() => props.s.id, load);

    async function send(c) {
      const text = (c ?? cmd.value).trim();
      if (!text) return;
      try { await api.post(`/api/servers/${props.s.id}/console`, { command: text }); if (!c) cmd.value = ""; sound.click(); }
      catch (e) { errToast(e, "Command failed"); }
    }
    async function broadcast() {
      const m = await promptBox({ title: "Message everyone", label: "Message", placeholder: "Hello everyone!", ok: "Send" });
      if (m) send("say " + m);
    }
    async function backup() {
      try { toast("Backing up...", "Saving a copy of the world", "info", "archive"); const r = await api.post(`/api/servers/${props.s.id}/backups`, {}); toast("Backup saved!", r.name); }
      catch (e) { errToast(e, "Backup failed"); }
    }
    const running = computed(() => props.s.status === "running");
    const tpsColor = computed(() => props.s.tps == null ? "" : props.s.tps >= 18 ? "ok" : props.s.tps >= 14 ? "warn" : "bad");

    return { store, lines, cmd, send, broadcast, backup, go, fmtBytes, uptime, now, cpuVals, ramVals, ramPct, colorize, running, tpsColor, QUICK_CMDS, copy };
  },
  template: `
  <div>
    <div class="stat-tiles">
      <div class="tile"><div class="k"><ico n="power"></ico>Status</div><div class="v" style="font-size:20px"><status-pill :s="s"></status-pill></div><div class="tiny muted mt4" v-if="running">up {{ uptime(s.startedAt) }}<span v-show="false">{{ now }}</span></div></div>
      <div class="tile"><div class="k"><ico n="users"></ico>Players</div><div class="v">{{ s.players.length }}<small> / {{ s.maxPlayers }}</small></div></div>
      <div class="tile"><div class="k"><ico n="cpu"></ico>CPU</div><div class="v">{{ running ? s.cpu : 0 }}<small>%</small></div><sparkline :values="cpuVals" :max="100"></sparkline></div>
      <div class="tile"><div class="k"><ico n="ram"></ico>Memory</div><div class="v">{{ running ? fmtBytes(s.ram) : '0 B' }}</div><div class="meter mt4"><div :style="{width: ramPct + '%', background: ramPct > 90 ? 'var(--red)' : 'var(--accent)'}"></div></div><sparkline :values="ramVals" color="var(--diamond)"></sparkline></div>
      <div class="tile"><div class="k"><ico n="zap"></ico>Speed (TPS)</div><div class="v" :class="tpsColor">{{ running && s.tps!=null ? s.tps : '-' }}<small> / 20</small></div><div class="tiny muted mt4" v-if="s.mspt">{{ s.mspt }} ms per tick</div></div>
      <div class="tile"><div class="k"><ico n="ram"></ico>RAM limit</div><div class="v">{{ (s.memoryMb/1024).toFixed(1) }}<small> GB</small></div><button class="linkbtn tiny" @click="go('server', s.id, 'settings')">change</button></div>
    </div>

    <div class="grid c2" style="align-items:start">
      <div class="col gap16">
        <div class="card">
          <div class="card-title"><ico n="users"></ico><h3>Online players</h3><button class="btn sm ghost" @click="go('server', s.id, 'players')">All players <ico n="right"></ico></button></div>
          <div v-if="!s.players.length" class="muted small center" style="padding:16px">{{ running ? 'Nobody is online yet. Share your address with friends!' : 'Start the server to play.' }}</div>
          <div class="col gap6" v-else>
            <div v-for="p in s.players" :key="p.name" class="row player-card" style="padding:8px" @click="go('server', s.id, 'players', p.name)">
              <player-head :name="p.name" :size="34"></player-head>
              <div class="grow"><div class="pname">{{ p.name }}</div><div class="tiny muted">online for {{ uptime(p.since) }}</div></div>
              <ico n="right"></ico>
            </div>
          </div>
        </div>
        <div class="card">
          <div class="card-title"><ico n="bolt"></ico><h3>Quick actions</h3></div>
          <div class="quick-cmds">
            <button class="btn sm" v-for="q in QUICK_CMDS" :key="q.c" :disabled="!running" @click="send(q.c)"><mc :n="q.i" :s="14"></mc> {{ q.l }}</button>
            <button class="btn sm blue" :disabled="!running" @click="broadcast"><mc n="bell" :s="14"></mc> Message all</button>
            <button class="btn sm gold" @click="backup"><mc n="map" :s="14"></mc> Backup now</button>
          </div>
        </div>
      </div>

      <div class="console" style="height:440px">
        <div class="console-bar"><span class="dots"><i></i><i></i><i></i></span><b class="small">Live console</b><span class="grow"></span><button class="btn sm ghost" style="color:#c7cbe6" @click="go('server', s.id, 'console')">Open full console</button></div>
        <div class="console-lines">
          <div v-for="l in lines" :key="l.n" class="ln" :class="'l'+l.l" v-html="colorize(l.s)"></div>
          <div v-if="!lines.length" style="color:#5d6390">The console is quiet... start the server!</div>
        </div>
        <div class="console-input"><span class="prompt">&gt;</span><input v-model="cmd" :disabled="!running" placeholder="Type a command (without /) and press Enter" @keydown.enter="send()"><button class="btn sm primary" :disabled="!running" @click="send()"><ico n="send"></ico></button></div>
      </div>
    </div>

    <div class="card mt16">
      <div class="card-title"><ico n="gamepad"></ico><h3>How do friends join?</h3><button class="btn sm ghost" @click="go('server', s.id, 'connect')">Connection settings <ico n="right"></ico></button></div>
      <div class="grid c3">
        <div class="row top"><div class="pixel" style="font-size:30px;color:var(--accent)">1</div><div>Open Minecraft <b>{{ s.mcVersion }}</b> {{ s.addons==='mods' ? '(with the same mods!)' : '' }} and click <b>Multiplayer</b>.</div></div>
        <div class="row top"><div class="pixel" style="font-size:30px;color:var(--accent)">2</div><div>Click <b>Add Server</b> and paste your server address (the green box at the top).</div></div>
        <div class="row top"><div class="pixel" style="font-size:30px;color:var(--accent)">3</div><div>Click <b>Done</b>, then join! On this PC you can always use <code>localhost</code>.</div></div>
      </div>
    </div>
  </div>`,
};
