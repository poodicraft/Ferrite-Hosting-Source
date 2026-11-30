using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>IP addresses, UPnP port forwarding, firewall and "can friends join?" checks.</summary>
public sealed class NetworkService
{
    UpnpClient upnp;
    DateTime upnpAt;
    string upnpError;
    string publicIp;
    DateTime publicIpAt;
    readonly SemaphoreSlim upnpGate = new(1, 1);
    const string FirewallRuleName = "Minecraft Server Hosting (Java)";

    public async Task<string> GetPublicIpAsync(bool refresh = false)
    {
        if (!refresh && publicIp != null && DateTime.UtcNow - publicIpAt < TimeSpan.FromMinutes(5)) return publicIp;
        foreach (var url in new[] { "https://api.ipify.org", "https://checkip.amazonaws.com", "https://ifconfig.me/ip" })
        {
            try
            {
                var ip = (await Util.GetStringAsync(url, default, 6)).Trim();
                if (IPAddress.TryParse(ip, out var parsed) && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    publicIp = ip;
                    publicIpAt = DateTime.UtcNow;
                    return ip;
                }
            }
            catch { }
        }
        return publicIp;
    }

    public async Task<UpnpClient> GetUpnpAsync(bool refresh = false)
    {
        if (!refresh && DateTime.UtcNow - upnpAt < TimeSpan.FromMinutes(10) && (upnp != null || upnpError != null)) return upnp;
        await upnpGate.WaitAsync();
        try
        {
            if (!refresh && DateTime.UtcNow - upnpAt < TimeSpan.FromMinutes(10) && (upnp != null || upnpError != null)) return upnp;
            upnp = await UpnpClient.DiscoverAsync(TimeSpan.FromSeconds(3));
            upnpError = upnp == null ? "No UPnP router found. UPnP may be turned off in your router, or your network blocks it." : null;
            upnpAt = DateTime.UtcNow;
            return upnp;
        }
        catch (Exception ex)
        {
            upnpError = ex.Message;
            upnpAt = DateTime.UtcNow;
            return null;
        }
        finally { upnpGate.Release(); }
    }

    static bool IsPrivateOrCgnat(string ip)
    {
        if (!IPAddress.TryParse(ip ?? "", out var a)) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] < 128);
    }

    public async Task<object> InfoAsync(bool refresh)
    {
        var pubTask = GetPublicIpAsync(refresh);
        var upTask = GetUpnpAsync(refresh);
        await Task.WhenAll(pubTask, upTask);
        string pub = pubTask.Result;
        var u = upTask.Result;
        string ext = null;
        if (u != null) { try { ext = await u.GetExternalIpAsync(); } catch { } }
        bool cgnat = ext != null && (IsPrivateOrCgnat(ext) || (pub != null && ext != pub));
        return new
        {
            localIps = UpnpClient.LocalIPv4s(),
            publicIp = pub,
            online = pub != null,
            upnp = new { found = u != null, router = u?.RouterName, externalIp = ext, localIp = u?.LocalIp, error = upnpError },
            cgnat,
            firewall = FirewallRuleExists(),
        };
    }

    public async Task<object> EnsureUpnpForServerAsync(ServerInstance s)
    {
        int port = s.Port;
        var u = await GetUpnpAsync();
        if (u == null)
        {
            s.AddSystemLine("Port forwarding: " + (upnpError ?? "no router found"), true);
            return new { ok = false, error = upnpError ?? "No UPnP router found." };
        }
        // plugin ports first, so a problem with the game port doesn't leave them closed
        var extras = new List<ExtraPortResult>();
        foreach (var x in s.Config.UpnpExtraPorts ?? new())
        {
            try
            {
                await u.AddPortMappingAsync(x.Port, x.Port, x.Protocol, $"Minecraft - {s.Config.Name} (plugin)");
                extras.Add(new ExtraPortResult(x.Port, x.Protocol, true, null));
            }
            catch (Exception ex)
            {
                extras.Add(new ExtraPortResult(x.Port, x.Protocol, false, ex.Message));
                s.AddSystemLine($"Port forwarding of plugin port {x.Port} {x.Protocol} failed: {ex.Message}", true);
            }
        }
        var opened = extras.Where(e => e.Ok).Select(e => $"{e.Port} {e.Protocol}").ToList();
        string also = opened.Count > 0 ? $" (and {string.Join(", ", opened)} for plugins)" : "";
        try
        {
            int extPort = s.Config.UpnpExternalPort > 0 ? s.Config.UpnpExternalPort : port;
            await u.AddPortMappingAsync(extPort, port, "TCP", $"Minecraft - {s.Config.Name}");
            string ext = null;
            try { ext = await u.GetExternalIpAsync(); } catch { }
            string pub = await GetPublicIpAsync();
            bool cgnat = ext != null && (IsPrivateOrCgnat(ext) || (pub != null && ext != pub));
            s.AddSystemLine($"Port forwarding: router opened port {extPort} -> {u.LocalIp}:{port}{also}" + (cgnat ? " (warning: your internet provider uses CGNAT, so this may not work - try playit.gg)" : ""));
            return new { ok = true, port = extPort, externalIp = ext, publicIp = pub, cgnat, address = pub != null ? (extPort == 25565 ? pub : $"{pub}:{extPort}") : null, extras };
        }
        catch (Exception ex)
        {
            s.AddSystemLine("Port forwarding failed: " + ex.Message, true);
            return new { ok = false, error = ex.Message, extras };
        }
    }

    public sealed record ExtraPortResult(int Port, string Protocol, bool Ok, string Error);

    public async Task<object> RemoveUpnpAsync(int port, string protocol = "TCP")
    {
        var u = await GetUpnpAsync();
        if (u == null) return new { ok = false };
        try { await u.DeletePortMappingAsync(port, protocol); return new { ok = true }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    /// <summary>Closes ports this server opened on the router: its game port and/or the given plugin ports.
    /// A port another port-forwarded server also uses stays open.</summary>
    public async Task RemoveUpnpForServerAsync(ServerInstance s, bool gamePort, IEnumerable<ForwardedPort> extras)
    {
        var others = App.Servers.All.Where(o => o != s && o.Config.NetworkMode == "upnp").ToList();
        static int Ext(ServerInstance x) => x.Config.UpnpExternalPort > 0 ? x.Config.UpnpExternalPort : x.Port;
        if (gamePort && !others.Any(o => Ext(o) == Ext(s))) await RemoveUpnpAsync(Ext(s));
        foreach (var x in (extras ?? Enumerable.Empty<ForwardedPort>()).ToList())
            if (!others.Any(o => (o.Config.UpnpExtraPorts ?? new()).Any(y => y.Same(x)))) await RemoveUpnpAsync(x.Port, x.Protocol);
    }

    /// <summary>After a port-forwarded server starts: check it from the internet; if the provider blocks the
    /// port (common for 25565), forward a different outside port to it instead.</summary>
    public async Task VerifyUpnpAsync(ServerInstance s)
    {
        try
        {
            await Task.Delay(4000);
            string pub = await GetPublicIpAsync(true);
            if (pub == null || s.Config.NetworkMode != "upnp" || !s.IsRunning) return;
            int ext = s.Config.UpnpExternalPort > 0 ? s.Config.UpnpExternalPort : s.Port;
            if (await IsOnlineAsync(pub, ext)) { s.AddSystemLine($"Port forwarding works: friends can join with {(ext == 25565 ? pub : pub + ":" + ext)}"); return; }
            var u = await GetUpnpAsync();
            if (u == null) return;
            int alt = 20000 + Util.NextRandom(40000);
            s.AddSystemLine($"Port {ext} can't be reached from the internet (your provider may block it). Trying port {alt}...");
            await u.AddPortMappingAsync(alt, s.Port, "TCP", $"Minecraft - {s.Config.Name}");
            await Task.Delay(2500);
            if (await IsOnlineAsync(pub, alt))
            {
                if (ext != s.Port) { try { await u.DeletePortMappingAsync(ext, "TCP"); } catch { } }
                s.Config.UpnpExternalPort = alt;
                s.SaveConfig();
                s.AddSystemLine($"Port forwarding works on port {alt}: friends can join with {pub}:{alt}");
                s.BroadcastStatus();
                App.Events.Broadcast("toast", new { kind = "success", title = "Friends can join!", text = $"{s.Config.Name}: {pub}:{alt}" });
                _ = App.Dns.UpdateAsync(true);
            }
            else
            {
                try { await u.DeletePortMappingAsync(alt, "TCP"); } catch { }
                s.AddSystemLine("Port forwarding doesn't reach this PC (router or provider blocks it). Use playit.gg in the Connect tab instead.", true);
            }
        }
        catch (Exception ex) { Log.Warn("UPnP verify: " + ex.Message); }
    }

    static async Task<bool> IsOnlineAsync(string host, int port)
    {
        try
        {
            var j = await Util.GetJsonAsync($"https://api.mcstatus.io/v2/status/java/{host}:{port}", default, 20);
            return j["online"]?.GetValue<bool>() == true;
        }
        catch { return false; }
    }

    /// <summary>Asks a public status service whether the server can be reached from the internet.</summary>
    public async Task<object> CheckReachableAsync(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host)) throw new UserException("No address to check.");
        if (!Regex.IsMatch(host, @"^[A-Za-z0-9.\-]{1,253}$")) throw new UserException("Invalid address.");
        string target = port > 0 && port != 25565 ? $"{host}:{port}" : host;
        try
        {
            var m = await Util.GetJsonAsync($"https://api.mcstatus.io/v2/status/java/{Uri.EscapeDataString(target)}", default, 20);
            if (m["online"]?.GetValue<bool>() == true)
                return new
                {
                    online = true, target, ip = m.Str("ip_address"), port = m["port"]?.GetValue<int>(),
                    players = m["players"]?["online"]?.GetValue<int>(), max = m["players"]?["max"]?.GetValue<int>(),
                    version = m["version"]?.Str("name_clean"), motd = new List<string> { m["motd"]?.Str("clean") },
                };
        }
        catch { }
        try
        {
            var j = await Util.GetJsonAsync($"https://api.mcsrvstat.us/3/{Uri.EscapeDataString(target)}", default, 20);
            bool online = j["online"]?.GetValue<bool>() == true;
            return new
            {
                online,
                target,
                ip = j.Str("ip"),
                port = j["port"]?.GetValue<int>(),
                players = j["players"]?["online"]?.GetValue<int>(),
                max = j["players"]?["max"]?.GetValue<int>(),
                version = j.Str("version"),
                motd = j["motd"]?["clean"]?.AsArray().Select(x => x?.ToString()).ToList(),
            };
        }
        catch (Exception ex)
        {
            return new { online = false, target, error = "The check service could not be reached: " + ex.Message };
        }
    }

    public bool FirewallRuleExists()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{FirewallRuleName}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return p.ExitCode == 0 && output.Contains(FirewallRuleName);
        }
        catch { return false; }
    }

    /// <summary>Adds inbound allow rules for the app's Java runtimes. Windows shows a UAC prompt.</summary>
    public async Task<object> AddFirewallRulesAsync()
    {
        var javas = App.Java.List().Select(j => j.Exe).ToList();
        foreach (var s in App.Servers.All)
            if (!string.IsNullOrWhiteSpace(s.Config.JavaPath) && File.Exists(s.Config.JavaPath)) javas.Add(s.Config.JavaPath);
        javas = javas.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (javas.Count == 0) throw new UserException("No Java found yet.");
        var cmds = new List<string> { $"netsh advfirewall firewall delete rule name=\"{FirewallRuleName}\"" };
        foreach (var j in javas)
            cmds.Add($"netsh advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow program=\"{j}\" enable=yes profile=any");
        var psi = new ProcessStartInfo("cmd.exe", "/c " + string.Join(" & ", cmds))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi);
            await p!.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new UserException("Windows did not allow the change (the permission prompt was cancelled).");
        }
        return new { ok = FirewallRuleExists() };
    }

    public void StartRefresher()
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(30));
                foreach (var s in App.Servers.All.Where(x => x.IsRunning && x.Config.NetworkMode == "upnp"))
                {
                    try { await EnsureUpnpForServerAsync(s); } catch { }
                }
            }
        });
    }
}
