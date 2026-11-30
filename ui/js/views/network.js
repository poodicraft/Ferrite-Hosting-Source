import { store, api } from "../api.js";
import { errToast, toast, sound, copy, go, ago, confetti } from "../util.js";
import { confirmBox } from "../components.js";

const { ref, reactive, computed, onMounted, watch } = Vue;

export default {
  setup() {
    const net = ref(null);
    const loadingNet = ref(false);
    const busy = ref(null);
    const log = ref(null);
    const dns = reactive({ provider: "duckdns", domain: "", token: "", enabled: true, serverId: "" });
    const playit = computed(() => store.playit);

    async function loadNet(refresh) {
      loadingNet.value = true;
      try { net.value = await api.get("/api/network" + (refresh ? "?refresh=1" : "")); } catch (e) { errToast(e); }
      finally { loadingNet.value = false; }
    }
    async function loadDns() {
      try {
        const d = await api.get("/api/dns");
        store.dns = d;
        Object.assign(dns, { provider: d.provider || "duckdns", domain: d.domain ? (d.provider === "duckdns" ? d.domain : d.domain) : "", enabled: d.domain ? d.enabled : true, serverId: d.serverId || store.servers[0]?.id || "" });
      } catch {}
    }
    onMounted(() => { loadNet(false); loadDns(); api.get("/api/playit").then(p => store.playit = p).catch(() => {}); });

    async function claim() {
      busy.value = "claim";
      try { store.playit = await api.post("/api/playit/claim", { popup: true }); } catch (e) { errToast(e, "playit.gg"); }
      finally { busy.value = null; }
    }
    async function playitLogin() { try { await api.post("/api/playit/login"); } catch (e) { errToast(e, "playit.gg"); } }
    async function playitRefresh() { try { store.playit = await api.post("/api/playit/refresh"); } catch (e) { errToast(e, "playit.gg"); } }
    async function playitReset() {
      if (!await confirmBox({ title: "Disconnect playit.gg?", text: "The app forgets its playit key. Your tunnels stay in your playit account. You can connect again any time.", ok: "Disconnect", danger: true })) return;
      try { await api.post("/api/playit/reset"); store.playit = await api.get("/api/playit"); } catch (e) { errToast(e); }
    }
    async function showLog() { try { log.value = (await api.get("/api/playit/log")).log || "(empty)"; } catch (e) { errToast(e); } }
    async function firewall() {
      busy.value = "fw";
      try { const r = await api.post("/api/network/firewall"); if (r.ok) toast("Firewall rule added", "Java can accept connections now."); loadNet(false); }
      catch (e) { errToast(e, "Firewall"); }
      finally { busy.value = null; }
    }
    async function saveDns() {
      busy.value = "dns";
      try {
        const r = await api.put("/api/dns", { ...dns });
        store.dns = r;
        dns.token = "";
        if (r.lastOk) { sound.success(); confetti(); toast("Your address works!", r.address); }
        else if (r.lastResult) errToast(new Error(r.lastResult), "Not quite");
      } catch (e) { errToast(e, "Custom address"); }
      finally { busy.value = null; }
    }
    async function updateDns() {
      busy.value = "dnsu";
      try { store.dns = await api.post("/api/dns/update"); if (store.dns.lastOk) toast("Updated", store.dns.lastResult); else errToast(new Error(store.dns.lastResult || "Failed")); }
      catch (e) { errToast(e); }
      finally { busy.value = null; }
    }
    const claimState = computed(() => playit.value?.claim?.state);
    const target = computed(() => store.servers.find(s => s.id === dns.serverId));
    const suffix = computed(() => dns.provider === "duckdns" ? ".duckdns.org" : ".dedyn.io");
    const open = url => api.post("/api/app/open-url", { url }).catch(e => errToast(e));
    return { store, net, loadingNet, loadNet, busy, log, dns, playit, claim, playitLogin, playitRefresh, playitReset, showLog, firewall, saveDns, updateDns, claimState, target, suffix, open, copy, go, ago };
  },
  template: `
  <div class="page">
    <div class="page-head"><div class="grow"><h1>Connect & IP</h1><div class="sub">Let friends join your servers from anywhere - and get your own free address.</div></div>
      <button class="btn ghost" :class="{busy: loadingNet}" @click="loadNet(true)"><ico n="refresh"></ico> Refresh</button></div>

    <div class="grid c2" style="align-items:start">
      <div class="card">
        <div class="card-title"><ico n="router"></ico><h3>Your PC & internet</h3></div>
        <div v-if="!net" class="center" style="padding:20px"><spinner></spinner></div>
        <table class="table small" v-else>
          <tr><td class="muted">Local IP (Wi-Fi/LAN)</td><td class="mono">{{ net.localIps.join(', ') || '-' }}</td></tr>
          <tr><td class="muted">Public IP</td><td class="mono">{{ net.publicIp || 'offline' }} <button v-if="net.publicIp" class="btn sm ghost icon" @click="copy(net.publicIp)"><ico n="copy"></ico></button></td></tr>
          <tr><td class="muted">Router (UPnP)</td><td><span :class="net.upnp.found ? 'ok' : 'bad'"><ico :n="net.upnp.found ? 'check' : 'x'"></ico> {{ net.upnp.found ? (net.upnp.router || 'Found') : 'Not available' }}</span><div class="tiny muted" v-if="!net.upnp.found">{{ net.upnp.error }}</div></td></tr>
          <tr v-if="net.upnp.found"><td class="muted">Router sees IP</td><td class="mono">{{ net.upnp.externalIp || '-' }}</td></tr>
          <tr><td class="muted">Port forwarding possible</td><td><span :class="net.cgnat ? 'bad' : net.upnp.found ? 'ok' : 'warn'"><ico v-if="net.cgnat || net.upnp.found" :n="net.cgnat ? 'x' : 'check'"></ico> {{ net.cgnat ? 'No - your provider uses CGNAT (use playit.gg)' : net.upnp.found ? 'Yes' : 'Only manually in your router' }}</span></td></tr>
          <tr><td class="muted">Windows Firewall</td><td><span :class="net.firewall ? 'ok' : 'warn'"><ico v-if="net.firewall" n="check"></ico> {{ net.firewall ? 'Java allowed' : 'Not set up yet' }}</span> <button v-if="!net.firewall" class="pc-only btn sm" :class="{busy: busy==='fw'}" @click="firewall">Allow Java</button></td></tr>
        </table>
        <div class="hint mt12">Pick how each server connects in its <b>Connect</b> tab.</div>
      </div>

      <div class="card">
        <div class="card-title"><mc n="logo:playit" :s="24"></mc><h3>playit.gg</h3>
          <span class="badge green" v-if="playit?.claimed">Connected</span><span class="badge" v-else>Not connected</span></div>
        <template v-if="!playit"><spinner></spinner></template>
        <template v-else-if="!playit.claimed">
          <p class="muted mb12">playit.gg gives your server a public address through a secure tunnel - no router settings needed, and it works with every internet provider. The playit program is already inside this app.</p>
          <p class="small mb12">Click below, then click <b>Approve</b> in the small playit window (one time only). Everything else is automatic.</p>
          <div class="row"><button class="btn primary lg" :class="{busy: busy==='claim'}" @click="claim"><ico n="link"></ico> Connect playit.gg</button>
            <span class="small muted" v-if="claimState && claimState!=='done'">{{ claimState==='waitingForUser' ? 'Waiting for you to click Approve...' : claimState==='rejected' ? 'Rejected' : claimState==='expired' ? 'Expired - try again' : claimState==='error' ? playit.claim.error : 'Waiting...' }}</span></div>
          <div class="hint mt8" v-if="playit.claim?.url && claimState!=='done'">Window didn't open? <button class="linkbtn" @click="open(playit.claim.url)">Open it in your browser</button></div>
        </template>
        <template v-else>
          <div class="row mb12 gap6" style="flex-wrap:wrap">
            <span class="badge" :class="playit.agentRunning ? 'green' : ''">{{ playit.agentRunning ? '● Tunnel agent running' : 'Agent starts with a playit server' }}</span>
            <span class="badge" v-if="playit.accountStatus">Account: {{ playit.accountStatus }}</span>
          </div>
          <div class="label mb8">Your tunnels</div>
          <div class="col gap6">
            <div v-for="t in playit.tunnels || []" :key="t.id" class="row" style="padding:8px 10px;border-radius:10px;background:rgba(0,0,0,.15)">
              <mc n="minecart" :s="22"></mc><div class="grow" style="min-width:0"><b class="small">{{ t.name || t.type }}</b><div class="mono small ellipsis">{{ t.address }}</div></div>
              <span class="tiny muted">→ port {{ t.localPort }}</span><button class="btn sm ghost icon" @click="copy(t.address)"><ico n="copy"></ico></button>
            </div>
            <div v-for="t in playit.pending || []" :key="t.id" class="small muted"><mc n="clock_00" :s="14"></mc> {{ t.name }}: {{ t.status }}</div>
            <div class="tiny muted" v-if="!(playit.tunnels||[]).length">No tunnels yet - set a server's Connect mode to playit.gg.</div>
          </div>
          <div class="callout warn mt12" v-for="n in playit.notices || []" :key="n.message"><ico n="info"></ico><div>{{ n.message }}</div></div>
          <div class="row mt16 wrap">
            <button class="btn sm" @click="playitRefresh"><ico n="refresh"></ico> Refresh</button>
            <button class="btn sm" @click="playitLogin" v-if="playit.accountStatus==='guest'"><ico n="external"></ico> Open my playit account</button>
            <button class="btn sm ghost" @click="showLog">Agent log</button>
            <span class="grow"></span>
            <button class="btn sm ghost" style="color:var(--red)" @click="playitReset">Disconnect</button>
          </div>
          <pre v-if="log" class="mono tiny mt12" style="white-space:pre-wrap;max-height:200px;overflow:auto;background:rgba(0,0,0,.3);padding:10px;border-radius:10px">{{ log }}</pre>
        </template>
      </div>
    </div>

    <div class="card mt16">
      <div class="card-title"><mc n="name_tag" :s="24"></mc><h3>Your own free address (custom subdomain)</h3>
        <span class="badge green" v-if="store.dns?.enabled && store.dns?.lastOk">Active</span></div>
      <p class="muted mb16">Instead of sharing numbers, give friends a name you choose - like <b>coolcraft.duckdns.org</b>. The app keeps it pointing at your server automatically, even when your IP changes.</p>

      <div class="grid c2" style="align-items:start">
        <div class="col gap16">
          <div class="seg">
            <button :class="{on: dns.provider==='duckdns'}" @click="dns.provider='duckdns'"><mc n="name_tag" :s="16"></mc> DuckDNS</button>
            <button :class="{on: dns.provider==='desec'}" @click="dns.provider='desec'"><mc n="name_tag" :s="16"></mc> deSEC (dedyn.io)</button>
          </div>
          <div v-if="dns.provider==='duckdns'" class="checklist">
            <div class="check"><span class="ck">1</span><div>Open <a @click="open('https://www.duckdns.org')">duckdns.org</a> and sign in (Google, GitHub, Reddit...). It's free.</div></div>
            <div class="check"><span class="ck">2</span><div>Type the name you want in the <b>sub domain</b> box and click <b>add domain</b>.</div></div>
            <div class="check"><span class="ck">3</span><div>Copy your <b>token</b> from the top of the page and paste it here.</div></div>
            <div class="hint">Note: DuckDNS can't hide the port, so with playit.gg (or a port other than 25565) friends type <code>name.duckdns.org:PORT</code>. The app shows the full address for you.</div>
          </div>
          <div v-else class="checklist">
            <div class="check"><span class="ck">1</span><div>Create a free account at <a @click="open('https://desec.io/signup')">desec.io</a> (email + password).</div></div>
            <div class="check"><span class="ck">2</span><div>In <b>Token Management</b>, click <b>+</b> to create a token and copy it here.</div></div>
            <div class="check"><span class="ck">3</span><div>Type the name you want - the app creates <code>yourname.dedyn.io</code> for you.</div></div>
            <div class="hint">deSEC supports SRV records, so friends <b>never need to type a port</b> - even with playit.gg.</div>
          </div>
          <div class="callout"><ico n="info"></ico><div class="small"><b>What about Firebase?</b> Firebase only hosts websites, so it can't point a name at a Minecraft server. DuckDNS and deSEC are free and made exactly for this.</div></div>
        </div>
        <div class="col gap16">
          <div class="field"><label>Name</label><div class="input-group"><input class="input" v-model="dns.domain" placeholder="coolcraft"><span class="mono muted nowrap">{{ dns.domain && dns.domain.includes('.') ? '' : suffix }}</span></div></div>
          <div class="field"><label>Token {{ store.dns?.hasToken ? '(saved - leave empty to keep it)' : '' }}</label><input class="input mono" type="password" v-model="dns.token" :placeholder="store.dns?.hasToken ? '••••••••••••' : 'Paste your token'"></div>
          <div class="field"><label>Points to server</label><select class="select" v-model="dns.serverId"><option v-for="s in store.servers" :key="s.id" :value="s.id">{{ s.name }} ({{ s.networkMode==='playit' ? 'playit.gg' : s.networkMode==='upnp' ? 'port forwarding' : 'LAN only!' }})</option></select>
            <div class="hint" v-if="target && target.networkMode==='local'"><ico n="warning"></ico> This server is set to "Just my Wi-Fi". Switch it to playit.gg or port forwarding in its Connect tab so friends can reach it.</div></div>
          <label class="row"><toggle v-model="dns.enabled"></toggle><span class="bold">Keep my address updated automatically</span></label>
          <div class="row"><button class="btn primary" :class="{busy: busy==='dns'}" @click="saveDns"><ico n="check"></ico> Save & connect</button>
            <button class="btn ghost" v-if="store.dns?.domain" :class="{busy: busy==='dnsu'}" @click="updateDns"><ico n="refresh"></ico> Update now</button></div>
          <div v-if="store.dns?.lastUpdate" class="callout" :class="store.dns.lastOk ? 'good' : 'bad'"><ico :n="store.dns.lastOk ? 'check' : 'warning'"></ico><div class="small">{{ store.dns.lastResult }}<div class="tiny muted">{{ ago(store.dns.lastUpdate) }}</div></div></div>
          <div v-if="store.dns?.address && store.dns.lastOk" class="copy-box"><span class="addr">{{ store.dns.address }}</span><button class="btn primary" @click="copy(store.dns.address)"><ico n="copy"></ico> Copy</button></div>
        </div>
      </div>
    </div>
  </div>`,
};
