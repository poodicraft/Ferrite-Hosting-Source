import { api } from "../api.js";
import { errToast, toast, sound } from "../util.js";
import { ruleInfo, RULE_CATS } from "../data.js";

const { ref, computed, onMounted, watch } = Vue;

export default {
  props: { s: Object },
  setup(props) {
    const data = ref(null);
    const loading = ref(false);
    const q = ref("");
    const cat = ref("all");
    async function load() {
      loading.value = true;
      try { data.value = await api.get(`/api/servers/${props.s.id}/gamerules`); }
      catch (e) { errToast(e, "Could not load game rules"); }
      finally { loading.value = false; }
    }
    onMounted(load);
    watch(() => props.s.rconReady, (v, old) => { if (v !== old) load(); });

    const rules = computed(() => {
      const f = q.value.toLowerCase();
      return (data.value?.rules || []).map(r => ({ ...r, info: ruleInfo(r.id) }))
        .filter(r => cat.value === "all" || r.info.c === cat.value)
        .filter(r => !f || r.id.toLowerCase().includes(f) || r.info.n.toLowerCase().includes(f) || r.info.d.toLowerCase().includes(f))
        .sort((a, b) => a.info.n.localeCompare(b.info.n));
    });
    async function set(r, value) {
      const old = r.value;
      const item = data.value.rules.find(x => x.id === r.id);
      item.value = String(value);
      try {
        await api.put(`/api/servers/${props.s.id}/gamerules`, { id: r.id, value: String(value) });
        sound.pop();
        toast(r.info.n, `Set to ${value}` + (data.value.source === "file" ? " (applies when the server starts)" : ""), "success", "check", 2500);
      } catch (e) { item.value = old; errToast(e, "Could not change the rule"); }
    }
    return { data, loading, q, cat, rules, set, load, RULE_CATS };
  },
  template: `
  <div class="col gap16">
    <div class="callout good" v-if="data?.source==='live'"><ico n="zap"></ico><div>The server is running - changes apply <b>instantly</b>.</div></div>
    <div class="callout" v-else-if="data?.source==='file'"><ico n="save"></ico><div>The server is stopped - changes are saved into the world and apply next time it starts.</div></div>
    <div class="callout warn" v-else-if="data?.source==='none'"><ico n="info"></ico><div>The world hasn't been created yet. <b>Start the server once</b>, then you can change game rules here.</div></div>
    <div class="row wrap">
      <div class="input-icon" style="width:280px"><ico n="search"></ico><input class="input sm" v-model="q" placeholder="Search rules (keep inventory, mobs...)"></div>
      <div class="seg"><button :class="{on: cat==='all'}" @click="cat='all'">All</button><button v-for="c in RULE_CATS" :key="c.id" :class="{on: cat===c.id}" @click="cat=c.id">{{ c.name }}</button></div>
      <span class="grow"></span>
      <button class="btn sm ghost" @click="load"><ico n="refresh"></ico> Refresh</button>
    </div>
    <div v-if="loading && !data" class="center" style="padding:40px"><spinner></spinner></div>
    <div class="rule-grid">
      <div class="rule" v-for="r in rules" :key="r.id">
        <span class="em"><mc :n="r.info.em" :s="22"></mc></span>
        <div class="grow"><div class="rn">{{ r.info.n }}</div><div class="rd">{{ r.info.d }}</div><div class="tiny faint mono">{{ r.id }}</div></div>
        <template v-if="data.source!=='none'">
          <toggle v-if="r.type==='bool'" :model-value="r.value==='true'" @change="v => set(r, v)"></toggle>
          <input v-else class="input sm" type="number" :value="r.value" style="width:90px" @change="e => set(r, e.target.value)">
        </template>
      </div>
    </div>
  </div>`,
};
