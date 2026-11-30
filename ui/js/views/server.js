import { store, api, serverById, on } from "../api.js";
import { go, errToast, toast, sound, copy, confetti } from "../util.js";
import { confirmBox, promptBox } from "../components.js";
import { ICON_CHOICES, COLOR_CHOICES, pixelPng, resizeTo64 } from "../pixel.js";
import Overview from "./srv-overview.js";
import Console from "./srv-console.js";
import Players from "./srv-players.js";
import Settings from "./srv-settings.js";
import Rules from "./srv-rules.js";
import Worlds from "./srv-worlds.js";
import Addons from "./srv-addons.js";
import Files from "./srv-files.js";
import Connect from "./srv-connect.js";

const { computed, ref, watch, onMounted, onBeforeUnmount } = Vue;

export default {
  components: { Overview, Console, Players, Settings, Rules, Worlds, Addons, Files, Connect },
  setup() {
    const s = computed(() => serverById(store.route.id));
    const addresses = ref(null);
    const busy = ref(null);
    const menu = ref(false);
    const iconModal = ref(false);
    const tabs = computed(() => {
      const addonName = s.value?.addons === "plugins" ? "Plugins" : s.value?.addons === "mods" ? "Mods" : "Datapacks";
      return [
        { id: "overview", n: "Overview", i: "home" },
        { id: "console", n: "Console", i: "terminal" },
        { id: "players", n: "Players", i: "users", count: s.value?.players?.length || 0 },
        { id: "settings", n: "Settings", i: "sliders" },
        { id: "rules", n: "Game rules", i: "book" },
        { id: "worlds", n: "World & backups", i: "archive" },
        { id: "addons", n: addonName, i: "box" },
        { id: "files", n: "Files", i: "folder" },
        { id: "connect", n: "Connect", i: "globe" },
        { id: "quick", n: "Quick start", i: "rocket" },
      ];
    });

    async function loadAddresses() {
      if (!s.value) return;
      try { addresses.value = await api.get(`/api/servers/${s.value.id}/addresses`); } catch {}
    }
    watch(() => [s.value?.id, s.value?.networkMode, s.value?.playitAddress, s.value?.port, s.value?.status], loadAddresses, { immediate: true });
    const offs = [];
    onMounted(() => offs.push(on("dns", loadAddresses)));
    onBeforeUnmount(() => offs.forEach(o => o()));

    const mainAddress = computed(() => {
      const a = addresses.value;
      if (!a) return null;
      if (a.custom) return { label: "Your address", value: a.custom, kind: "custom" };
      if (a.mode === "playit" && a.playit) return { label: "Friends join with", value: a.playit, kind: "playit" };
      if (a.mode === "upnp" && a.publicAddress) return { label: "Friends join with", value: a.publicAddress, kind: "public" };
      if (a.lan?.length) return { label: "Same Wi-Fi", value: a.lan[0], kind: "lan" };
      return null;
    });

    async function power(action) {
      busy.value = action;
      sound.click();
      try {
        await api.post(`/api/servers/${s.value.id}/${action}`);
        if (action === "start" && store.route.tab === "overview") go("server", s.value.id, "console");
      } catch (e) { errToast(e, "Could not " + action + " the server"); }
      finally { busy.value = null; }
    }

    async function kill() {
      menu.value = false;
      if (!await confirmBox({ title: "Force close?", text: "This closes the server immediately <b>without saving</b>. Only use it if the server is frozen.", ok: "Force close", danger: true })) return;
      api.post(`/api/servers/${s.value.id}/kill`).catch(e => errToast(e));
    }

    async function rename() {
      const n = await promptBox({ title: "Rename server", value: s.value.name, ok: "Rename" });
      if (!n) return;
      try { await api.patch(`/api/servers/${s.value.id}/config`, { name: n }); toast("Renamed!", n); } catch (e) { errToast(e); }
    }

    async function remove() {
      menu.value = false;
      const r = await confirmBox({
        title: "Delete " + s.value.name + "?", danger: true, ok: "Delete",
        text: "The server is removed from the app.", check: "Also delete all its files and worlds (cannot be undone!)",
      });
      if (!r) return;
      try {
        await api.del(`/api/servers/${s.value.id}?files=${r.checked ? 1 : 0}`);
        toast("Server deleted", s.value?.name || "", "info", "trash");
        go("home");
      } catch (e) { errToast(e); }
    }

    async function setIcon(ic) {
      try {
        await api.patch(`/api/servers/${s.value.id}/config`, { icon: ic });
        const png = await pixelPng(ic, s.value.color);
        await api.post(`/api/servers/${s.value.id}/icon`, png);
        iconModal.value = false;
        sound.pop();
      } catch (e) { errToast(e); }
    }
    async function setColor(c) { try { await api.patch(`/api/servers/${s.value.id}/config`, { color: c }); } catch (e) { errToast(e); } }
    async function uploadIcon(ev) {
      const file = ev.target.files[0];
      if (!file) return;
      try {
        const png = await resizeTo64(file);
        await api.post(`/api/servers/${s.value.id}/icon`, png);
        iconModal.value = false;
        toast("Icon updated!", "It shows in the Minecraft server list too.");
      } catch (e) { errToast(e, "Could not use that image"); }
    }
    async function removeIcon() { try { await api.del(`/api/servers/${s.value.id}/icon`); } catch (e) { errToast(e); } }

    function openFolder() { menu.value = false; api.post(`/api/servers/${s.value.id}/open-folder`, {}).catch(e => errToast(e)); }
    async function rescan() {
      try { const r = await api.post(`/api/servers/${s.value.id}/rescan`); sound.success(); toast("Server checked", `${r.typeName} ${r.mcVersion} - ${r.folder}`); }
      catch (e) { errToast(e, "Scan failed"); }
    }

    return { store, s, tabs, go, power, busy, kill, rename, remove, menu, mainAddress, addresses, copy, iconModal, setIcon, setColor, uploadIcon, removeIcon, ICON_CHOICES, COLOR_CHOICES, openFolder, rescan };
  },
  template: `
  <div class="page" v-if="s">
    <div class="srv-head">
      <div class="srv-icon" @click="iconModal=true" title="Change icon">
        <server-icon :server="s" :size="70"></server-icon>
        <div class="edit"><ico n="edit"></ico></div>
      </div>
      <div class="srv-title">
        <h1><span class="ellipsis">{{ s.name }}</span><button class="btn ghost sm icon" title="Rename" @click="rename"><ico n="edit"></ico></button></h1>
        <div class="meta">
          <status-pill :s="s"></status-pill>
          <span class="badge blue">{{ s.typeName }} {{ s.mcVersion }}</span>
          <span class="badge" v-if="s.status==='running'"><ico n="users"></ico> {{ s.players.length }} / {{ s.maxPlayers }}</span>
          <span class="badge"><ico n="router"></ico> Port {{ s.port }}</span>
          <span class="badge gold" v-if="s.detached" title="The server kept running while the app was closed">Running in background</span>
        </div>
      </div>
      <div class="power">
        <template v-if="s.status==='stopped' || s.status==='crashed'">
          <button class="btn primary lg" :class="{busy: busy==='start'}" :disabled="s.installState!=='ready'" @click="power('start')"><ico n="play"></ico> Start</button>
        </template>
        <template v-else-if="s.status!=='installing'">
          <button class="btn lg" :disabled="s.status!=='running'" :class="{busy: busy==='restart'}" @click="power('restart')"><ico n="restart"></ico> Restart</button>
          <button class="btn danger lg" :disabled="s.status==='stopping'" :class="{busy: busy==='stop' || s.status==='stopping'}" @click="power('stop')"><ico n="stop"></ico> Stop</button>
        </template>
        <div style="position:relative">
          <button class="btn lg icon" @click="menu=!menu"><ico n="dots"></ico></button>
          <div v-if="menu" class="card tight" style="position:absolute;right:0;top:54px;z-index:20;width:220px;padding:6px" @mouseleave="menu=false">
            <button class="pc-only btn ghost" style="width:100%;justify-content:flex-start;border:0" @click="openFolder"><ico n="folder"></ico> Open server folder</button>
            <button class="btn ghost" style="width:100%;justify-content:flex-start;border:0" :disabled="!['running','starting','stopping'].includes(s.status)" @click="kill"><ico n="skull"></ico> Force close</button>
            <button class="btn ghost" style="width:100%;justify-content:flex-start;border:0;color:var(--red)" @click="remove"><ico n="trash"></ico> Delete server</button>
          </div>
        </div>
      </div>
    </div>

    <div class="addr-strip" v-if="s.installState==='ready'">
      <div class="addr-chip" v-if="mainAddress" style="border-color:var(--accent)">
        <span class="lbl">{{ mainAddress.label }}</span><b class="selectable">{{ mainAddress.value }}</b>
        <button class="btn sm primary" @click="copy(mainAddress.value, 'Address copied!')"><ico n="copy"></ico> Copy</button>
      </div>
      <div class="addr-chip" v-if="addresses"><span class="lbl">This PC</span><b>{{ addresses.thisPc }}</b><button class="btn sm ghost icon" @click="copy(addresses.thisPc)"><ico n="copy"></ico></button></div>
      <button class="btn ghost sm" style="height:40px" @click="go('server', s.id, 'connect')" v-if="!mainAddress || mainAddress.kind==='lan'"><ico n="globe"></ico> Let friends join from anywhere</button>
    </div>

    <div class="callout bad mb16" v-if="s.lastError && s.status!=='running'"><ico n="warning"></ico><div><b>Heads up:</b> {{ s.lastError }}</div></div>
    <div class="callout warn mb16" v-if="s.launchMissing && s.status!=='installing'"><ico n="warning"></ico>
      <div class="grow"><b>This server's start file wasn't found.</b> If the server is inside a sub folder, or you replaced its files, let the app look at the folder again.</div>
      <button class="btn sm gold" @click="rescan"><ico n="search"></ico> Scan folder again</button></div>
    <div class="callout bad mb16" v-if="s.installState==='failed'"><ico n="warning"></ico><div style="white-space:pre-wrap"><b>Install failed:</b> {{ s.installError }}</div></div>
    <div class="card mb16" v-if="s.status==='installing'">
      <div class="row"><spinner></spinner><div class="grow"><b>Installing...</b><div class="muted small">{{ s.install?.step }}</div></div><span class="pixel">{{ Math.round(s.install?.percent||0) }}%</span></div>
      <div class="progress striped mt12"><div :style="{width: (s.install?.percent||0)+'%'}"></div></div>
    </div>

    <div class="tabs">
      <button v-for="t in tabs" :key="t.id" :class="{on: store.route.tab===t.id}" @click="go('server', s.id, t.id)">
        <ico :n="t.i"></ico>{{ t.n }}<span class="count" v-if="t.count">{{ t.count }}</span>
      </button>
    </div>

    <overview v-if="store.route.tab==='overview'" :s="s"></overview>
    <console v-else-if="store.route.tab==='console'" :s="s"></console>
    <players v-else-if="store.route.tab==='players'" :s="s"></players>
    <settings v-else-if="store.route.tab==='settings'" :s="s"></settings>
    <rules v-else-if="store.route.tab==='rules'" :s="s"></rules>
    <worlds v-else-if="store.route.tab==='worlds'" :s="s"></worlds>
    <addons v-else-if="store.route.tab==='addons'" :s="s"></addons>
    <files v-else-if="store.route.tab==='files'" :s="s"></files>
    <connect v-else-if="store.route.tab==='connect'" :s="s"></connect>
    <quick-start-panel v-else-if="store.route.tab==='quick'" :s="s"></quick-start-panel>

    <modal v-if="iconModal" title="Server icon" icon="palette" @close="iconModal=false">
      <p class="muted mb12">Pick an icon. It's also shown next to your server in Minecraft's multiplayer list.</p>
      <div class="icon-pick"><button v-for="ic in ICON_CHOICES" :key="ic" :class="{on: s.icon===ic && !s.hasServerIcon}" @click="setIcon(ic)"><pix-art :n="ic" :size="36"></pix-art></button></div>
      <div class="label mt16 mb8">Color</div>
      <div class="color-pick"><button v-for="c in COLOR_CHOICES" :key="c" :class="{on: s.color===c}" :style="{background:c}" @click="setColor(c)"></button></div>
      <div class="divider"></div>
      <div class="row">
        <label class="btn"><ico n="upload"></ico> Upload my own image<input type="file" accept="image/*" hidden @change="uploadIcon"></label>
        <button class="btn ghost" v-if="s.hasServerIcon" @click="removeIcon">Remove picture</button>
      </div>
    </modal>
  </div>
  <div class="page" v-else><empty-state art="skull" title="Server not found" text="It may have been deleted."><button class="btn primary" @click="go('home')">Back home</button></empty-state></div>`,
};
