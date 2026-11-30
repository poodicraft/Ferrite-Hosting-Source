import { store, api } from "../api.js";
import { errToast, toast, sound, motdHtml, colorize } from "../util.js";
import { confirmBox } from "../components.js";
import { PROPS, PROP_GROUPS, HIDDEN_PROPS, MOTD_COLORS } from "../data.js";

const { ref, reactive, computed, onMounted, watch, nextTick } = Vue;

export default {
  props: { s: Object },
  setup(props) {
    const values = ref({});
    const original = ref({});
    const details = ref(null);
    const q = ref("");
    const saving = ref(false);
    const cfg = reactive({ memoryGb: 2, javaMode: "auto", javaPath: "", jvmArgs: "", optimizedFlags: true, autoRestart: true, autoStart: false, autoBackupHours: 0, keepBackups: 5 });
    const cfgDirty = ref(false);
    const showArgs = ref(false);
    const motdInput = ref(null);
    const sysGb = computed(() => Math.max(2, Math.floor((store.info?.system?.ramMb || 8192) / 1024)));

    async function load() {
      try {
        const [p, d] = await Promise.all([api.get(`/api/servers/${props.s.id}/properties`), api.get(`/api/servers/${props.s.id}`)]);
        if (p.values.motd != null) p.values.motd = p.values.motd.replace(/\n/g, "\\n");
        values.value = { ...p.values };
        original.value = { ...p.values };
        details.value = d;
        const c = d.config;
        Object.assign(cfg, {
          memoryGb: Math.round(c.memoryMb / 512) / 2, javaMode: c.javaPath ? "custom" : "auto", javaPath: c.javaPath || "", jvmArgs: c.jvmArgs || "",
          optimizedFlags: c.optimizedFlags, autoRestart: c.autoRestart, autoStart: c.autoStart, autoBackupHours: c.autoBackupHours, keepBackups: c.keepBackups,
        });
        await nextTick();
        cfgDirty.value = false;
      } catch (e) { errToast(e); }
    }
    onMounted(load);
    watch(cfg, () => cfgDirty.value = true, { deep: true });

    const changed = computed(() => Object.keys(values.value).filter(k => values.value[k] !== original.value[k]));
    const grouped = computed(() => {
      const f = q.value.trim().toLowerCase();
      const res = PROP_GROUPS.map(g => ({ ...g, items: [] }));
      const other = { id: "other", name: "Other settings", em: "paper", items: [] };
      const keys = new Set([...Object.keys(values.value)]);
      for (const k of keys) {
        if (HIDDEN_PROPS.has(k) || k.startsWith("management-server-") && k !== "management-server-enabled") continue;
        if (k === "motd") continue;
        const meta = PROPS[k];
        const label = meta?.n || k;
        if (f && !(k.includes(f) || label.toLowerCase().includes(f) || (meta?.d || "").toLowerCase().includes(f))) continue;
        const item = { k, meta: meta || { t: guessType(values.value[k]), n: k, d: "" } };
        const grp = meta ? res.find(g => g.id === meta.g) : other;
        (grp || other).items.push(item);
      }
      res.forEach(g => g.items.sort((a, b) => Object.keys(PROPS).indexOf(a.k) - Object.keys(PROPS).indexOf(b.k)));
      return [...res, other].filter(g => g.items.length);
    });
    function guessType(v) { return v === "true" || v === "false" ? "bool" : /^-?\d+$/.test(v || "") ? "int" : "text"; }

    async function save() {
      saving.value = true;
      try {
        const vals = {};
        for (const k of changed.value) vals[k] = k === "motd" ? values.value[k].replace(/\\n/g, "\n") : values.value[k];
        const r = await api.put(`/api/servers/${props.s.id}/properties`, { values: vals });
        original.value = { ...values.value };
        sound.success();
        toast("Settings saved!", r.restartNeeded ? "Restart the server to apply them." : "They apply next time the server starts.");
      } catch (e) { errToast(e, "Could not save"); }
      finally { saving.value = false; }
    }
    function reset() { values.value = { ...original.value }; }

    async function saveCfg() {
      try {
        await api.patch(`/api/servers/${props.s.id}/config`, {
          memoryMb: Math.round(cfg.memoryGb * 1024), javaPath: cfg.javaMode === "custom" ? cfg.javaPath : "", jvmArgs: cfg.jvmArgs,
          optimizedFlags: cfg.optimizedFlags, autoRestart: cfg.autoRestart, autoStart: cfg.autoStart, autoBackupHours: cfg.autoBackupHours, keepBackups: cfg.keepBackups,
        });
        cfgDirty.value = false;
        sound.success();
        toast("Saved!", props.s.status === "running" ? "Restart the server to use the new memory/Java settings." : "");
        load();
      } catch (e) { errToast(e, "Could not save"); }
    }
    async function pickJava() {
      try {
        const r = await api.post("/api/app/pick-file", { title: "Choose java.exe", filter: "Java|java.exe;javaw.exe|All files|*.*" });
        if (r.path) { cfg.javaPath = r.path; cfg.javaMode = "custom"; }
      } catch (e) { errToast(e); }
    }
    function insertColor(code) {
      const el = motdInput.value;
      const v = values.value.motd || "";
      const pos = el ? el.selectionStart : v.length;
      values.value.motd = v.slice(0, pos) + "§" + code + v.slice(pos);
      setTimeout(() => { el?.focus(); el?.setSelectionRange(pos + 2, pos + 2); }, 0);
    }
    async function acceptEula() {
      if (!await confirmBox({ title: "Minecraft EULA", text: 'Do you agree to the <a href="https://aka.ms/MinecraftEULA" target="_blank">Minecraft EULA</a>?', ok: "I agree" })) return;
      try { await api.post(`/api/servers/${props.s.id}/eula`); load(); } catch (e) { errToast(e); }
    }

    return { values, original, details, q, grouped, changed, save, reset, saving, cfg, cfgDirty, saveCfg, pickJava, showArgs, sysGb, motdHtml, MOTD_COLORS, insertColor, motdInput, acceptEula, colorize, store };
  },
  template: `
  <div class="col gap16">
    <div class="callout warn" v-if="details && !details.eula"><ico n="warning"></ico><div class="grow">The Minecraft EULA hasn't been accepted for this server, so it can't start.</div><button class="btn sm gold" @click="acceptEula">Accept EULA</button></div>

    <div class="grid c2" style="align-items:start">
      <div class="card">
        <div class="card-title"><ico n="cpu"></ico><h3>Performance & Java</h3></div>
        <div class="col gap16">
          <div class="field"><label>Memory (RAM): <span class="pixel" style="color:var(--accent);font-size:17px">{{ cfg.memoryGb }} GB</span></label>
            <range-slider v-model="cfg.memoryGb" :min="1" :max="Math.max(2, sysGb - 1)" :step="0.5"></range-slider>
            <div class="hint">Your PC has {{ sysGb }} GB in total. Leave some for Windows and Minecraft itself.</div></div>
          <div class="field"><label>Java</label>
            <div class="seg"><button :class="{on: cfg.javaMode==='auto'}" @click="cfg.javaMode='auto'">Automatic (recommended)</button><button :class="{on: cfg.javaMode==='custom'}" @click="cfg.javaMode='custom'">Custom java.exe</button></div>
            <div class="input-group mt8" v-if="cfg.javaMode==='custom'"><input class="input sm" v-model="cfg.javaPath" placeholder="C:\\Program Files\\Java\\...\\bin\\java.exe"><button class="pc-only btn sm" @click="pickJava">Browse</button></div>
            <div class="hint" v-else>Uses Java {{ details?.config.javaVersion || '' }} (built in or downloaded automatically).</div></div>
          <label class="row"><toggle v-model="cfg.optimizedFlags"></toggle><div><b>Optimized Java flags</b><div class="hint">Smoother performance with fewer lag spikes (Aikar's flags).</div></div></label>
          <div class="field"><label>Extra Java arguments <span class="faint">(advanced)</span></label><input class="input sm mono" v-model="cfg.jvmArgs" placeholder="-Dsomething=true"></div>
        </div>
      </div>
      <div class="card">
        <div class="card-title"><ico n="shield"></ico><h3>Automation</h3></div>
        <div class="col gap16">
          <label class="row"><toggle v-model="cfg.autoRestart"></toggle><div><b>Restart after a crash</b><div class="hint">If the server crashes it starts again automatically (up to 3 times in 10 minutes).</div></div></label>
          <label class="row"><toggle v-model="cfg.autoStart"></toggle><div><b>Start when the app opens</b><div class="hint">Great for an always-on server.</div></div></label>
          <div class="field"><label>Automatic backups</label>
            <div class="row"><select class="select sm" v-model.number="cfg.autoBackupHours" style="width:200px"><option :value="0">Off</option><option :value="1">Every hour</option><option :value="3">Every 3 hours</option><option :value="6">Every 6 hours</option><option :value="12">Every 12 hours</option><option :value="24">Every day</option></select>
            <span class="label">Keep</span><input class="input sm" type="number" min="1" max="100" v-model.number="cfg.keepBackups" style="width:80px"><span class="small muted">backups</span></div>
            <div class="hint">Backups are only made while the server is running.</div></div>
          <button class="linkbtn small" style="align-self:flex-start" @click="showArgs=!showArgs">{{ showArgs ? 'Hide' : 'Show' }} the start command</button>
          <pre v-if="showArgs && details" class="mono tiny" style="white-space:pre-wrap;background:rgba(0,0,0,.25);padding:10px;border-radius:10px;max-height:160px;overflow:auto">java {{ details.args.join(' ') }}</pre>
        </div>
        <div class="row mt16" v-if="cfgDirty"><span class="grow small warn">Unsaved changes</span><button class="btn primary" @click="saveCfg"><ico n="save"></ico> Save</button></div>
      </div>
    </div>

    <div class="card" v-if="values.motd !== undefined || true">
      <div class="card-title"><ico n="message"></ico><h3>Server message (MOTD)</h3></div>
      <div class="motd-preview">
        <server-icon :server="s" :size="48"></server-icon>
        <div class="grow"><div class="row"><span class="n grow">{{ s.name }}</span><span style="color:#aaa">{{ s.players.length }}/{{ values['max-players'] || s.maxPlayers }} <ico n="wifi"></ico></span></div><div v-html="motdHtml(values.motd || 'A Minecraft Server')"></div></div>
      </div>
      <div class="row mt12 gap4" style="flex-wrap:wrap">
        <button v-for="c in MOTD_COLORS" :key="c[0]" class="btn sm icon" :title="c[2]" :style="{background: c[1], boxShadow: '0 3px 0 rgba(0,0,0,.4)'}" @click="insertColor(c[0])"></button>
        <button class="btn sm" title="Bold" @click="insertColor('l')"><b>B</b></button>
        <button class="btn sm" title="Italic" @click="insertColor('o')"><i>I</i></button>
        <button class="btn sm" title="Underline" @click="insertColor('n')"><u>U</u></button>
        <button class="btn sm" title="Reset formatting" @click="insertColor('r')">Reset</button>
      </div>
      <input ref="motdInput" class="input mono mt8" v-model="values.motd" placeholder="A Minecraft Server">
      <div class="hint mt4">Tip: use <code>\\n</code> for a second line.</div>
    </div>

    <div class="row">
      <div class="input-icon grow" style="max-width:380px"><ico n="search"></ico><input class="input" v-model="q" placeholder="Search settings (e.g. pvp, spawn, view distance)"></div>
      <span class="grow"></span>
      <span class="small muted">{{ Object.keys(values).length }} settings in server.properties</span>
    </div>
    <div class="callout" v-if="!Object.keys(values).length"><ico n="info"></ico><div>Start the server once and Minecraft will fill in the rest of its settings here.</div></div>

    <div class="card prop-group" v-for="g in grouped" :key="g.id">
      <div class="card-title"><mc :n="g.em" :s="20"></mc><h3>{{ g.name }}</h3></div>
      <div class="prop" v-for="it in g.items" :key="it.k" :class="{changed: values[it.k] !== original[it.k]}">
        <div><div class="pk">{{ it.meta.n }}<code>{{ it.k }}</code></div><div class="pd" v-if="it.meta.d">{{ it.meta.d }}</div></div>
        <div class="row" style="justify-content:flex-end">
          <toggle v-if="it.meta.t==='bool'" :model-value="values[it.k]==='true'" @update:model-value="v => values[it.k] = v ? 'true' : 'false'"></toggle>
          <select v-else-if="it.meta.t==='enum'" class="select sm" v-model="values[it.k]">
            <option v-for="o in (it.meta.o.includes(values[it.k]) || !values[it.k] ? it.meta.o : [values[it.k], ...it.meta.o])" :key="o" :value="o">{{ o.replace('minecraft:','') }}</option>
          </select>
          <input v-else-if="it.meta.t==='int'" class="input sm" type="number" :min="it.meta.min" :max="it.meta.max" v-model="values[it.k]" style="max-width:160px">
          <input v-else class="input sm" v-model="values[it.k]">
        </div>
      </div>
    </div>

    <div class="save-bar" v-if="changed.length">
      <ico n="save"></ico><b class="grow">{{ changed.length }} unsaved change{{ changed.length > 1 ? 's' : '' }}</b>
      <span class="small muted" v-if="s.status==='running'">Restart needed after saving</span>
      <button class="btn ghost" @click="reset">Undo</button>
      <button class="btn primary" :class="{busy: saving}" @click="save"><ico n="check"></ico> Save settings</button>
    </div>
  </div>`,
};
