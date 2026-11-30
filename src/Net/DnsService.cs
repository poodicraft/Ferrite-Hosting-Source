using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>
/// Free custom address for a server: DuckDNS (yourname.duckdns.org) or deSEC (yourname.dedyn.io).
/// Keeps the name pointing at your public IP (port forwarding) or at your playit.gg tunnel.
/// </summary>
public sealed class DnsService
{
    readonly SemaphoreSlim gate = new(1, 1);

    public void Start()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            while (true)
            {
                try { if (SettingsStore.Current.Dns.Enabled) await UpdateAsync(false); }
                catch (Exception ex) { Log.Warn("DNS update: " + ex.Message); }
                await Task.Delay(TimeSpan.FromMinutes(5));
            }
        });
    }

    public static string NormalizeDomain(string provider, string domain)
    {
        domain = (domain ?? "").Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").TrimEnd('/', '.');
        if (provider == "duckdns")
        {
            domain = Regex.Replace(domain, @"\.duckdns\.org$", "");
            if (!Regex.IsMatch(domain, "^[a-z0-9-]{1,63}$")) throw new UserException("DuckDNS names can only use letters, numbers and dashes.");
        }
        else
        {
            if (!domain.Contains('.')) domain += ".dedyn.io";
            if (!Regex.IsMatch(domain, @"^[a-z0-9-]{1,63}(\.[a-z0-9-]{1,63})+$")) throw new UserException("That is not a valid domain name.");
        }
        return domain;
    }

    public object Status()
    {
        var d = SettingsStore.Current.Dns;
        var s = TargetServer();
        return new
        {
            provider = d.Provider,
            domain = d.Domain,
            hasToken = !string.IsNullOrEmpty(d.Token),
            enabled = d.Enabled,
            serverId = s?.Config.Id ?? d.ServerId,
            lastIp = d.LastIp,
            lastUpdate = d.LastUpdate,
            lastResult = d.LastResult,
            lastOk = d.LastOk,
            address = d.Enabled && !string.IsNullOrEmpty(d.Domain) ? DisplayAddress() : null,
        };
    }

    ServerInstance TargetServer()
    {
        var d = SettingsStore.Current.Dns;
        return App.Servers.All.FirstOrDefault(x => x.Config.Id == d.ServerId) ?? App.Servers.All.FirstOrDefault();
    }

    public string DisplayAddress()
    {
        var d = SettingsStore.Current.Dns;
        if (string.IsNullOrEmpty(d.Domain)) return null;
        string host = d.Provider == "duckdns" ? d.Domain + ".duckdns.org" : d.Domain;
        if (d.Provider == "desec") return host; // SRV record carries the port
        var parts = (d.LastTarget ?? "").Split('|');
        if (parts.Length >= 2 && int.TryParse(parts[1], out int port) && port != 25565) return $"{host}:{port}";
        return host;
    }

    public async Task<object> ConfigureAsync(string provider, string domain, string token, bool enabled, string serverId)
    {
        provider = provider == "desec" ? "desec" : "duckdns";
        string norm = string.IsNullOrWhiteSpace(domain) ? null : NormalizeDomain(provider, domain);
        SettingsStore.Update(s =>
        {
            s.Dns.Provider = provider;
            s.Dns.Domain = norm;
            if (!string.IsNullOrWhiteSpace(token)) s.Dns.Token = token.Trim();
            s.Dns.Enabled = enabled;
            s.Dns.ServerId = serverId;
            s.Dns.LastTarget = null;
        });
        if (enabled) await UpdateAsync(true);
        return Status();
    }

    /// <summary>Works out the IP/port players should reach for the chosen server.</summary>
    async Task<(string ip, int port, string srvHost)> ResolveTargetAsync(ServerInstance s)
    {
        if (s != null && s.Config.NetworkMode == "playit" && !string.IsNullOrEmpty(s.Config.PlayitAddress))
        {
            string addr = s.Config.PlayitAddress;
            string host = addr;
            int port = 25565;
            var m = Regex.Match(addr, @"^(.+):(\d+)$");
            if (m.Success) { host = m.Groups[1].Value; port = int.Parse(m.Groups[2].Value); }
            else
            {
                var srv = await LookupSrvAsync("_minecraft._tcp." + host);
                if (srv != null) { host = srv.Value.target; port = srv.Value.port; }
            }
            var ips = await Dns.GetHostAddressesAsync(host);
            var ip4 = ips.FirstOrDefault(i => i.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            if (ip4 == null) throw new UserException("Could not look up the playit.gg address yet.");
            return (ip4.ToString(), port, host);
        }
        string pub = await App.Network.GetPublicIpAsync(true) ?? throw new UserException("Could not find your public IP (are you online?).");
        return (pub, s == null ? 25565 : s.Config.UpnpExternalPort > 0 ? s.Config.UpnpExternalPort : s.Port, null);
    }

    static async Task<(string target, int port)?> LookupSrvAsync(string name)
    {
        try
        {
            var j = await Util.GetJsonAsync($"https://dns.google/resolve?name={Uri.EscapeDataString(name)}&type=SRV", default, 8);
            foreach (var a in j["Answer"]?.AsArray() ?? new JsonArray())
            {
                if (a["type"]?.GetValue<int>() != 33) continue;
                var parts = a.Str("data").Split(' ');
                if (parts.Length >= 4) return (parts[3].TrimEnd('.'), int.Parse(parts[2]));
            }
        }
        catch { }
        return null;
    }

    public async Task<object> UpdateAsync(bool force)
    {
        var d = SettingsStore.Current.Dns;
        if (!d.Enabled || string.IsNullOrEmpty(d.Domain) || string.IsNullOrEmpty(d.Token)) return Status();
        if (!await gate.WaitAsync(0)) return Status();
        try
        {
            var s = TargetServer();
            var (ip, port, srvHost) = await ResolveTargetAsync(s);
            string target = $"{ip}|{port}|{srvHost}";
            if (!force && target == d.LastTarget && d.LastOk && d.LastUpdate > DateTime.Now.AddHours(-12)) return Status();
            string result;
            bool ok;
            if (d.Provider == "duckdns") (ok, result) = await UpdateDuckDnsAsync(d.Domain, d.Token, ip);
            else (ok, result) = await UpdateDesecAsync(d.Domain, d.Token, ip, port, srvHost);
            SettingsStore.Update(x =>
            {
                x.Dns.LastIp = ip;
                x.Dns.LastTarget = target;
                x.Dns.LastUpdate = DateTime.Now;
                x.Dns.LastOk = ok;
                x.Dns.LastResult = result;
            });
            App.Events.Broadcast("dns", Status());
            return Status();
        }
        catch (Exception ex)
        {
            SettingsStore.Update(x => { x.Dns.LastOk = false; x.Dns.LastResult = ex.Message; x.Dns.LastUpdate = DateTime.Now; });
            App.Events.Broadcast("dns", Status());
            return Status();
        }
        finally { gate.Release(); }
    }

    static async Task<(bool, string)> UpdateDuckDnsAsync(string sub, string token, string ip)
    {
        string url = $"https://www.duckdns.org/update?domains={Uri.EscapeDataString(sub)}&token={Uri.EscapeDataString(token)}&ip={ip}&verbose=true";
        string res = (await Util.GetStringAsync(url, default, 15)).Trim();
        if (res.StartsWith("OK")) return (true, $"{sub}.duckdns.org now points to {ip}");
        return (false, "DuckDNS refused the update. Check the name and token (the name must already be added on duckdns.org).");
    }

    static async Task<(bool, string)> UpdateDesecAsync(string domain, string token, string ip, int port, string srvHost)
    {
        async Task<HttpResponseMessage> Send(HttpMethod m, string path, object body = null)
        {
            var req = new HttpRequestMessage(m, "https://desec.io/api/v1/" + path);
            req.Headers.TryAddWithoutValidation("Authorization", "Token " + token);
            if (body != null) req.Content = JsonContent.Create(body);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            return await Util.Http.SendAsync(req, cts.Token);
        }
        var get = await Send(HttpMethod.Get, $"domains/{domain}/");
        if ((int)get.StatusCode == 401) return (false, "deSEC rejected the token.");
        int minTtl = 3600;
        if (get.StatusCode == HttpStatusCode.NotFound)
        {
            var create = await Send(HttpMethod.Post, "domains/", new { name = domain });
            if (!create.IsSuccessStatusCode)
                return (false, $"deSEC could not create {domain}: " + await create.Content.ReadAsStringAsync());
            var cj = Json.Parse(await create.Content.ReadAsStringAsync());
            minTtl = cj?["minimum_ttl"]?.GetValue<int>() ?? minTtl;
        }
        else if (get.IsSuccessStatusCode)
        {
            var gj = Json.Parse(await get.Content.ReadAsStringAsync());
            minTtl = gj?["minimum_ttl"]?.GetValue<int>() ?? minTtl;
        }
        else return (false, "deSEC error: " + (int)get.StatusCode);
        int ttl = Math.Max(60, minTtl);
        bool needSrv = srvHost != null || port != 25565;
        string srvTarget = (srvHost ?? domain) + ".";
        var rrsets = new List<object>
        {
            new { subname = "", type = "A", ttl, records = new[] { ip } },
            new { subname = "_minecraft._tcp", type = "SRV", ttl, records = needSrv ? new[] { $"0 5 {port} {srvTarget}" } : Array.Empty<string>() },
        };
        var put = await Send(HttpMethod.Patch, $"domains/{domain}/rrsets/", rrsets);
        if (!put.IsSuccessStatusCode) return (false, "deSEC update failed: " + await put.Content.ReadAsStringAsync());
        return (true, $"{domain} now points to {(srvHost ?? ip)}{(needSrv ? $" (port {port} via SRV record)" : "")}");
    }
}
