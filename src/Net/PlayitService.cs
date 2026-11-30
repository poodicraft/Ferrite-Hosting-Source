using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>
/// playit.gg tunnels without opening the playit website or router settings:
/// 1. one-time "claim" (the user clicks Approve on a playit page we show), 2. the app creates a
/// Minecraft tunnel through the playit API, 3. the playit agent runs hidden in the background.
/// </summary>
public sealed class PlayitService
{
    const string ApiBase = "https://api.playit.gg";
    const string AgentVersion = "playit 1.0.10";

    sealed class ClaimState
    {
        public string Code { get; set; }
        public string Url { get; set; }
        public string State { get; set; } = "starting";   // starting | waitingForUserVisit | waitingForUser | accepted | done | rejected | expired | error
        public string Error { get; set; }
        public DateTime Started { get; set; } = DateTime.Now;
    }

    sealed class PlayitException : Exception { public PlayitException(string m) : base(m) { } }

    string secret;
    Process agent;
    ClaimState claim;
    JsonNode runData;
    DateTime runDataAt;
    string lastError;
    readonly SemaphoreSlim tunnelGate = new(1, 1);

    string SecretFile => Path.Combine(Paths.PlayitData, "playit.toml");
    string PidFile => Path.Combine(Paths.PlayitData, "agent.pid");
    string AgentLog => Path.Combine(Paths.PlayitData, "playitd.log");
    string PipePath => @"\\.\pipe\mcsh-playitd-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Paths.Root.ToLowerInvariant())))[..10].ToLowerInvariant();

    public bool Installed => File.Exists(Paths.PlayitExe);
    public bool Claimed => !string.IsNullOrEmpty(secret);
    public bool AgentRunning
    {
        get { try { return agent != null && !agent.HasExited; } catch { return false; } }
    }

    public void Init()
    {
        Directory.CreateDirectory(Paths.PlayitData);
        try
        {
            if (File.Exists(SecretFile))
            {
                var m = Regex.Match(File.ReadAllText(SecretFile), "secret_key\\s*=\\s*\"([0-9a-fA-F]+)\"");
                secret = m.Success ? m.Groups[1].Value : null;
            }
        }
        catch { }
        TryReattachAgent();
        _ = Task.Run(MonitorLoopAsync);
    }

    void TryReattachAgent()
    {
        try
        {
            if (!File.Exists(PidFile)) return;
            var j = Json.Parse(File.ReadAllText(PidFile));
            var p = Process.GetProcessById(j["pid"].GetValue<int>());
            if (!p.HasExited && Math.Abs(p.StartTime.ToUniversalTime().Ticks - j["start"].GetValue<long>()) < TimeSpan.TicksPerSecond * 2)
                agent = p;
            else Util.TryDelete(PidFile);
        }
        catch { Util.TryDelete(PidFile); }
    }

    bool NeedAgent => Claimed && App.Servers.All.Any(s => s.Config.NetworkMode == "playit" && s.IsRunning);

    async Task MonitorLoopAsync()
    {
        while (true)
        {
            try
            {
                if (NeedAgent) EnsureAgentRunning();
                if (Claimed && (NeedAgent || DateTime.UtcNow - runDataAt > TimeSpan.FromMinutes(10)))
                {
                    await RefreshRunDataAsync();
                    UpdateServerAddresses();
                }
            }
            catch (Exception ex) { lastError = ex.Message; }
            await Task.Delay(TimeSpan.FromSeconds(NeedAgent ? 15 : 60));
        }
    }

    // ------------------------------------------------------------------ API

    async Task<JsonNode> CallAsync(string path, object body, bool auth = true)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, ApiBase + path)
        {
            Content = JsonContent.Create(body ?? new { }),
        };
        if (auth)
        {
            if (!Claimed) throw new UserException("playit.gg is not connected yet.");
            req.Headers.TryAddWithoutValidation("Authorization", "Agent-Key " + secret);
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var res = await Util.Http.SendAsync(req, cts.Token);
        string text = await res.Content.ReadAsStringAsync(cts.Token);
        if ((int)res.StatusCode == 429) throw new UserException("playit.gg says: too many requests. Wait a minute and try again.");
        JsonNode j;
        try { j = Json.Parse(text); }
        catch { throw new UserException($"playit.gg answered unexpectedly ({(int)res.StatusCode})."); }
        string status = j.Str("status");
        if (status == "success") return j["data"];
        if (status == "fail") throw new PlayitException(j["data"] is JsonValue v ? v.ToString() : j["data"]?.ToJsonString() ?? "fail");
        var data = j["data"];
        string msg = data?.Str("message") ?? data?.Str("type") ?? text;
        if (msg is "InvalidAgentKey" or "AgentDisabled") throw new UserException("playit.gg does not accept the saved key any more. Use 'Reset' and connect again.");
        throw new UserException("playit.gg error: " + msg);
    }

    public async Task<JsonNode> RefreshRunDataAsync()
    {
        runData = await CallAsync("/v1/agents/rundata", new { });
        runDataAt = DateTime.UtcNow;
        string agentId = runData.Str("agent_id");
        string acct = runData["permissions"]?.Str("account_status");
        if (agentId != SettingsStore.Current.Playit.AgentId || acct != SettingsStore.Current.Playit.AccountStatus)
            SettingsStore.Update(s => { s.Playit.AgentId = agentId; s.Playit.AccountStatus = acct; });
        lastError = null;
        return runData;
    }

    static string LocalPort(JsonNode tunnel) =>
        tunnel?["agent_config"]?["fields"]?.AsArray().FirstOrDefault(f => f.Str("name") == "local_port")?.Str("value");

    void UpdateServerAddresses()
    {
        if (runData == null) return;
        var tunnels = runData["tunnels"]?.AsArray() ?? new JsonArray();
        foreach (var s in App.Servers.All.Where(x => x.Config.NetworkMode == "playit"))
        {
            var t = tunnels.FirstOrDefault(x => x.Str("id") == s.Config.PlayitTunnelId)
                    ?? tunnels.FirstOrDefault(x => LocalPort(x) == s.Port.ToString() && (x.Str("tunnel_type") ?? "minecraft-java") == "minecraft-java");
            if (t == null) continue;
            string addr = t.Str("display_address");
            if (addr != s.Config.PlayitAddress || t.Str("id") != s.Config.PlayitTunnelId)
            {
                s.Config.PlayitAddress = addr;
                s.Config.PlayitTunnelId = t.Str("id");
                s.SaveConfig();
                s.BroadcastStatus();
            }
        }
    }

    public object Status()
    {
        var tunnels = runData?["tunnels"]?.AsArray().Select(t => new
        {
            id = t.Str("id"),
            name = t.Str("name"),
            address = t.Str("display_address"),
            type = t.Str("tunnel_type_display") ?? t.Str("tunnel_type"),
            localPort = LocalPort(t),
            disabled = t.Str("disabled_reason"),
        }).ToList();
        var pending = runData?["pending"]?.AsArray().Select(t => new { id = t.Str("id"), name = t.Str("name"), status = t.Str("status_msg") }).ToList();
        var notices = runData?["notices"]?.AsArray().Select(n => new { priority = n.Str("priority"), message = n.Str("message"), link = n.Str("resolve_link") }).ToList();
        return new
        {
            installed = Installed,
            claimed = Claimed,
            agentRunning = AgentRunning,
            agentId = SettingsStore.Current.Playit.AgentId,
            accountStatus = runData?["permissions"]?.Str("account_status") ?? SettingsStore.Current.Playit.AccountStatus,
            claim = claim == null ? null : new { claim.Code, claim.Url, claim.State, claim.Error },
            tunnels,
            pending,
            notices,
            error = lastError,
        };
    }

    void Broadcast() => App.Events.Broadcast("playit", Status());

    // ------------------------------------------------------------------ claim

    /// <summary>Starts the one-time approval and returns the playit.gg page the user must open.</summary>
    public string StartClaim()
    {
        if (!Installed) throw new UserException("The playit agent is missing from the app's resources folder.");
        if (claim != null && claim.State is "starting" or "waitingForUserVisit" or "waitingForUser" && DateTime.Now - claim.Started < TimeSpan.FromMinutes(15))
            return claim.Url;
        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        claim = new ClaimState { Code = code, Url = "https://playit.gg/claim/" + code };
        var c = claim;
        _ = Task.Run(() => ClaimLoopAsync(c));
        Broadcast();
        return c.Url;
    }

    public void CancelClaim()
    {
        if (claim != null && claim.State != "done") claim.State = "cancelled";
        Broadcast();
    }

    async Task ClaimLoopAsync(ClaimState c)
    {
        try
        {
            var deadline = DateTime.Now.AddMinutes(20);
            while (claim == c && c.State != "cancelled")
            {
                if (DateTime.Now > deadline) { c.State = "expired"; Broadcast(); return; }
                string setup;
                try
                {
                    var r = await CallAsync("/claim/setup", new { code = c.Code, agent_type = "self-managed", version = AgentVersion }, auth: false);
                    setup = r?.ToString();
                }
                catch (PlayitException ex) { c.State = "error"; c.Error = ex.Message; Broadcast(); return; }
                catch (Exception ex) { c.Error = ex.Message; await Task.Delay(3000); continue; }
                string state = setup switch
                {
                    "WaitingForUserVisit" => "waitingForUserVisit",
                    "WaitingForUser" => "waitingForUser",
                    "UserAccepted" => "accepted",
                    "UserRejected" => "rejected",
                    _ => c.State,
                };
                if (state != c.State) { c.State = state; Broadcast(); }
                if (state == "rejected") return;
                if (state == "accepted") break;
                await Task.Delay(1500);
            }
            if (claim != c || c.State == "cancelled") return;
            string key = null;
            for (int i = 0; i < 30 && key == null; i++)
            {
                try
                {
                    var r = await CallAsync("/claim/exchange", new { code = c.Code }, auth: false);
                    key = r?.Str("secret_key");
                }
                catch (PlayitException) { await Task.Delay(1500); }
            }
            if (key == null) { c.State = "error"; c.Error = "playit.gg did not hand out the key. Try again."; Broadcast(); return; }
            SaveSecret(key);
            c.State = "done";
            PopupForm.CloseAll();
            await RefreshRunDataAsync();
            Broadcast();
            App.Events.Broadcast("toast", new { kind = "success", title = "playit.gg connected!", text = "Your servers can now get a public address." });
            foreach (var s in App.Servers.All.Where(x => x.Config.NetworkMode == "playit"))
            {
                try { await EnsureTunnelAsync(s); } catch (Exception ex) { Log.Warn("playit tunnel: " + ex.Message); }
            }
        }
        catch (Exception ex)
        {
            c.State = "error";
            c.Error = ex.Message;
            Broadcast();
        }
    }

    void SaveSecret(string key)
    {
        secret = key.Trim();
        Directory.CreateDirectory(Paths.PlayitData);
        Util.WriteAllTextAtomic(SecretFile, $"secret_key = \"{secret}\"\n");
    }

    public async Task ResetAsync()
    {
        StopAgent();
        secret = null;
        runData = null;
        claim = null;
        Util.TryDelete(SecretFile);
        SettingsStore.Update(s => { s.Playit.AgentId = null; s.Playit.AccountStatus = null; });
        foreach (var s in App.Servers.All)
        {
            if (s.Config.PlayitTunnelId == null && s.Config.PlayitAddress == null) continue;
            s.Config.PlayitTunnelId = null;
            s.Config.PlayitAddress = null;
            s.SaveConfig();
            s.BroadcastStatus();
        }
        Broadcast();
        await Task.CompletedTask;
    }

    public async Task<string> GuestLoginUrlAsync()
    {
        var r = await CallAsync("/login/guest", new { });
        string key = r?.Str("session_key") ?? throw new UserException("Could not create a login link.");
        return "https://playit.gg/login/guest-account/" + key;
    }

    // ------------------------------------------------------------------ tunnels

    static string TunnelName(ServerInstance s)
    {
        var ascii = new string((s.Config.Name ?? "Server").Where(ch => ch >= 32 && ch < 127).ToArray()).Trim();
        if (ascii.Length == 0) ascii = "Server";
        string n = "MC " + ascii;
        return n.Length > 30 ? n[..30] : n;
    }

    public async Task<string> EnsureTunnelAsync(ServerInstance s)
    {
        if (!Claimed) throw new UserException("Connect playit.gg first (Network page).");
        await tunnelGate.WaitAsync();
        try
        {
            if (s.IsRunning) EnsureAgentRunning();
            var rd = await RefreshRunDataAsync();
            string agentId = rd.Str("agent_id");
            string port = s.Port.ToString();
            var tunnels = rd["tunnels"]?.AsArray() ?? new JsonArray();
            var existing = tunnels.FirstOrDefault(t => t.Str("id") == s.Config.PlayitTunnelId)
                           ?? tunnels.FirstOrDefault(t => LocalPort(t) == port && (t.Str("tunnel_type") ?? "minecraft-java") == "minecraft-java");
            if (existing != null)
            {
                if (LocalPort(existing) != port && OtherRunningUser(s, existing) is ServerInstance other)
                    throw new UserException(InUse(other));
                if (existing.Str("name") != TunnelName(s))
                {
                    try { await CallAsync("/tunnels/rename", new { tunnel_id = existing.Str("id"), name = TunnelName(s) }); } catch { }
                }
                if (LocalPort(existing) != port)
                {
                    await CallAsync("/v1/tunnels/config", new
                    {
                        tunnel_id = existing.Str("id"),
                        new_agent_id = (string)null,
                        new_config = new { fields = new object[] { new { name = "local_ip", value = "127.0.0.1" }, new { name = "local_port", value = port } } },
                    });
                }
                return SaveAddress(s, existing.Str("id"), existing.Str("display_address"));
            }
            var myPending = rd["pending"]?.AsArray().FirstOrDefault(p => p.Str("id") == s.Config.PlayitTunnelId);
            if (Stuck(myPending)) return await GiveUpAndShareAsync(s, rd, myPending);
            bool pendingAlready = myPending != null;
            string id = s.Config.PlayitTunnelId;
            if (!pendingAlready)
            {
                try
                {
                    // playit's /v1/tunnels/create started rejecting every body ("failed to parse body") in Nov 2026,
                    // so use the older endpoint first and only fall back to v1.
                    JsonNode created;
                    try
                    {
                        created = await CallAsync("/tunnels/create", new
                        {
                            name = TunnelName(s),
                            tunnel_type = "minecraft-java",
                            port_type = "tcp",
                            port_count = 1,
                            origin = new { type = "agent", data = new { agent_id = agentId, local_ip = "127.0.0.1", local_port = s.Port } },
                            enabled = true,
                            alloc = (object)null,
                            firewall_id = (string)null,
                            proxy_protocol = (string)null,
                        });
                    }
                    catch (UserException ex) when (ex.Message.Contains("parse"))
                    {
                        created = await CallAsync("/v1/tunnels/create", new
                        {
                            ports = new { type = "tunnel-type", details = "minecraft-java" },
                            origin = new
                            {
                                type = "agent",
                                data = new
                                {
                                    agent_id = agentId,
                                    config = new { fields = new object[] { new { name = "local_ip", value = "127.0.0.1" }, new { name = "local_port", value = port } } },
                                },
                            },
                            enabled = true,
                            alloc = (object)null,
                            name = TunnelName(s),
                            firewall_id = (string)null,
                        });
                    }
                    id = created?.Str("id");
                }
                catch (PlayitException ex)
                {
                    if (ex.Message is "AccountPortLimitReached" or "RequiresPlayitPremium")
                        return await ShareTunnelAsync(s, rd, "your free playit.gg account has no tunnels left");
                    throw new UserException(ex.Message switch
                    {
                        "RequiresVerifiedAccount" => "playit.gg needs a verified account for this. Open your playit account and verify your email.",
                        "AccountPortLimitReached" or "RequiresPlayitPremium" => "Your free playit.gg account has no free tunnels left. Delete an old tunnel on playit.gg.",
                        _ => "playit.gg could not create the tunnel: " + ex.Message,
                    });
                }
                s.Config.PlayitTunnelId = id;
                s.SaveConfig();
                s.AddSystemLine("playit.gg: tunnel created, waiting for an address...");
            }
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(2000);
                rd = await RefreshRunDataAsync();
                var t = rd["tunnels"]?.AsArray().FirstOrDefault(x => x.Str("id") == id);
                if (t != null && !string.IsNullOrEmpty(t.Str("display_address")))
                    return SaveAddress(s, id, t.Str("display_address"));
                var pend = rd["pending"]?.AsArray().FirstOrDefault(x => x.Str("id") == id);
                if (Stuck(pend)) return await GiveUpAndShareAsync(s, rd, pend);
            }
            throw new UserException("playit.gg is still preparing the tunnel. The address will appear automatically in a minute.");
        }
        finally
        {
            tunnelGate.Release();
            Broadcast();
        }
    }

    /// <summary>playit keeps a tunnel "pending" with a message when it can't set it up (e.g. free account over its limit).</summary>
    static bool Stuck(JsonNode pending)
    {
        string m = pending?.Str("status_msg");
        return !string.IsNullOrEmpty(m) && System.Text.RegularExpressions.Regex.IsMatch(m, "limit|premium|verif|not allowed|disabled", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    static ServerInstance OtherRunningUser(ServerInstance s, JsonNode tunnel) =>
        App.Servers.All.FirstOrDefault(x => x != s && x.IsRunning && x.Config.NetworkMode == "playit" && x.Port.ToString() == LocalPort(tunnel));

    static string InUse(ServerInstance other) =>
        $"Your free playit.gg account has only one tunnel, and \"{other.Config.Name}\" is using it right now. Stop that server, then this one takes the tunnel over (same address).";

    async Task<string> GiveUpAndShareAsync(ServerInstance s, JsonNode rd, JsonNode pending)
    {
        string why = pending.Str("status_msg");
        await DeleteTunnelAsync(pending.Str("id"));
        if (s.Config.PlayitTunnelId == pending.Str("id")) { s.Config.PlayitTunnelId = null; s.SaveConfig(); }
        if (why.Contains("verif", StringComparison.OrdinalIgnoreCase))
            throw new UserException("playit.gg needs a verified account for this. Open your playit account and verify your email.");
        return await ShareTunnelAsync(s, rd, why);
    }

    /// <summary>Free playit accounts have a tunnel limit, so servers share one tunnel: it points at whichever server is started.</summary>
    async Task<string> ShareTunnelAsync(ServerInstance s, JsonNode rd, string why)
    {
        var tunnels = (rd["tunnels"]?.AsArray() ?? new JsonArray()).Where(t => (t.Str("tunnel_type") ?? "minecraft-java") == "minecraft-java").ToList();
        if (tunnels.Count == 0)
            throw new UserException("playit.gg could not make a tunnel (" + why + "). Delete unused tunnels on playit.gg and try again.");
        var free = tunnels.FirstOrDefault(t => OtherRunningUser(s, t) == null);
        if (free == null) throw new UserException(InUse(OtherRunningUser(s, tunnels[0])));
        string port = s.Port.ToString();
        if (LocalPort(free) != port)
            await CallAsync("/v1/tunnels/config", new
            {
                tunnel_id = free.Str("id"),
                new_agent_id = (string)null,
                new_config = new { fields = new object[] { new { name = "local_ip", value = "127.0.0.1" }, new { name = "local_port", value = port } } },
            });
        s.AddSystemLine("playit.gg: your free account has room for one tunnel, so your servers share it. It always points at the server that is running.");
        return SaveAddress(s, free.Str("id"), free.Str("display_address"));
    }

    string SaveAddress(ServerInstance s, string id, string address)
    {
        bool changed = s.Config.PlayitAddress != address || s.Config.PlayitTunnelId != id;
        s.Config.PlayitTunnelId = id;
        s.Config.PlayitAddress = address;
        s.SaveConfig();
        if (changed)
        {
            s.AddSystemLine($"playit.gg address: {address}");
            s.BroadcastStatus();
            _ = App.Dns.UpdateAsync(false);
        }
        return address;
    }

    public async Task DeleteTunnelAsync(string tunnelId)
    {
        if (!Claimed || string.IsNullOrEmpty(tunnelId)) return;
        try { await CallAsync("/tunnels/delete", new { tunnel_id = tunnelId }); }
        catch (Exception ex) { Log.Warn("playit delete tunnel: " + ex.Message); }
    }

    public async Task OnServerStartingAsync(ServerInstance s)
    {
        if (!Claimed)
        {
            s.AddSystemLine("playit.gg is not connected yet - open the Connect tab to set it up.", true);
            return;
        }
        try
        {
            EnsureAgentRunning();
            await EnsureTunnelAsync(s);
        }
        catch (Exception ex) { s.AddSystemLine("playit.gg: " + ex.Message, true); }
    }

    // ------------------------------------------------------------------ agent process

    public void EnsureAgentRunning()
    {
        if (AgentRunning || !Installed || !Claimed) return;
        try
        {
            if (!File.Exists(SecretFile)) SaveSecret(secret);
            var psi = new ProcessStartInfo(Paths.PlayitExe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Paths.PlayitData,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
            };
            psi.ArgumentList.Add("--secret-path");
            psi.ArgumentList.Add(SecretFile);
            psi.ArgumentList.Add("--socket-path");
            psi.ArgumentList.Add(PipePath);
            psi.ArgumentList.Add("-l");
            psi.ArgumentList.Add(AgentLog);
            agent = Process.Start(psi);
            if (agent != null)
            {
                File.WriteAllText(PidFile, JsonSerializer.Serialize(new { pid = agent.Id, start = agent.StartTime.ToUniversalTime().Ticks }));
                Log.Info("playit agent started (pid " + agent.Id + ")");
                Broadcast();
            }
        }
        catch (Exception ex)
        {
            lastError = "Could not start the playit agent: " + ex.Message;
            Log.Error("playit agent start failed", ex);
        }
    }

    public void StopAgent()
    {
        try { if (AgentRunning) agent.Kill(true); } catch { }
        agent = null;
        Util.TryDelete(PidFile);
    }

    public string AgentLogTail(int lines = 60)
    {
        try
        {
            if (!File.Exists(AgentLog)) return "";
            using var fs = new FileStream(AgentLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(Math.Max(0, fs.Length - 20000), SeekOrigin.Begin);
            var text = new StreamReader(fs).ReadToEnd();
            var ls = Util.StripAnsi(text).Replace("\r", "").Split('\n');
            return string.Join("\n", ls.Skip(Math.Max(0, ls.Length - lines)));
        }
        catch { return ""; }
    }
}
