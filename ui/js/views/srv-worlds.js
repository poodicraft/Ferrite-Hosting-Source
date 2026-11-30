import { api, on } from "../api.js";
import { errToast, toast, sound, fmtBytes, ago, copy, go } from "../util.js";
import { confirmBox, promptBox } from "../components.js";

const { ref, onMounted, onBeforeUnmount } = Vue;

export default {
  props: { s: Object },
  setup(props) {
    const world = ref(null);
    const backups = ref(null);
    const busy = ref(false);
    async function load() {
      try {
        const [w, b] = await Promise.all([api.get(`/api/servers/${props.s.id}/world`), api.get(`/api/servers/${props.s.id}/backups`)]);
        world.value = w; backups.value = b;
      } catch (e) { errToast(e); }
    }
    const offs = [];
    onMounted(() => { load(); offs.push(on("backup", d => { if (d.id === props.s.id && d.state !== "start") load(); })); });
    onBeforeUnmount(() => offs.forEach(o => o()));

    async function backupNow() {
      const label = await promptBox({ title: "Make a backup", label: "Name (optional)", placeholder: "before-the-big-build", ok: "Back up" });
      if (label === null) return;
      busy.value = true;
      try { const r = await api.post(`/api/servers/${props.s.id}/backups`, { label }); sound.success(); toast("Backup saved!", r.name, "success", "archive"); load(); }
      catch (e) { errToast(e, "Backup failed"); }
      finally { busy.value = false; }
    }
    async function restore(b) {
      if (props.s.status !== "stopped" && props.s.status !== "crashed") { errToast(new Error("Stop the server first."), "Can't restore now"); return; }
      if (!await confirmBox({ title: "Restore this backup?", text: `The current world will be <b>replaced</b> by the backup from <b>${new Date(b.created).toLocaleString()}</b>.`, ok: "Restore", danger: true })) return;
      busy.value = true;
      try { await api.post(`/api/servers/${props.s.id}/backups/restore`, { name: b.name }); sound.success(); toast("World restored!", b.name); load(); }
      catch (e) { errToast(e, "Restore failed"); }
      finally { busy.value = false; }
    }
    async function del(b) {
      if (!await confirmBox({ title: "Delete backup?", text: b.name, ok: "Delete", danger: true })) return;
      try { await api.post(`/api/servers/${props.s.id}/backups/delete`, { name: b.name }); load(); } catch (e) { errToast(e); }
    }
    function reveal(b) { api.post(`/api/servers/${props.s.id}/backups/reveal`, { name: b?.name }).catch(e => errToast(e)); }
    async function reset() {
      if (props.s.status !== "stopped" && props.s.status !== "crashed") { errToast(new Error("Stop the server first."), "Can't reset now"); return; }
      const seed = await promptBox({ title: "Start a brand new world?", text: "The current world is deleted (a backup is made first). Enter a seed for the new world, or leave it empty for a random one.", label: "Seed (optional)", ok: "Create new world" });
      if (seed === null) return;
      busy.value = true;
      try { await api.post(`/api/servers/${props.s.id}/world/reset`, { seed, backup: true }); sound.success(); toast("Fresh world ready!", "It will be generated when you start the server."); load(); }
      catch (e) { errToast(e, "Reset failed"); }
      finally { busy.value = false; }
    }
    async function switchWorld(name) {
      try { await api.put(`/api/servers/${props.s.id}/properties`, { values: { "level-name": name } }); toast("World switched", "The server will load " + name + " next time it starts."); load(); }
      catch (e) { errToast(e); }
    }
    async function addWorld(kind) {
      try {
        const r = kind === "zip" ? await api.post("/api/app/pick-file", { title: "Pick a world/map .zip", filter: "Zip files|*.zip" })
                                 : await api.post("/api/app/pick-folder", { title: "Pick a world/map folder (the one with level.dat)" });
        if (!r.path) return;
        const main = await confirmBox({ title: "Add this world", text: "Should it become the <b>main world</b> players spawn in? (Choose No to just add it, e.g. for minigame or Multiverse maps.)", ok: "Yes, main world", cancel: "No, just add it" });
        busy.value = true;
        const res = await api.post(`/api/servers/${props.s.id}/world/add`, { path: r.path, main: !!main });
        sound.success(); toast("World added!", res.name + (main ? " is now the main world" : ""));
        load();
      } catch (e) { errToast(e, "Could not add the world"); }
      finally { busy.value = false; }
    }
    const dayTime = t => { const h = Math.floor(((t % 24000) / 1000 + 6) % 24); return `${String(h).padStart(2, "0")}:00 ${h >= 6 && h < 18 ? "(day)" : "(night)"}`; };
    return { world, backups, busy, backupNow, restore, del, reveal, reset, switchWorld, addWorld, fmtBytes, ago, copy, go, dayTime };
  },
  template: `
  <div class="grid c2" style="align-items:start">
    <div class="col gap16">
      <div class="card">
        <div class="card-title"><ico n="world"></ico><h3>World</h3></div>
        <div v-if="world && !world.info.exists" class="muted">No world yet - it's created the first time the server starts.</div>
        <table class="table small" v-else-if="world">
          <tr><td class="muted">Folder</td><td><b>{{ world.levelName }}</b></td></tr>
          <tr><td class="muted">Made with</td><td>Minecraft {{ world.info.version }}</td></tr>
          <tr><td class="muted">Seed</td><td><span class="mono selectable">{{ world.info.seed }}</span> <button class="btn sm ghost icon" @click="copy(world.info.seed, 'Seed copied')"><ico n="copy"></ico></button></td></tr>
          <tr v-if="world.info.spawn"><td class="muted">World spawn</td><td class="mono">{{ world.info.spawn.x }}, {{ world.info.spawn.y }}, {{ world.info.spawn.z }}</td></tr>
          <tr><td class="muted">Time of day</td><td>{{ dayTime(world.info.dayTime) }} · day {{ Math.floor(world.info.dayTime/24000)+1 }}</td></tr>
          <tr><td class="muted">Weather</td><td><mc :n="world.info.thundering ? 'trident' : world.info.raining ? 'water_bucket' : 'sunflower'"></mc> {{ world.info.thundering ? 'Thunderstorm' : world.info.raining ? 'Rain' : 'Clear' }}</td></tr>
          <tr v-if="world.info.hardcore"><td class="muted">Mode</td><td><mc n="heart_hardcore"></mc> Hardcore</td></tr>
          <tr v-for="f in world.folders" :key="f.name"><td class="muted">Size ({{ f.name }})</td><td>{{ fmtBytes(f.size) }}</td></tr>
        </table>
        <div class="row mt16 wrap"><span class="label grow">Add a world / map</span>
          <button class="pc-only btn sm" :class="{busy}" @click="addWorld('folder')"><ico n="folder"></ico> From folder</button>
          <button class="pc-only btn sm" :class="{busy}" @click="addWorld('zip')"><ico n="archive"></ico> From .zip</button></div>
        <div v-if="world?.otherWorlds?.length" class="mt16">
          <div class="label mb8">Other worlds in this server</div>
          <div class="row wrap"><button class="btn sm" v-for="w in world.otherWorlds" :key="w" @click="switchWorld(w)"><mc n="grass_block" :s="16"></mc> Use {{ w }}</button></div>
        </div>
      </div>
      <div class="card" style="border-color:rgba(255,93,93,.35)">
        <div class="card-title"><ico n="warning"></ico><h3>New world</h3></div>
        <p class="muted small mb12">Want a fresh start? This deletes the current world (after backing it up) and a new one is generated on the next start.</p>
        <button class="btn danger" :class="{busy}" @click="reset"><ico n="refresh"></ico> Create a new world</button>
      </div>
    </div>

    <div class="card">
      <div class="card-title"><ico n="archive"></ico><h3>Backups</h3>
        <button class="pc-only btn sm ghost" @click="reveal()"><ico n="folder"></ico></button>
        <button class="btn sm primary" :class="{busy}" @click="backupNow"><ico n="plus"></ico> Backup now</button></div>
      <p class="hint mb12">Backups are zip files of your world. You can make them while the server runs. <button class="linkbtn" @click="go('server', s.id, 'settings')">Automatic backups: {{ backups?.autoHours ? 'every ' + backups.autoHours + 'h' : 'off' }}</button></p>
      <div v-if="backups && !backups.items.length" class="muted center small" style="padding:20px">No backups yet.</div>
      <div class="col gap6" v-else-if="backups">
        <div v-for="b in backups.items" :key="b.name" class="row" style="padding:8px 10px;border-radius:10px;background:rgba(0,0,0,.15)">
          <mc n="map" :s="22"></mc>
          <div class="grow" style="min-width:0"><div class="bold small ellipsis">{{ b.name }}</div><div class="tiny muted">{{ new Date(b.created).toLocaleString() }} · {{ fmtBytes(b.size) }}</div></div>
          <button class="btn sm" @click="restore(b)">Restore</button>
          <button class="pc-only btn sm ghost icon" title="Show file" @click="reveal(b)"><ico n="folder"></ico></button>
          <button class="btn sm ghost icon" title="Delete" @click="del(b)"><ico n="trash"></ico></button>
        </div>
      </div>
    </div>
  </div>`,
};
