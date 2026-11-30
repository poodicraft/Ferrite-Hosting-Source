import { api, store } from "../api.js";
import { errToast, toast, sound, fmtBytes, fmtNum, debounce, go } from "../util.js";
import { FeaturedGrid, FeaturedPage, FEATURED_IDS, featuredFor } from "./featured.js";
import { confirmBox } from "../components.js";

const { ref, computed, onMounted, watch } = Vue;

export default {
  props: { s: Object },
  components: { FeaturedGrid, FeaturedPage },
  setup(props) {
    // the tab lives in the address (#/server/id/addons/featured, .../addons/<featured add-on>), so pages can link to it
    const sub = computed(() => store.route.sub || "installed");
    const page = computed(() => FEATURED_IDS.has(sub.value) ? sub.value : null);
    const hasFeatured = computed(() => props.s.addons === "plugins" || props.s.addons === "mods");
    const tab = computed(() => page.value && hasFeatured.value ? "featured" : ["browse", "featured"].includes(sub.value) && (sub.value !== "featured" || hasFeatured.value) ? sub.value : "installed");
    const setTab = t => go("server", props.s.id, "addons", t === "installed" ? null : t);
    const data = ref(null);
    const over = ref(false);
    const q = ref("");
    const results = ref(null);
    const searching = ref(false);
    const installing = ref({});
    const kindName = computed(() => props.s.addons === "plugins" ? "plugins" : props.s.addons === "mods" ? "mods" : "datapacks");
    const Kind = computed(() => kindName.value[0].toUpperCase() + kindName.value.slice(1));

    async function load() { try { data.value = await api.get(`/api/servers/${props.s.id}/addons`); } catch (e) { errToast(e); } }
    onMounted(load);

    async function upload(files) {
      files = [...files].filter(f => /\.(jar|zip)$/i.test(f.name));
      if (!files.length) { errToast(new Error("Drop .jar (or .zip for datapacks) files."), "Wrong file type"); return; }
      try { const r = await api.upload(`/api/servers/${props.s.id}/addons/upload`, files); sound.success(); toast(`Added ${r.saved} file(s)`, "Restart the server to load them."); load(); }
      catch (e) { errToast(e, "Upload failed"); }
    }
    function onDrop(e) { over.value = false; upload(e.dataTransfer.files); }
    async function toggle(a) { try { await api.post(`/api/servers/${props.s.id}/addons/toggle`, { file: a.file }); sound.click(); load(); } catch (e) { errToast(e); } }
    async function del(a) {
      if (!await confirmBox({ title: "Delete " + a.name + "?", text: a.file, ok: "Delete", danger: true })) return;
      try { await api.post(`/api/servers/${props.s.id}/addons/delete`, { file: a.file }); load(); } catch (e) { errToast(e); }
    }
    function openFolder() {
      const rel = props.s.addons === "plugins" ? "plugins" : props.s.addons === "mods" ? "mods" : "";
      api.post(`/api/servers/${props.s.id}/open-folder`, { path: rel || null }).catch(e => errToast(e));
    }
    async function search() {
      searching.value = true;
      try { results.value = await api.get(`/api/servers/${props.s.id}/addons/search?q=${encodeURIComponent(q.value)}`); }
      catch (e) { results.value = { hits: [], error: e.message }; }
      finally { searching.value = false; }
    }
    const searchLater = debounce(search, 450);
    watch(q, searchLater);
    watch(tab, t => { if (t === "browse" && !results.value) search(); }, { immediate: true });
    async function install(h) {
      installing.value[h.id] = true;
      try {
        const r = await api.post(`/api/servers/${props.s.id}/addons/install`, { projectId: h.id });
        sound.success();
        toast("Installed " + h.title, r.installed.length > 1 ? `Plus ${r.installed.length - 1} required file(s). Restart the server to load.` : "Restart the server to load it.");
        installing.value[h.id] = "done";
        load();
      } catch (e) { installing.value[h.id] = false; errToast(e, "Install failed"); }
    }
    const installedNames = computed(() => new Set((data.value?.items || []).map(i => (i.file || "").toLowerCase())));
    return { tab, page, setTab, hasFeatured, featuredFor, load, data, over, onDrop, upload, toggle, del, openFolder, q, results, searching, install, installing, kindName, Kind, fmtBytes, fmtNum, api, installedNames };
  },
  template: `
  <div class="col gap16">
    <div class="row">
      <div class="seg wrap"><button :class="{on: tab==='installed'}" @click="setTab('installed')"><mc n="barrel" :s="16"></mc> Installed ({{ data?.items?.length || 0 }})</button><button v-if="hasFeatured" :class="{on: tab==='featured'}" @click="setTab('featured')"><mc n="nether_star" :s="16"></mc> Featured</button><button :class="{on: tab==='browse'}" @click="setTab('browse')"><mc n="logo:modrinth" :s="16"></mc> Find new {{ kindName }}</button></div>
      <span class="grow"></span>
      <button class="pc-only btn sm ghost" @click="openFolder"><ico n="folder"></ico> Open folder</button>
    </div>
    <div class="callout" v-if="s.status==='running' && tab!=='featured'"><ico n="info"></ico><div>Changes to {{ kindName }} apply after a <b>restart</b>.</div></div>
    <div class="callout warn" v-if="s.type==='vanilla' && tab==='installed'"><ico n="info"></ico><div>Vanilla servers can't use plugins or mods, but they <b>can</b> use datapacks! Want plugins? Create a Paper server. Want mods? Use Fabric, Forge or NeoForge.</div></div>

    <template v-if="tab==='installed'">
      <label class="dropzone" :class="{over}" @dragover.prevent="over=true" @dragleave="over=false" @drop.prevent="onDrop">
        <mc n="hopper" :s="34"></mc>
        <div><b>Drop {{ kindName }} here</b> or click to choose files</div>
        <div class="tiny">{{ kindName==='datapacks' ? '.zip files' : '.jar files' }} · Make sure they are made for {{ s.typeName }} {{ s.mcVersion }}</div>
        <input type="file" multiple hidden :accept="kindName==='datapacks' ? '.zip' : '.jar'" @change="upload($event.target.files); $event.target.value=''">
      </label>
      <div class="col gap6">
        <div v-for="a in data?.items || []" :key="a.file" class="addon" :class="{off: !a.enabled}">
          <div class="aicon"><img v-if="a.hasIcon" :src="api.u('/api/servers/' + s.id + '/addons/icon?file=' + encodeURIComponent(a.file))"><mc v-else :n="kindName==='plugins' ? 'paper' : kindName==='mods' ? 'iron_pickaxe' : 'writable_book'" :s="24"></mc></div>
          <div class="grow" style="min-width:0">
            <div class="row gap6"><span class="an ellipsis">{{ a.name }}</span><span class="badge" v-if="a.version">{{ a.version }}</span><span class="badge red" v-if="!a.enabled">Disabled</span></div>
            <div class="ad" v-if="a.description">{{ a.description }}</div>
            <div class="tiny faint">{{ a.file }} · {{ fmtBytes(a.size) }}<span v-if="a.authors"> · by {{ a.authors }}</span></div>
          </div>
          <button v-if="hasFeatured && featuredFor(a)" class="btn sm" @click="setTab(featuredFor(a).id)" title="Settings and tools for this add-on"><ico n="sliders"></ico> Set up</button>
          <toggle :model-value="a.enabled" @change="toggle(a)" v-if="a.size"></toggle>
          <button class="btn sm ghost icon" title="Delete" @click="del(a)"><ico n="trash"></ico></button>
        </div>
        <div v-if="data && !data.items.length" class="muted center" style="padding:20px">No {{ kindName }} installed yet. Drop some above or find new ones!</div>
      </div>
    </template>

    <featured-page v-else-if="tab==='featured' && page" :s="s" :fid="page" :items="data?.items" @changed="load"></featured-page>
    <featured-grid v-else-if="tab==='featured'" :s="s" :items="data?.items" @changed="load"></featured-grid>

    <template v-else>
      <div class="input-icon"><ico n="search"></ico><input class="input" v-model="q" :placeholder="'Search ' + kindName + ' on Modrinth (e.g. ' + (kindName==='plugins' ? 'EssentialsX, LuckPerms, WorldEdit' : kindName==='mods' ? 'Lithium, JEI, Create' : 'Vanilla Tweaks') + ')'"></div>
      <div class="tiny muted">Showing {{ kindName }} that work with {{ s.typeName }} {{ s.mcVersion }}, from <b>Modrinth</b> (free & open). Needs internet.</div>
      <div v-if="searching && !results" class="center" style="padding:30px"><spinner></spinner></div>
      <div class="callout bad" v-if="results?.error"><ico n="wifi"></ico><div>{{ results.error }}</div></div>
      <div class="modrinth-grid">
        <div v-for="h in results?.hits || []" :key="h.id" class="addon" style="align-items:flex-start">
          <div class="aicon"><img v-if="h.icon" :src="h.icon" referrerpolicy="no-referrer"><mc v-else :n="kindName==='plugins' ? 'paper' : kindName==='mods' ? 'iron_pickaxe' : 'writable_book'" :s="24"></mc></div>
          <div class="grow" style="min-width:0">
            <div class="an">{{ h.title }}</div>
            <div class="tiny faint">by {{ h.author }} · <ico n="download"></ico> {{ fmtNum(h.downloads) }}</div>
            <div class="ad mt4">{{ h.description }}</div>
          </div>
          <button class="btn sm" :class="installing[h.id]==='done' ? '' : 'primary'" :disabled="installing[h.id]==='done'" @click="install(h)">
            <span v-if="installing[h.id]===true" class="spinner sm"><span class="cube"><i></i><i></i><i></i><i></i><i></i><i></i></span></span>
            <template v-else-if="installing[h.id]==='done'"><ico n="check"></ico> Added</template><template v-else><ico n="download"></ico> Add</template>
          </button>
        </div>
      </div>
      <div v-if="results && !results.hits.length && !results.error" class="muted center">Nothing found.</div>
    </template>
  </div>`,
};
