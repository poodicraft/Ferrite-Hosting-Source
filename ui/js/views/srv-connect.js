import { store, api } from "../api.js";
import { errToast, toast, sound, copy, go, confetti } from "../util.js";

const { ref, computed, onMounted, watch } = Vue;

export default {
  props: { s: Object },
  setup(props) {
    const net = ref(null);
    const addresses = ref(null);
    const busy = ref(null);
    const result = ref(null);
    const check = ref(null);
    const playit = computed(() => store.playit);

    async function load() {
      try {
        const [a, n] = await Promise.all([api.get(`/api/servers/${props.s.id}/addresses`), api.get("/api/network")]);
        addresses.value = a; net.value = n;
      } catch (e) { errToast(e); }
    }
    onMounted(load);
    watch(() => [props.s.playitAddress, props.s.networkMode, props.s.status], load);

    async function setMode(mode) {
      busy.value = mode;
      result.value = null;
      try {
        const r = await api.post(`/api/servers/${props.s.id}/network`, { mode });
        result.value = r.result;
        sound.pop();
        if (r.result?.ok) { toast("Connection ready!", r.result.address || "", "success", "globe"); confetti(); }
        load();
      } catch (e) { errToast(e); }
      finally { busy.value = null; }
    }
    async function claimPlayit() {
      busy.value = "claim";
      try { const st = await api.post("/api/playit/claim", { popup: true }); store.playit = st; }
      catch (e) { errToast(e, "playit.gg"); }
      finally { busy.value = null; }
    }
    async function createTunnel() {
      busy.value = "tunnel";
      try { const r = await api.post(`/api/servers/${props.s.id}/playit`); toast("playit.gg address ready!", r.address, "success", "globe"); confetti(); load(); }
      catch (e) { errToast(e, "playit.gg"); }
      finally { busy.value = null; }
    }
    async function checkReach(address) {
      check.value = { loading: true };
      try { check.value = await api.post(`/api/servers/${props.s.id}/network/check`, { address }); }
      catch (e) { check.value = { error: e.message }; }
    }
    async function firewall() {
      busy.value = "fw";
      try { const r = await api.post("/api/network/firewall"); if (r.ok) toast("Firewall rule added", "Java can now accept connections."); load(); }
      catch (e) { errToast(e, "Firewall"); }
      finally { busy.value = null; }
    }
    const claimState = computed(() => playit.value?.claim?.state);
    const claimText = computed(() => ({
      starting: "Opening playit.gg...", waitingForUserVisit: "Waiting for you to open the approval page...",
      waitingForUser: "Click the green Approve / Add button on the playit.gg page", accepted: "Approved! Finishing setup...",
      done: "Connected!", rejected: "The request was rejected.", expired: "The request expired - try again.", error: "Something went wrong: " + (playit.value?.claim?.error || ""),
    }[claimState.value] || ""));
    const publicAddr = computed(() => addresses.value?.publicAddress);

    // extra ports opened with the game port, for plugins friends reach directly (resource pack, voice chat...)
    const extraPorts = computed(() => addresses.value?.extraPorts || []);
    const newPort = ref("");
    const newProto = ref("TCP");
    async function saveExtra(list, done) {
      busy.value = "extra";
      try {
        const r = await api.post(`/api/servers/${props.s.id}/network/extra-ports`, { ports: list });
        if (r.result) result.value = r.result;
        const bad = (r.result?.extras || []).filter(e => !e.ok);
        if (bad.length) toast("The router didn't open " + bad.map(e => e.port + " " + e.protocol).join(", "), bad[0].error || "", "error");
        else if (done) toast(done, "", "success", "globe");
        await load();
        return true;
      } catch (e) { errToast(e); return false; }
      finally { busy.value = null; }
    }
    async function addExtra() {
      const port = Number(String(newPort.value).trim());
      if (!Number.isInteger(port) || port < 1 || port > 65535) { toast("Type a port number", "From 1 to 65535, like 25580.", "error"); return; }
      if (await saveExtra([...extraPorts.value, { port, protocol: newProto.value }], `Port ${port} ${newProto.value} is open`)) newPort.value = "";
    }
    function removeExtra(p) {
      saveExtra(extraPorts.value.filter(x => !(x.port === p.port && x.protocol === p.protocol)), `Port ${p.port} ${p.protocol} is closed`);
    }
    return { store, net, addresses, busy, result, check, playit, setMode, claimPlayit, createTunnel, checkReach, firewall, claimState, claimText, publicAddr, copy, go, api,
      extraPorts, newPort, newProto, addExtra, removeExtra };
  },
  template: `
  <div class="col gap16">
    <div class="mode-cards">
      <div class="mode-card" :class="{on: s.networkMode==='playit'}" @click="setMode('playit')">
        <span class="rec badge green">Easiest</span>
        <div class="em"><mc n="logo:playit" :s="36"></mc></div><h3>playit.gg tunnel</h3>
        <p>Friends anywhere can join. No router settings, works even when port forwarding is impossible. Free.</p>
      </div>
      <div class="mode-card" :class="{on: s.networkMode==='upnp'}" @click="setMode('upnp')">
        <div class="em"><mc n="repeater" :s="36"></mc></div><h3>Port forwarding</h3>
        <p>The app asks your router to open port {{ s.port }} automatically (UPnP). Fastest - if your router allows it.</p>
      </div>
      <div class="mode-card" :class="{on: s.networkMode==='local'}" @click="setMode('local')">
        <div class="em"><mc n="oak_door" :s="36"></mc></div><h3>Just my Wi-Fi</h3>
        <p>Only this PC and devices on the same network (LAN) can join.</p>
      </div>
    </div>
    <div v-if="busy && ['playit','upnp','local'].includes(busy)" class="row"><spinner sm></spinner><span class="muted">Setting things up...</span></div>

    <!-- playit -->
    <div class="card" v-if="s.networkMode==='playit'">
      <div class="card-title"><mc n="logo:playit" :s="24"></mc><h3>playit.gg</h3>
        <span class="badge green" v-if="playit?.agentRunning">● Tunnel running</span>
        <span class="badge" v-else-if="playit?.claimed">Tunnel starts with the server</span></div>
      <template v-if="!playit?.installed"><div class="callout bad"><ico n="warning"></ico><div>The playit agent is missing from the app folder (resources\\playit\\playit.exe).</div></div></template>
      <template v-else-if="!playit?.claimed">
        <div class="checklist mb16">
          <div class="check yes"><span class="ck"><ico n="check"></ico></span><div>playit.gg program is included in the app - nothing to download.</div></div>
          <div class="check" :class="claimState==='done' ? 'yes' : claimState ? 'wait' : ''"><span class="ck"><ico v-if="claimState==='done'" n="check"></ico><template v-else>2</template></span><div><b>One-time approval:</b> a small playit.gg window opens - click <b>Approve</b> (it can make a free guest account for you). That's the only click needed, ever.</div></div>
          <div class="check"><span class="ck">3</span><div>The app creates your Minecraft tunnel and gets your address automatically.</div></div>
        </div>
        <div class="row">
          <button class="btn primary lg" :class="{busy: busy==='claim'}" @click="claimPlayit"><ico n="link"></ico> Connect playit.gg</button>
          <span class="small" :class="claimState==='rejected'||claimState==='error'||claimState==='expired' ? 'bad' : 'muted'" v-if="claimState">{{ claimText }}</span>
        </div>
        <div v-if="playit?.claim?.url && claimState && claimState!=='done'" class="hint mt12">Window didn't open? <button class="linkbtn" @click="api.post('/api/app/open-url', {url: playit.claim.url})">Open the approval page in your browser</button></div>
      </template>
      <template v-else>
        <template v-if="s.playitAddress">
          <div class="label mb8">Your server address - send this to your friends:</div>
          <div class="copy-box"><span class="addr">{{ s.playitAddress }}</span><button class="btn primary" @click="copy(s.playitAddress, 'Address copied!')"><ico n="copy"></ico> Copy</button><button class="btn" @click="checkReach(s.playitAddress)"><ico n="wifi"></ico> Test</button></div>
          <div class="hint mt8">The tunnel runs in the background whenever this server is online. The address stays the same.</div>
        </template>
        <template v-else>
          <p class="muted mb12">playit.gg is connected. Create the tunnel for this server:</p>
          <button class="btn primary" :class="{busy: busy==='tunnel'}" @click="createTunnel"><ico n="tunnel"></ico> Get my address</button>
        </template>
        <div class="callout warn mt12" v-for="n in playit.notices || []" :key="n.message"><ico n="info"></ico><div>{{ n.message }} <a v-if="n.link" @click.prevent="api.post('/api/app/open-url', {url: n.link})">Fix it</a></div></div>
      </template>
    </div>

    <!-- upnp -->
    <div class="card" v-if="s.networkMode==='upnp'">
      <div class="card-title"><mc n="repeater" :s="24"></mc><h3>Port forwarding</h3><button class="btn sm ghost" @click="setMode('upnp')"><ico n="refresh"></ico> Try again</button></div>
      <div class="checklist" v-if="net">
        <div class="check" :class="net.upnp.found ? 'yes' : 'no'"><span class="ck"><ico :n="net.upnp.found ? 'check' : 'x'"></ico></span><div><b>Router</b>: {{ net.upnp.found ? (net.upnp.router || 'found') + ' supports automatic port forwarding' : (net.upnp.error || 'not found') }}</div></div>
        <div class="check" :class="result?.ok ? 'yes' : result ? 'no' : 'wait'" v-if="net.upnp.found"><span class="ck"><ico v-if="result" :n="result.ok ? 'check' : 'x'"></ico><template v-else>…</template></span><div><b>Port {{ s.port }}</b>: {{ result?.ok ? 'opened on the router' : result?.error || 'opens when the server starts' }}</div></div>
        <div class="check" v-for="e in (net.upnp.found && result?.extras) || []" :key="'x' + e.port + e.protocol" :class="e.ok ? 'yes' : 'no'"><span class="ck"><ico :n="e.ok ? 'check' : 'x'"></ico></span><div><b>Port {{ e.port }} {{ e.protocol }}</b> (plugin): {{ e.ok ? 'opened on the router' : e.error }}</div></div>
        <div class="check" :class="net.cgnat ? 'no' : 'yes'"><span class="ck"><template v-if="net.cgnat">!</template><ico v-else n="check"></ico></span><div><b>Internet provider</b>: {{ net.cgnat ? 'uses CGNAT (shared IP) - port forwarding probably will not work. Use playit.gg instead.' : 'you have your own public IP' }}</div></div>
        <div class="check" :class="net.firewall ? 'yes' : 'wait'"><span class="ck"><ico v-if="net.firewall" n="check"></ico><template v-else>!</template></span><div><b>Windows Firewall</b>: {{ net.firewall ? 'Java is allowed' : 'Windows may ask to allow Java the first time - click Allow. Or:' }} <button v-if="!net.firewall" class="pc-only btn sm" :class="{busy: busy==='fw'}" @click="firewall">Allow Java now</button></div></div>
      </div>
      <div class="mt16">
        <div class="label mb8">Extra ports for plugins</div>
        <div class="hint mb8">Some plugins need friends to reach your PC on their own port, like a resource pack download or voice chat. Add only a port a plugin's settings name - never a database or RCON port. The app keeps it open with the server.</div>
        <div class="chips">
          <span class="chip" v-for="p in extraPorts" :key="p.port + p.protocol">{{ p.port }} {{ p.protocol }}<button :title="'Close port ' + p.port" :disabled="busy==='extra'" @click="removeExtra(p)"><ico n="x"></ico></button></span>
          <input class="input sm" style="width:140px" v-model="newPort" inputmode="numeric" placeholder="Port, e.g. 25580" @keyup.enter="addExtra">
          <select class="select sm" style="width:78px" v-model="newProto"><option>TCP</option><option>UDP</option></select>
          <button class="btn sm" :class="{busy: busy==='extra'}" @click="addExtra"><ico n="plus"></ico> Open port</button>
        </div>
      </div>
      <template v-if="publicAddr">
        <div class="label mt16 mb8">Your server address:</div>
        <div class="copy-box"><span class="addr">{{ publicAddr }}</span><button class="btn primary" @click="copy(publicAddr, 'Address copied!')"><ico n="copy"></ico> Copy</button><button class="btn" @click="checkReach(publicAddr)"><ico n="wifi"></ico> Test</button></div>
        <div class="hint mt8">Your public IP can change from time to time. Want a name that never changes? Set up a free custom address below.</div>
      </template>
    </div>

    <!-- local -->
    <div class="card" v-if="s.networkMode==='local'">
      <div class="card-title"><mc n="oak_door" :s="24"></mc><h3>Same network (LAN)</h3></div>
      <div class="col gap6" v-if="addresses">
        <div class="copy-box" v-for="a in addresses.lan" :key="a"><span class="addr">{{ a }}</span><button class="btn primary" @click="copy(a)"><ico n="copy"></ico></button></div>
        <div class="copy-box"><span class="addr">{{ addresses.thisPc }}</span><span class="small muted">this PC</span><button class="btn" @click="copy(addresses.thisPc)"><ico n="copy"></ico></button></div>
      </div>
    </div>

    <div class="card" v-if="check">
      <div class="card-title"><ico n="wifi"></ico><h3>Connection test</h3></div>
      <div v-if="check.loading" class="row"><spinner sm></spinner><span class="muted">Asking a server on the internet to connect to you...</span></div>
      <div v-else-if="check.online" class="callout good"><ico n="check"></ico><div><b>It works!</b> {{ check.target }} is reachable from the internet{{ check.version ? ' (' + check.version + ')' : '' }}. {{ check.players != null ? check.players + '/' + check.max + ' players online.' : '' }}</div></div>
      <div v-else class="callout bad"><ico n="warning"></ico><div><b>Not reachable yet.</b> {{ check.error || 'Make sure the server is running. Results can be cached for about a minute.' }}</div></div>
    </div>

    <!-- custom domain -->
    <div class="card">
      <div class="card-title"><mc n="name_tag" :s="24"></mc><h3>Your own free address</h3><button class="btn sm" @click="go('network')">Set up <ico n="right"></ico></button></div>
      <p class="muted small">Get a name like <b>yourname.duckdns.org</b> or <b>yourname.dedyn.io</b> for free that always points to this server. Set it up on the <a @click="go('network')">Network</a> page.</p>
      <div class="copy-box mt12" v-if="addresses?.custom"><span class="addr">{{ addresses.custom }}</span><button class="btn primary" @click="copy(addresses.custom)"><ico n="copy"></ico> Copy</button></div>
    </div>
  </div>`,
};
