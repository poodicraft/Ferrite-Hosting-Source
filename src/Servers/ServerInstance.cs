using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McHost;

public enum ServerStatus { Stopped, Starting, Running, Stopping, Crashed, Installing }

public sealed class ConsoleLine
{
    public long N { get; set; }   // line number
    public long T { get; set; }   // unix ms
    public string S { get; set; } // text (may contain ANSI / § codes)
    public int L { get; set; }    // 0 info, 1 warn, 2 error, 3 command, 4 app message, 5 command reply
}

public sealed class OnlinePlayer
{
    public string Name { get; set; }
    public string Uuid { get; set; }
    public DateTime Since { get; set; } = DateTime.Now;
}

public sealed class InstallState
{
    public string Step { get; set; }
    public double Percent { get; set; }
}

public sealed class ServerInstance
{
    public const string ConfigFileName = "mcsh-server.json";
    const string PidFileName = "mcsh-server.pid";
    const int MaxConsoleLines = 5000;

    public ServerConfig Config { get; }
    public string Folder { get; private set; }
    public ServerStatus Status { get; private set; } = ServerStatus.Stopped;
    public string StatusText { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public double Cpu { get; private set; }
    public long Ram { get; private set; }
    public double? Tps { get; private set; }
    public double? Mspt { get; private set; }
    public string LastError { get; private set; }
    public bool Detached { get; private set; }
    public bool RconReady { get; private set; }
    public InstallState Install { get; set; }
    public readonly ConcurrentDictionary<string, OnlinePlayer> Online = new(StringComparer.OrdinalIgnoreCase);
    public readonly ConcurrentDictionary<string, string> KnownUuids = new(StringComparer.OrdinalIgnoreCase);

    readonly List<ConsoleLine> lines = new();
    readonly List<ConsoleLine> pending = new();
    readonly object consoleLock = new();
    long lineNo;
    readonly List<object[]> history = new();   // [t, cpu, ramMb, players]

    Process proc;
    StreamWriter stdin;
    readonly RconClient rcon = new();
    readonly SemaphoreSlim life = new(1, 1);
    CancellationTokenSource runCts;
    Timer flushTimer, statsTimer;
    TimeSpan lastCpu;
    DateTime lastCpuAt;
    bool stopRequested, restartRequested, reachedRunning;
    readonly List<DateTime> crashes = new();
    LogTailer tailer;
    PropertiesFile propsCache;
    DateTime propsStamp;

    public ServerInstance(ServerConfig cfg, string folder)
    {
        Config = cfg;
        Folder = folder;
        if (cfg.InstallState == "installing") { Status = ServerStatus.Installing; }
    }

    public string ConfigPath => Path.Combine(Folder, ConfigFileName);
    public string PropertiesPath => Path.Combine(Folder, "server.properties");
    public bool IsActive => Status is ServerStatus.Starting or ServerStatus.Running or ServerStatus.Stopping;
    public bool IsRunning => proc != null && !SafeHasExited(proc);

    public void SaveConfig()
    {
        try { Json.WriteFile(ConfigPath, Config); }
        catch (Exception ex) { Log.Error("Saving server config failed", ex); }
    }

    public void MoveTo(string newFolder) { Folder = newFolder; }

    // ---------------------------------------------------------------- properties

    public PropertiesFile Props()
    {
        try
        {
            var stamp = File.Exists(PropertiesPath) ? File.GetLastWriteTimeUtc(PropertiesPath) : DateTime.MinValue;
            if (propsCache == null || stamp != propsStamp)
            {
                propsCache = PropertiesFile.Load(PropertiesPath);
                propsStamp = stamp;
            }
        }
        catch { propsCache ??= new PropertiesFile(); }
        return propsCache;
    }

    public void InvalidateProps() => propsCache = null;

    public int Port => Props().GetInt("server-port", 25565);
    public string LevelName => Props().Get("level-name", "world") is { Length: > 0 } n ? n : "world";
    public string WorldPath => Util.SafeJoin(Folder, LevelName);

    /// <summary>Makes sure RCON is on (the app uses it for live player data) without bothering ops in chat.</summary>
    public void EnsureRconProps()
    {
        var p = PropertiesFile.Load(PropertiesPath);
        bool changed = false;
        void Set(string k, string v) { if (p.Get(k) != v) { p.Set(k, v); changed = true; } }
        // Plugins and mods open their own ports (resource pack, web map, voice chat...) only after this
        // check, so a port that is free now can still be taken a moment later: stay off all of them.
        var addonPorts = RconAvoidPorts();
        if (Config.RconPort <= 0) { Config.RconPort = App.Servers.SuggestRconPort(this, addonPorts); SaveConfig(); }
        if (string.IsNullOrEmpty(Config.RconPassword)) { Config.RconPassword = Util.RandomSecret(16); SaveConfig(); }
        int gamePort = p.GetInt("server-port", 25565);
        bool addonClash = addonPorts.Contains(Config.RconPort);
        if (Config.RconPort == gamePort
            || addonClash
            || App.Servers.All.Any(s => s != this && (s.Port == Config.RconPort || (s.IsActive && s.Config.RconPort == Config.RconPort)))
            || !Util.IsPortFree(Config.RconPort))
        {
            int old = Config.RconPort;
            Config.RconPort = App.Servers.SuggestRconPort(this, addonPorts);
            SaveConfig();
            if (addonClash) AddSystemLine($"A plugin, mod or forwarded port on this server uses port {old}, so the app now talks to the server on port {Config.RconPort}.");
        }
        Set("enable-rcon", "true");
        Set("rcon.port", Config.RconPort.ToString());
        Set("rcon.password", Config.RconPassword);
        Set("broadcast-rcon-to-ops", "false");
        if (changed) { p.Save(PropertiesPath); InvalidateProps(); }
    }

    static readonly Regex PortSettingRe = new(@"^[ \t]*[""']?([A-Za-z0-9_.\-]*port[A-Za-z0-9_.\-]*)[""']?[ \t]*[:=][ \t]*[""']?(\d{4,5})(?![\d.])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    static readonly HashSet<string> AddonConfigExts = new(StringComparer.OrdinalIgnoreCase)
        { ".yml", ".yaml", ".properties", ".json", ".json5", ".toml", ".conf", ".hocon", ".cfg", ".ini", ".txt" };
    // Folders with player data, downloads and web files, not settings.
    static readonly HashSet<string> AddonDataDirs = new(StringComparer.OrdinalIgnoreCase)
        { "userdata", "players", "playerdata", "data", "cache", "logs", "libs", "lib", "libraries", "web", "lang", "languages",
          "translations", "locale", "locales", "backups", "storage", "schematics", "skins", "worlds" };

    /// <summary>Ports RCON must stay off: the ones plugins and mods use, and the ones this server opens on
    /// the router (RCON must never be reachable from the internet).</summary>
    HashSet<int> RconAvoidPorts()
    {
        var set = AddonPorts();
        foreach (var x in Config.UpnpExtraPorts ?? new()) set.Add(x.Port);
        return set;
    }

    /// <summary>Ports this server's plugins and mods are set to open themselves (resource pack, web map,
    /// voice chat, stats page...), read from their config files.</summary>
    public HashSet<int> AddonPorts()
    {
        var ports = new HashSet<int>();
        int budget = 800;
        void Scan(string dir, int depth)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (!AddonConfigExts.Contains(Path.GetExtension(f))) continue;
                    if (--budget < 0) return;
                    try
                    {
                        if (new FileInfo(f).Length > 256 * 1024) continue;
                        foreach (Match m in PortSettingRe.Matches(File.ReadAllText(f)))
                        {
                            // a plugin that connects to the server's RCON names the app's own port: not a clash
                            if (m.Groups[1].Value.Contains("rcon", StringComparison.OrdinalIgnoreCase)) continue;
                            if (int.TryParse(m.Groups[2].Value, out int port) && port is >= 1024 and <= 65535) ports.Add(port);
                        }
                    }
                    catch { }
                }
                if (depth > 0)
                    foreach (var d in Directory.EnumerateDirectories(dir))
                        if (budget > 0 && !AddonDataDirs.Contains(Path.GetFileName(d))) Scan(d, depth - 1);
            }
            catch { }
        }
        foreach (var sub in new[] { "plugins", "config", "mods" })
        {
            var dir = Path.Combine(Folder, sub);
            if (Directory.Exists(dir)) Scan(dir, 2);
        }
        return ports;
    }

    // Minecraft's own warning (the line itself, not chat that quotes it), printed while the server starts.
    static readonly Regex RconFailRe = new(@"^Unable to initiali[sz]e RCON on \S*:(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Minecraft couldn't open the app's RCON port: a plugin or another program took it after the
    /// start check. Pick a free one for the next start and tell the user one restart finishes the fix.</summary>
    void OnRconPortTaken(int port)
    {
        if (port != Config.RconPort) return;   // an old log line, or already moved
        var avoid = RconAvoidPorts();
        avoid.Add(port);
        Config.RconPort = App.Servers.SuggestRconPort(this, avoid);
        SaveConfig();
        AddSystemLine($"Port {port}, which the app uses to talk to this server, is taken by a plugin or another program, so command answers and live info can't show until the server restarts. The app will use port {Config.RconPort} from the next start.", true);
        App.Events.Broadcast("toast", new { kind = "info", title = $"Restart {Config.Name} once",
            text = $"A plugin or program took port {port}, which the app uses to talk to the server. The app moved to port {Config.RconPort}: restart the server to finish." });
    }

    // ---------------------------------------------------------------- console

    public List<ConsoleLine> GetConsole(long after = 0, int max = 2000)
    {
        lock (consoleLock)
        {
            var res = lines.Where(l => l.N > after).ToList();
            return res.Count > max ? res.GetRange(res.Count - max, max) : res;
        }
    }

    public void AddLine(string text, int level)
    {
        if (text == null) return;
        var l = new ConsoleLine { N = Interlocked.Increment(ref lineNo), T = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), S = text, L = level };
        lock (consoleLock)
        {
            lines.Add(l);
            if (lines.Count > MaxConsoleLines + 500) lines.RemoveRange(0, lines.Count - MaxConsoleLines);
            pending.Add(l);
        }
        EnsureFlushTimer();
    }

    public void AddSystemLine(string text, bool error = false) => AddLine("[Ferrite Hosting] " + text, error ? 2 : 4);

    public void ClearConsole()
    {
        lock (consoleLock) { lines.Clear(); pending.Clear(); }
        App.Events.Broadcast("console.clear", new { id = Config.Id });
    }

    void EnsureFlushTimer()
    {
        if (flushTimer != null) return;
        lock (consoleLock)
        {
            flushTimer ??= new Timer(_ => FlushConsole(), null, 120, 120);
        }
    }

    void FlushConsole()
    {
        List<ConsoleLine> batch;
        lock (consoleLock)
        {
            if (pending.Count == 0) return;
            batch = new List<ConsoleLine>(pending);
            pending.Clear();
        }
        App.Events.Broadcast("console", new { id = Config.Id, lines = batch });
    }

    // ---------------------------------------------------------------- status

    void SetStatus(ServerStatus s, string text = null)
    {
        Status = s;
        StatusText = text;
        BroadcastStatus();
    }

    public void SetStatusText(string text)
    {
        StatusText = text;
        BroadcastStatus();
    }

    public void BroadcastStatus() => App.Events.Broadcast("server", Snapshot());

    public void SetInstalling(string step, double pct)
    {
        Install = new InstallState { Step = step, Percent = Math.Round(Math.Clamp(pct, 0, 1) * 100, 1) };
        if (Status != ServerStatus.Installing) Status = ServerStatus.Installing;
        App.Events.Broadcast("install", new { id = Config.Id, step, percent = Install.Percent });
    }

    public void FinishInstall(bool ok, string error = null)
    {
        Install = null;
        Config.InstallState = ok ? "ready" : "failed";
        Config.InstallError = error;
        SaveConfig();
        Status = ServerStatus.Stopped;
        BroadcastStatus();
    }

    public object Snapshot()
    {
        var p = Props();
        var type = ServerTypes.Get(Config.Type);
        string iconFile = Path.Combine(Folder, "server-icon.png");
        long iconStamp = File.Exists(iconFile) ? File.GetLastWriteTimeUtc(iconFile).Ticks : 0;
        bool launchOk = Config.Launch?.Kind == "argsfile"
            ? File.Exists(Path.Combine(Folder, Config.Launch.ArgsFile ?? "-"))
            : File.Exists(Path.Combine(Folder, Config.Launch?.Jar ?? "server.jar"));
        return new
        {
            iconStamp,
            launchMissing = Config.InstallState == "ready" && !launchOk,
            id = Config.Id,
            name = Config.Name,
            type = Config.Type,
            typeName = type?.Name ?? Config.Type,
            addons = type?.Addons,
            mcVersion = Config.McVersion,
            loaderVersion = Config.LoaderVersion,
            folder = Folder,
            icon = Config.Icon,
            color = Config.Color,
            hasServerIcon = File.Exists(Path.Combine(Folder, "server-icon.png")),
            status = Status,
            statusText = StatusText,
            installState = Config.InstallState,
            installError = Config.InstallError,
            install = Install,
            port = p.GetInt("server-port", 25565),
            maxPlayers = p.GetInt("max-players", 20),
            motd = p.Get("motd", "A Minecraft Server"),
            gamemode = p.Get("gamemode", "survival"),
            difficulty = p.Get("difficulty", "easy"),
            onlineMode = p.GetBool("online-mode", true),
            whitelist = p.GetBool("white-list", false),
            players = Online.Values.OrderBy(o => o.Since).Select(o => new { name = o.Name, uuid = o.Uuid, since = o.Since }).ToList(),
            cpu = Math.Round(Cpu, 1),
            ram = Ram,
            memoryMb = Config.MemoryMb,
            startedAt = StartedAt,
            tps = Tps,
            mspt = Mspt,
            detached = Detached,
            rconReady = RconReady,
            lastError = LastError,
            networkMode = Config.NetworkMode,
            playitAddress = Config.PlayitAddress,
            autoRestart = Config.AutoRestart,
            autoStart = Config.AutoStart,
            javaVersion = Config.JavaVersion,
            createdAt = Config.CreatedAt,
            lastStarted = Config.LastStarted,
        };
    }

    public List<object[]> History()
    {
        lock (history) return new List<object[]>(history);
    }

    // ---------------------------------------------------------------- lifecycle

    public async Task StartAsync()
    {
        await life.WaitAsync();
        try
        {
            if (IsRunning || Status is ServerStatus.Starting or ServerStatus.Running or ServerStatus.Stopping) return;
            if (Config.InstallState != "ready") throw new UserException("This server is not installed yet.");
            stopRequested = false;
            restartRequested = false;
            reachedRunning = false;
            LastError = null;
            Tps = null; Mspt = null;
            Detached = false;
            SetStatus(ServerStatus.Starting, "Preparing...");
            AddSystemLine($"Starting {Config.Name}...");

            EnsureEula();
            EnsureRconProps();
            int port = Port;
            var other = App.Servers.All.FirstOrDefault(s => s != this && s.IsActive && s.Port == port);
            if (other != null) throw new UserException($"Port {port} is already used by \"{other.Config.Name}\". Stop it or change this server's port in Settings.");
            if (!Util.IsPortFree(port)) throw new UserException($"Port {port} is already used by another program. Change the port in Settings (for example {port + 1}).");

            runCts = new CancellationTokenSource();
            string java = await App.Java.ResolveForServerAsync(Config, (s, p) => SetStatusText($"{s} {(p >= 0 ? Math.Round(p * 100) + "%" : "")}"), runCts.Token);
            var args = BuildArgs();
            AddSystemLine($"Java: {java}");

            var psi = new ProcessStartInfo(java)
            {
                WorkingDirectory = Folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                StandardInputEncoding = new UTF8Encoding(false),
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) OnOutput(e.Data, false); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) OnOutput(e.Data, true); };
            p.Exited += (_, _) => OnExited(p);
            if (!p.Start()) throw new UserException("Java could not be started.");
            proc = p;
            stdin = p.StandardInput;
            stdin.AutoFlush = true;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            StartedAt = DateTime.Now;
            WritePidFile(p);
            SetStatus(ServerStatus.Starting, "Loading world...");
            Config.LastStarted = DateTime.Now;
            SaveConfig();
            StartMonitors();
            if (Config.NetworkMode == "upnp") _ = App.Network.EnsureUpnpForServerAsync(this);
            if (Config.NetworkMode == "playit") _ = App.Playit.OnServerStartingAsync(this);
        }
        catch (Exception ex)
        {
            LastError = ex is UserException ? ex.Message : "Could not start: " + ex.Message;
            AddSystemLine(LastError, true);
            CleanupAfterExit();
            SetStatus(ServerStatus.Stopped);
            if (ex is not UserException) Log.Error("Start failed", ex);
            throw ex is UserException ? ex : new UserException(LastError);
        }
        finally
        {
            life.Release();
        }
    }

    void EnsureEula()
    {
        string eula = Path.Combine(Folder, "eula.txt");
        if (!File.Exists(eula) || !Regex.IsMatch(File.ReadAllText(eula), @"eula\s*=\s*true", RegexOptions.IgnoreCase))
            throw new UserException("You need to accept the Minecraft EULA first (Settings tab).");
    }

    public List<string> BuildArgs()
    {
        var a = new List<string>();
        foreach (var f in Config.Launch?.JvmArgsFiles ?? new List<string>())
        {
            var full = Path.Combine(Folder, f);
            if (File.Exists(full) && File.ReadAllLines(full).Any(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#")))
                a.Add("@" + f);
        }
        int max = Math.Max(512, Config.MemoryMb);
        int min = Math.Max(256, Math.Min(max, max / 2));
        a.Add($"-Xms{min}M");
        a.Add($"-Xmx{max}M");
        if (Config.OptimizedFlags) a.AddRange(OptimizedJvmFlags(max));
        a.AddRange(new[]
        {
            "-Dfile.encoding=UTF-8", "-Dstdout.encoding=UTF-8", "-Dstderr.encoding=UTF-8",
            "-Dsun.stdout.encoding=UTF-8", "-Dsun.stderr.encoding=UTF-8",
            "-Dterminal.jline=false", "-Dterminal.ansi=true", "-Dlog4j2.formatMsgNoLookups=true",
        });
        a.AddRange(SplitArgs(Config.JvmArgs));
        if (Config.Launch?.Kind == "argsfile" && !string.IsNullOrEmpty(Config.Launch.ArgsFile))
        {
            a.Add("@" + Config.Launch.ArgsFile);
        }
        else
        {
            a.Add("-jar");
            a.Add(Config.Launch?.Jar ?? "server.jar");
        }
        a.Add("nogui");
        return a;
    }

    static IEnumerable<string> OptimizedJvmFlags(int maxMb)
    {
        bool big = maxMb >= 12 * 1024;
        return new[]
        {
            "-XX:+UseG1GC", "-XX:+ParallelRefProcEnabled", "-XX:MaxGCPauseMillis=200", "-XX:+UnlockExperimentalVMOptions",
            "-XX:+DisableExplicitGC", $"-XX:G1NewSizePercent={(big ? 40 : 30)}", $"-XX:G1MaxNewSizePercent={(big ? 50 : 40)}",
            $"-XX:G1HeapRegionSize={(big ? "16M" : "8M")}", $"-XX:G1ReservePercent={(big ? 15 : 20)}", "-XX:G1HeapWastePercent=5",
            "-XX:G1MixedGCCountTarget=4", $"-XX:InitiatingHeapOccupancyPercent={(big ? 20 : 15)}", "-XX:G1MixedGCLiveThresholdPercent=90",
            "-XX:SurvivorRatio=32", "-XX:+PerfDisableSharedMem", "-XX:MaxTenuringThreshold=1",
        };
    }

    public static List<string> SplitArgs(string s)
    {
        var res = new List<string>();
        if (string.IsNullOrWhiteSpace(s)) return res;
        var sb = new StringBuilder();
        bool q = false;
        foreach (char c in s)
        {
            if (c == '"') { q = !q; continue; }
            if (char.IsWhiteSpace(c) && !q) { if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); } continue; }
            sb.Append(c);
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }

    void WritePidFile(Process p)
    {
        try
        {
            File.WriteAllText(Path.Combine(Folder, PidFileName), JsonSerializer.Serialize(new { pid = p.Id, start = p.StartTime.ToUniversalTime().Ticks }));
        }
        catch { }
    }

    /// <summary>Re-attaches to a server that kept running while the app was closed.</summary>
    public bool TryReattach()
    {
        string pidFile = Path.Combine(Folder, PidFileName);
        if (!File.Exists(pidFile)) return false;
        try
        {
            var j = Json.Parse(File.ReadAllText(pidFile));
            int pid = j["pid"].GetValue<int>();
            long start = j["start"].GetValue<long>();
            var p = Process.GetProcessById(pid);
            if (p.HasExited || Math.Abs(p.StartTime.ToUniversalTime().Ticks - start) > TimeSpan.TicksPerSecond * 2)
            {
                Util.TryDelete(pidFile);
                return false;
            }
            proc = p;
            stdin = null;
            Detached = true;
            stopRequested = false;
            reachedRunning = true;
            StartedAt = p.StartTime;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) => OnExited(p);
            runCts = new CancellationTokenSource();
            Status = ServerStatus.Running;
            AddSystemLine("Reconnected to the server that kept running in the background.");
            tailer = new LogTailer(Path.Combine(Folder, "logs", "latest.log"), line => OnOutput(line, false));
            tailer.Start(150);
            StartMonitors();
            _ = ConnectRconLoopAsync(runCts.Token);
            if (Config.NetworkMode == "playit") _ = App.Playit.OnServerStartingAsync(this);
            return true;
        }
        catch
        {
            Util.TryDelete(pidFile);
            return false;
        }
    }

    void StartMonitors()
    {
        lastCpu = TimeSpan.Zero;
        lastCpuAt = DateTime.UtcNow;
        statsTimer?.Dispose();
        statsTimer = new Timer(_ => SampleStats(), null, 1000, 2000);
    }

    void SampleStats()
    {
        var p = proc;
        if (p == null) return;
        try
        {
            p.Refresh();
            if (p.HasExited) return;
            var now = DateTime.UtcNow;
            var cpu = p.TotalProcessorTime;
            if (lastCpu != TimeSpan.Zero)
            {
                double ms = (now - lastCpuAt).TotalMilliseconds;
                Cpu = Math.Clamp((cpu - lastCpu).TotalMilliseconds / (ms * Environment.ProcessorCount) * 100.0, 0, 100);
            }
            lastCpu = cpu;
            lastCpuAt = now;
            Ram = p.WorkingSet64;
            lock (history)
            {
                history.Add(new object[] { DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Math.Round(Cpu, 1), Ram / (1024 * 1024), Online.Count });
                if (history.Count > 180) history.RemoveAt(0);
            }
            App.Events.Broadcast("stats", new
            {
                id = Config.Id,
                cpu = Math.Round(Cpu, 1),
                ram = Ram,
                players = Online.Count,
                tps = Tps,
                mspt = Mspt,
                t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            });
        }
        catch { }
    }

    // ---------------------------------------------------------------- output parsing

    static readonly Regex Prefix = new(@"^(?:\[[^\]]*\]\s*)+:\s?", RegexOptions.Compiled);
    static readonly Regex DoneRe = new(@"Done \(\d+[.,]?\d*s\)! For help, type", RegexOptions.Compiled);
    static readonly Regex JoinRe = new(@"^([A-Za-z0-9_.]{1,20})(?: \(formerly known as [^)]*\))? joined the game\s*$", RegexOptions.Compiled);
    static readonly Regex LeftRe = new(@"^([A-Za-z0-9_.]{1,20}) left the game\s*$", RegexOptions.Compiled);
    static readonly Regex LoggedInRe = new(@"^([A-Za-z0-9_.]{1,20})\[[^\]]*\] logged in with entity id", RegexOptions.Compiled);
    static readonly Regex LostConnRe = new(@"^([A-Za-z0-9_.]{1,20}) lost connection:", RegexOptions.Compiled);
    static readonly Regex UuidRe = new(@"UUID of player ([A-Za-z0-9_.]{1,20}) is ([0-9a-fA-F-]{32,36})", RegexOptions.Compiled);
    static readonly Regex ChatRe = new(@"^(?:\[Not Secure\] )?<([A-Za-z0-9_.]{1,20})> (.*)$", RegexOptions.Compiled);
    static readonly Regex LevelRe = new(@"^\[[^\]]*?(?:/|\s)(INFO|WARN|WARNING|ERROR|FATAL|SEVERE|DEBUG)\]", RegexOptions.Compiled);

    void OnOutput(string raw, bool isErr)
    {
        string plain = Util.StripAnsi(raw);
        if (plain.Contains("Thread RCON Client") || plain.Contains("Rcon issued server command")) return;
        int level = 0;
        var lm = LevelRe.Match(plain);
        if (lm.Success)
        {
            level = lm.Groups[1].Value switch { "WARN" or "WARNING" => 1, "ERROR" or "FATAL" or "SEVERE" => 2, _ => 0 };
        }
        else if (isErr) level = plain.Contains("Exception") || plain.TrimStart().StartsWith("at ") ? 2 : 1;
        AddLine(raw, level);
        try { ParseEvents(plain); } catch (Exception ex) { Log.Warn("Parse: " + ex.Message); }
    }

    void ParseEvents(string plain)
    {
        string msg = Prefix.Replace(plain, "", 1).Trim();
        if (Status == ServerStatus.Starting && DoneRe.IsMatch(plain))
        {
            reachedRunning = true;
            SetStatus(ServerStatus.Running);
            AddSystemLine("Server is online! Players can join now.");
            App.Events.Broadcast("ready", new { id = Config.Id, name = Config.Name });
            _ = ConnectRconLoopAsync(runCts?.Token ?? CancellationToken.None);
            if (Config.NetworkMode == "upnp") _ = App.Network.VerifyUpnpAsync(this);
            return;
        }
        Match m;
        if ((m = UuidRe.Match(plain)).Success)
        {
            KnownUuids[m.Groups[1].Value] = m.Groups[2].Value;
            return;
        }
        if ((m = JoinRe.Match(msg)).Success || (m = LoggedInRe.Match(msg)).Success)
        {
            string name = m.Groups[1].Value;
            if (!Online.ContainsKey(name))
            {
                KnownUuids.TryGetValue(name, out var uuid);
                Online[name] = new OnlinePlayer { Name = name, Uuid = uuid };
                App.Events.Broadcast("player", new { id = Config.Id, name, uuid, joined = true });
                BroadcastStatus();
            }
            return;
        }
        if ((m = LeftRe.Match(msg)).Success || (m = LostConnRe.Match(msg)).Success)
        {
            string name = m.Groups[1].Value;
            if (Online.TryRemove(name, out var op))
            {
                App.Events.Broadcast("player", new { id = Config.Id, name, uuid = op.Uuid, joined = false });
                BroadcastStatus();
            }
            return;
        }
        if ((m = ChatRe.Match(msg)).Success)
        {
            App.Events.Broadcast("chat", new { id = Config.Id, name = m.Groups[1].Value, text = m.Groups[2].Value });
            return;
        }
        if (msg.StartsWith("Stopping the server") || msg.StartsWith("Stopping server"))
        {
            if (Status == ServerStatus.Running || Status == ServerStatus.Starting) SetStatus(ServerStatus.Stopping);
            return;
        }
        if (Status == ServerStatus.Starting && (m = RconFailRe.Match(msg)).Success)
        {
            OnRconPortTaken(int.Parse(m.Groups[1].Value));
            return;
        }
        if (plain.Contains("FAILED TO BIND TO PORT"))
            LastError = $"Port {Port} is already in use. Change the server port in Settings.";
        else if (plain.Contains("You need to agree to the EULA"))
            LastError = "You need to accept the Minecraft EULA.";
        else if (plain.Contains("UnsupportedClassVersionError"))
            LastError = "This server needs a newer Java version. Pick 'Automatic' Java in Settings.";
        else if (plain.Contains("Invalid maximum heap size") || plain.Contains("Could not reserve enough space"))
            LastError = "Not enough memory for the RAM you picked. Lower the RAM in Settings.";
    }

    async Task ConnectRconLoopAsync(CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddSeconds(90);
        while (!ct.IsCancellationRequested && IsRunning && DateTime.UtcNow < until)
        {
            try
            {
                await rcon.ConnectAsync("127.0.0.1", Config.RconPort, Config.RconPassword, ct);
                RconReady = true;
                BroadcastStatus();
                _ = PollLoopAsync(ct);
                return;
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("rejected")) { Log.Warn("RCON password rejected for " + Config.Name); return; }
                try { await Task.Delay(2000, ct); } catch { return; }
            }
        }
    }

    async Task PollLoopAsync(CancellationToken ct)
    {
        int tick = 0;
        while (!ct.IsCancellationRequested && IsRunning)
        {
            try
            {
                if (!rcon.Connected)
                {
                    RconReady = false;
                    await rcon.ConnectAsync("127.0.0.1", Config.RconPort, Config.RconPassword, ct);
                    RconReady = true;
                }
                if (Status == ServerStatus.Running)
                {
                    await RefreshOnlineAsync(ct);
                    if (tick % 2 == 0) await RefreshTpsAsync(ct);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { RconReady = false; Log.Warn($"RCON poll ({Config.Name}): {ex.GetType().Name}: {ex.Message}"); }
            tick++;
            try { await Task.Delay(TimeSpan.FromSeconds(8), ct); } catch { return; }
        }
    }

    static readonly Regex ListRe = new(@"online:\s*(.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
    static readonly Regex NameUuidRe = new(@"([A-Za-z0-9_.]{1,20}) \(([0-9a-fA-F-]{32,36})\)", RegexOptions.Compiled);

    public async Task RefreshOnlineAsync(CancellationToken ct = default)
    {
        string res;
        bool withUuids = true;
        try { res = await rcon.ExecAsync("list uuids", ct); }
        catch { throw; }
        if (res.Contains("Unknown") || res.Contains("Incorrect") || !res.Contains("online"))
        {
            withUuids = false;
            res = await rcon.ExecAsync("list", ct);
        }
        res = Util.StripMcColors(res);
        var m = ListRe.Match(res);
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (m.Success)
        {
            string body = m.Groups[1].Value.Trim();
            if (withUuids)
            {
                foreach (Match nm in NameUuidRe.Matches(body)) current[nm.Groups[1].Value] = nm.Groups[2].Value;
            }
            else
            {
                foreach (var n in body.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    current[n] = null;
            }
        }
        else return;
        bool changed = false;
        foreach (var kv in current)
        {
            if (kv.Value != null) KnownUuids[kv.Key] = kv.Value;
            if (!Online.TryGetValue(kv.Key, out var op))
            {
                Online[kv.Key] = new OnlinePlayer { Name = kv.Key, Uuid = kv.Value ?? KnownUuids.GetValueOrDefault(kv.Key) };
                changed = true;
            }
            else if (op.Uuid == null && kv.Value != null) { op.Uuid = kv.Value; changed = true; }
        }
        foreach (var name in Online.Keys.ToList())
        {
            if (!current.ContainsKey(name)) { Online.TryRemove(name, out _); changed = true; }
        }
        if (changed) BroadcastStatus();
    }

    static readonly Regex TpsRe = new(@":\s*\*?([\d.]+)", RegexOptions.Compiled);
    static readonly Regex MsptRe = new(@"Average time per tick:\s*([\d.]+)\s*ms", RegexOptions.Compiled);

    async Task RefreshTpsAsync(CancellationToken ct)
    {
        try
        {
            // "tick query" exists since 1.20.3 on every server type. (Paper's own /tps drops RCON
            // connections on new versions, so it is only used for older Paper servers.)
            if (!Util.McAtLeast(Config.McVersion, "1.20.3") && Config.Type is "paper" or "purpur" or "folia")
            {
                var r = Util.StripMcColors(await rcon.ExecAsync("tps", ct));
                var m = TpsRe.Match(r);
                if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tps))
                    Tps = Math.Min(20, tps);
            }
            else if (Util.McAtLeast(Config.McVersion, "1.20.3"))
            {
                var r = Util.StripMcColors(await rcon.ExecAsync("tick query", ct));
                var m = MsptRe.Match(r);
                if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
                {
                    Mspt = Math.Round(ms, 1);
                    Tps = Math.Round(Math.Min(20, 1000 / Math.Max(ms, 50)), 1);
                }
            }
        }
        catch (Exception ex) { Log.Warn($"TPS query ({Config.Name}): {ex.Message}"); }
    }

    // ---------------------------------------------------------------- commands

    /// <summary>Runs a command typed by the user in the console.</summary>
    public async Task SendConsoleCommandAsync(string cmd)
    {
        cmd = (cmd ?? "").Trim();
        if (cmd.StartsWith("/")) cmd = cmd[1..];
        if (cmd.Length == 0) return;
        if (!IsRunning) throw new UserException("The server is not running.");
        if (cmd == "stop" || cmd.StartsWith("stop ") || cmd == "end")
        {
            stopRequested = true;
            SetStatus(ServerStatus.Stopping);
        }
        AddLine("> " + cmd, 3);
        if (stdin != null)
        {
            await stdin.WriteLineAsync(cmd);
            return;
        }
        if (RconReady)
        {
            var res = await rcon.ExecAsync(cmd);
            if (!string.IsNullOrWhiteSpace(res)) AddLine(res, 5);
            return;
        }
        throw new UserException("Can't send commands yet - the server is still starting.");
    }

    /// <summary>Runs a command for the app (player actions etc.) and returns the server's answer.</summary>
    public async Task<string> RunCommandAsync(string cmd, bool echo = true, CancellationToken ct = default)
    {
        if (!IsRunning) throw new UserException("The server is not running.");
        if (RconReady && rcon.Connected)
        {
            try
            {
                var res = await rcon.ExecAsync(cmd, ct);
                if (echo)
                {
                    AddLine("> " + cmd, 3);
                    if (!string.IsNullOrWhiteSpace(res)) AddLine(res, 5);
                }
                return res;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                RconReady = false;
                Log.Warn("RCON command failed: " + ex.Message);
            }
        }
        if (stdin != null)
        {
            if (echo) AddLine("> " + cmd, 3);
            await stdin.WriteLineAsync(cmd);
            return null;
        }
        throw new UserException("The server is still starting - try again in a moment.");
    }

    static readonly System.Text.RegularExpressions.Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]");
    static readonly System.Text.RegularExpressions.Regex LogPrefix = new(@"^\[\d{1,2}:\d{2}:\d{2}(?:\.\d+)?(?: [A-Z]+)?\](?: \[[^\]]*\])*:?\s?");

    /// <summary>Runs a console command and returns what the server printed right after it. For add-ons that answer
    /// a moment later (LuckPerms, WorldGuard, spark...), whose answers RCON can't catch.</summary>
    public async Task<string> CaptureCommandAsync(string cmd, int maxMs = 6000, int quietMs = 700)
    {
        if (!IsRunning) throw new UserException("The server is not running.");
        if (stdin == null) return Util.StripMcColors(await RunCommandAsync(cmd, echo: false) ?? "");
        long start = Interlocked.Read(ref lineNo);
        await stdin.WriteLineAsync(cmd);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long seen = start, changedAt = 0;
        while (sw.ElapsedMilliseconds < maxMs)
        {
            await Task.Delay(80);
            long cur = Interlocked.Read(ref lineNo);
            if (cur != seen) { seen = cur; changedAt = sw.ElapsedMilliseconds; }
            else if (seen != start && sw.ElapsedMilliseconds - changedAt >= quietMs) break;
        }
        // (Minecraft 26 logs messages meant for the console as "System chat: ...")
        return string.Join("\n", GetConsole(start, 600).Select(l => LogPrefix.Replace(Ansi.Replace(Util.StripMcColors(l.S), ""), ""))
            .Select(l => l.StartsWith("System chat: ") ? l[13..] : l));
    }

    public async Task StopAsync(int timeoutSec = 90)
    {
        await life.WaitAsync();
        try
        {
            var p = proc;
            if (p == null || SafeHasExited(p))
            {
                if (Status != ServerStatus.Installing) SetStatus(ServerStatus.Stopped);
                return;
            }
            stopRequested = true;
            SetStatus(ServerStatus.Stopping, "Saving the world...");
            AddSystemLine("Stopping the server (saving the world)...");
            try
            {
                if (stdin != null) await stdin.WriteLineAsync("stop");
                else
                {
                    // Reattached server: we can only talk to it through RCON.
                    for (int i = 0; i < 3 && !rcon.Connected; i++)
                    {
                        try { await rcon.ConnectAsync("127.0.0.1", Config.RconPort, Config.RconPassword, CancellationToken.None); }
                        catch { await Task.Delay(1000); }
                    }
                    if (rcon.Connected) await rcon.ExecAsync("stop");
                    else KillInternal();
                }
            }
            catch { }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                AddSystemLine("The server did not stop in time - forcing it to close.", true);
                KillInternal();
                try { await p.WaitForExitAsync(new CancellationTokenSource(10000).Token); } catch { }
            }
        }
        finally
        {
            life.Release();
        }
    }

    public async Task RestartAsync()
    {
        if (IsRunning)
        {
            restartRequested = true;
            await StopAsync();
            await Task.Delay(1500);
        }
        restartRequested = false;
        await StartAsync();
    }

    public void Kill()
    {
        stopRequested = true;
        AddSystemLine("Force-closing the server.", true);
        KillInternal();
    }

    void KillInternal()
    {
        try { proc?.Kill(true); } catch { }
    }

    static bool SafeHasExited(Process p)
    {
        try { return p.HasExited; } catch { return true; }
    }

    void OnExited(Process p)
    {
        if (p != proc) return;
        int code = -1;
        try { code = p.ExitCode; } catch { }
        // let remaining output arrive
        Thread.Sleep(300);
        bool wasStopping = Status == ServerStatus.Stopping || stopRequested;
        bool wasDetached = Detached;
        CleanupAfterExit();
        bool crashed = !wasStopping && code != 0 && !wasDetached;
        AddSystemLine(crashed ? $"The server crashed (exit code {code})." : "Server stopped.", crashed);
        if (crashed && LastError == null) LastError = "The server crashed. Check the console for the error.";
        SetStatus(crashed ? ServerStatus.Crashed : ServerStatus.Stopped);
        App.Events.Broadcast("stopped", new { id = Config.Id, name = Config.Name, crashed, code });
        if (crashed && Config.AutoRestart && reachedRunning)
        {
            crashes.Add(DateTime.UtcNow);
            crashes.RemoveAll(c => DateTime.UtcNow - c > TimeSpan.FromMinutes(10));
            if (crashes.Count <= 3)
            {
                AddSystemLine("Auto-restart: starting again in 5 seconds...");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(5000);
                    try { await StartAsync(); } catch (Exception ex) { Log.Warn("Auto restart failed: " + ex.Message); }
                });
            }
            else AddSystemLine("The server crashed 3 times in 10 minutes - auto-restart paused.", true);
        }
    }

    void CleanupAfterExit()
    {
        try { runCts?.Cancel(); } catch { }
        statsTimer?.Dispose();
        statsTimer = null;
        tailer?.Dispose();
        tailer = null;
        rcon.Dispose();
        RconReady = false;
        stdin = null;
        proc = null;
        Detached = false;
        Cpu = 0;
        Ram = 0;
        Tps = null;
        Mspt = null;
        StartedAt = null;
        Online.Clear();
        Util.TryDelete(Path.Combine(Folder, PidFileName));
        FlushConsole();
    }

    /// <summary>Called when the app closes: optionally leave the server running in the background.</summary>
    public void DetachForExit()
    {
        try { runCts?.Cancel(); } catch { }
        statsTimer?.Dispose();
        tailer?.Dispose();
        rcon.Dispose();
    }
}

/// <summary>Follows logs/latest.log of a server we did not start ourselves.</summary>
public sealed class LogTailer : IDisposable
{
    readonly string path;
    readonly Action<string> onLine;
    CancellationTokenSource cts;

    public LogTailer(string path, Action<string> onLine) { this.path = path; this.onLine = onLine; }

    public void Start(int showLast)
    {
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        Task.Run(async () =>
        {
            long pos = 0;
            try
            {
                if (File.Exists(path))
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    pos = fs.Length;
                    long back = Math.Max(0, pos - 64 * 1024);
                    fs.Seek(back, SeekOrigin.Begin);
                    var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
                    var ls = text.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
                    foreach (var l in ls.Skip(Math.Max(0, ls.Count - showLast))) onLine(l);
                }
            }
            catch { }
            var partial = new StringBuilder();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(400, ct);
                    if (!File.Exists(path)) continue;
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (fs.Length < pos) pos = 0;
                    if (fs.Length == pos) continue;
                    fs.Seek(pos, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - pos];
                    int n = await fs.ReadAsync(buf, ct);
                    pos += n;
                    partial.Append(Encoding.UTF8.GetString(buf, 0, n));
                    var s = partial.ToString().Replace("\r", "");
                    int last = s.LastIndexOf('\n');
                    if (last < 0) continue;
                    foreach (var l in s[..last].Split('\n')) onLine(l);
                    partial.Clear().Append(s[(last + 1)..]);
                }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        }, ct);
    }

    public void Dispose()
    {
        try { cts?.Cancel(); } catch { }
    }
}
