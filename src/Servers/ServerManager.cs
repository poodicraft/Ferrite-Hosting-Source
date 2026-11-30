using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>Keeps track of every server folder (inside the servers folder plus imported ones).</summary>
public sealed class ServerManager
{
    readonly ConcurrentDictionary<string, ServerInstance> map = new();

    public IEnumerable<ServerInstance> All => map.Values.OrderBy(s => s.Config.CreatedAt).ToList();

    public ServerInstance Get(string id) =>
        id != null && map.TryGetValue(id, out var s) ? s : throw new UserException("Server not found.", 404);

    public void LoadAll()
    {
        var folders = new List<string>();
        var root = SettingsStore.Current.ServersFolder;
        try
        {
            if (Directory.Exists(root)) folders.AddRange(Directory.GetDirectories(root));
        }
        catch (Exception ex) { Log.Warn("Listing servers failed: " + ex.Message); }
        folders.AddRange(SettingsStore.Current.ExtraServers.Where(Directory.Exists));
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (map.Values.Any(s => s.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))) continue;
            TryLoad(folder);
        }
        App.Events.Broadcast("servers", null);
    }

    ServerInstance TryLoad(string folder)
    {
        var cfgPath = Path.Combine(folder, ServerInstance.ConfigFileName);
        var cfg = Json.ReadFile<ServerConfig>(cfgPath);
        if (cfg == null) return null;
        bool changed = false;
        if (string.IsNullOrEmpty(cfg.Id) || map.ContainsKey(cfg.Id)) { cfg.Id = Util.RandomId(); changed = true; }
        if (string.IsNullOrEmpty(cfg.Name)) { cfg.Name = Path.GetFileName(folder); changed = true; }
        // An install that was interrupted (app closed while installing) can't be resumed.
        if (cfg.InstallState == "installing") { cfg.InstallState = "failed"; cfg.InstallError = "The installation was interrupted. Delete this server and create it again."; changed = true; }
        cfg.Launch ??= new LaunchInfo();
        var s = new ServerInstance(cfg, folder);
        if (changed) s.SaveConfig();
        map[cfg.Id] = s;
        try { s.TryReattach(); } catch (Exception ex) { Log.Warn("Reattach failed: " + ex.Message); }
        return s;
    }

    /// <summary>Every port any known server uses (game port and its private RCON port).</summary>
    HashSet<int> UsedPorts(ServerInstance except)
    {
        var used = new HashSet<int>();
        foreach (var s in All.Where(s => s != except))
        {
            used.Add(s.Port);
            if (s.Config.RconPort > 0) used.Add(s.Config.RconPort);
        }
        return used;
    }

    public int SuggestPort(ServerInstance except = null)
    {
        var used = UsedPorts(except);
        if (except?.Config.RconPort > 0) used.Add(except.Config.RconPort);
        for (int p = 25565; p < 25700; p++)
            if (!used.Contains(p) && Util.IsPortFree(p)) return p;
        return 25565;
    }

    /// <summary>RCON is only used by the app on this PC, so it gets its own range away from game ports.</summary>
    public int SuggestRconPort(ServerInstance except = null, IEnumerable<int> avoid = null)
    {
        var used = UsedPorts(except);
        if (except != null) used.Add(except.Port);
        if (avoid != null) used.UnionWith(avoid);
        for (int p = 25575; p < 25975; p++)
            if (!used.Contains(p) && (p < 25565 || p > 25574) && Util.IsPortFree(p)) return p;
        for (int i = 0; i < 50; i++)
        {
            int p = 26575 + Util.NextRandom(300);
            if (!used.Contains(p) && Util.IsPortFree(p)) return p;
        }
        return 26575 + Util.NextRandom(300);
    }

    public async Task<ServerInstance> CreateAsync(CreateServerRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new UserException("Give your server a name.");
        if (ServerTypes.Get(r.Type) == null) throw new UserException("Pick a server type.");
        if (string.IsNullOrWhiteSpace(r.McVersion)) throw new UserException("Pick a Minecraft version.");
        if (!r.AcceptEula) throw new UserException("You must accept the Minecraft EULA to run a server.");
        string root = SettingsStore.Current.ServersFolder;
        Directory.CreateDirectory(root);
        string folder = Util.UniqueDir(root, Util.SafeFolderName(r.Name));
        Directory.CreateDirectory(folder);
        var cfg = new ServerConfig
        {
            Id = Util.RandomId(),
            Name = r.Name.Trim(),
            Type = r.Type,
            McVersion = r.McVersion,
            LoaderVersion = r.LoaderVersion,
            CreatedAt = DateTime.Now,
            Icon = r.Icon ?? "grass",
            Color = r.Color ?? "#5ec44a",
            MemoryMb = Util.Clamp(r.MemoryMb, 512, 65536),
            InstallState = "installing",
            NetworkMode = r.NetworkMode ?? "local",
            RconPassword = Util.RandomSecret(16),
        };
        var s = new ServerInstance(cfg, folder);
        map[cfg.Id] = s;
        cfg.RconPort = SuggestRconPort(s);
        s.SaveConfig();
        s.SetInstalling("Getting ready", 0);
        App.Events.Broadcast("servers", null);
        _ = Task.Run(() => InstallAsync(s, r));
        return s;
    }

    async Task InstallAsync(ServerInstance s, CreateServerRequest r)
    {
        var cfg = s.Config;
        try
        {
            var res = await App.Installer.InstallAsync(cfg.Type, cfg.McVersion, cfg.LoaderVersion, s.Folder,
                (step, p) => s.SetInstalling(step, p), CancellationToken.None);
            cfg.Launch = res.Launch;
            cfg.JavaVersion = res.Java;
            cfg.LoaderVersion = res.Loader ?? cfg.LoaderVersion;
            WriteInitialFiles(s, r);
            s.FinishInstall(true);
            s.AddSystemLine(res.FromBundle ? "Server created from the offline files." : "Server downloaded and installed.");
            App.Events.Broadcast("installed", new { id = cfg.Id, name = cfg.Name });
        }
        catch (Exception ex)
        {
            Log.Error($"Install of {cfg.Name} failed", ex);
            s.FinishInstall(false, ex is UserException ? ex.Message : "Install failed: " + ex.Message);
            App.Events.Broadcast("installFailed", new { id = cfg.Id, name = cfg.Name, error = cfg.InstallError });
            return;
        }
        // Starting is separate: a start problem (like a busy port) is not an install failure.
        if (r.StartAfter)
        {
            try { await s.StartAsync(); }
            catch (Exception ex)
            {
                Log.Warn($"Start after install ({cfg.Name}): {ex.Message}");
                App.Events.Broadcast("toast", new { kind = "error", title = "Could not start " + cfg.Name, text = ex.Message });
            }
        }
    }

    static void WriteInitialFiles(ServerInstance s, CreateServerRequest r)
    {
        var cfg = s.Config;
        bool modern = Util.McAtLeast(cfg.McVersion, "1.14");
        bool newLevelTypes = Util.McAtLeast(cfg.McVersion, "1.19");
        var p = PropertiesFile.Load(s.PropertiesPath);
        int port = r.Port > 0 ? r.Port : App.Servers.SuggestPort(s);
        p.Set("server-port", port.ToString());
        p.Set("query.port", port.ToString());
        string gm = (r.Gamemode ?? "survival").ToLowerInvariant();
        if (gm == "hardcore") { gm = "survival"; r.Hardcore = true; }
        p.Set("gamemode", modern ? gm : (gm switch { "creative" => "1", "adventure" => "2", "spectator" => "3", _ => "0" }));
        string diff = (r.Difficulty ?? "easy").ToLowerInvariant();
        if (r.Hardcore) diff = "hard";
        p.Set("difficulty", modern ? diff : (diff switch { "peaceful" => "0", "normal" => "2", "hard" => "3", _ => "1" }));
        p.Set("hardcore", r.Hardcore ? "true" : "false");
        p.Set("level-seed", r.Seed ?? "");
        string lt = (r.LevelType ?? "normal").ToLowerInvariant();
        p.Set("level-type", newLevelTypes
            ? lt switch { "flat" => "minecraft:flat", "amplified" => "minecraft:amplified", "large_biomes" => "minecraft:large_biomes", _ => "minecraft:normal" }
            : lt switch { "flat" => "flat", "amplified" => "amplified", "large_biomes" => "largeBiomes", _ => "default" });
        p.Set("max-players", Util.Clamp(r.MaxPlayers, 1, 1000).ToString());
        p.Set("motd", string.IsNullOrWhiteSpace(r.Motd) ? $"§a{cfg.Name}§r - hosted with §6Ferrite Hosting" : r.Motd);
        p.Set("online-mode", r.OnlineMode ? "true" : "false");
        p.Set("pvp", r.Pvp ? "true" : "false");
        p.Set("white-list", r.Whitelist ? "true" : "false");
        p.Set("enforce-whitelist", r.Whitelist ? "true" : "false");
        p.Set("enable-command-block", r.CommandBlocks ? "true" : "false");
        p.Set("enable-rcon", "true");
        p.Set("rcon.port", cfg.RconPort.ToString());
        p.Set("rcon.password", cfg.RconPassword);
        p.Set("broadcast-rcon-to-ops", "false");
        p.Save(s.PropertiesPath);
        s.InvalidateProps();
        File.WriteAllText(Path.Combine(s.Folder, "eula.txt"),
            "# Accepted in Ferrite Hosting (https://aka.ms/MinecraftEULA)\n# " + DateTime.Now.ToString("u") + "\neula=true\n");
        s.SaveConfig();
    }

    public async Task DeleteAsync(string id, bool deleteFiles)
    {
        var s = Get(id);
        if (s.IsRunning) await s.StopAsync(60);
        map.TryRemove(id, out _);
        SettingsStore.Update(st => st.ExtraServers.RemoveAll(f => f.Equals(s.Folder, StringComparison.OrdinalIgnoreCase)));
        // keep a tunnel that other servers share
        if (s.Config.PlayitTunnelId != null && !All.Any(x => x != s && x.Config.PlayitTunnelId == s.Config.PlayitTunnelId))
            _ = App.Playit.DeleteTunnelAsync(s.Config.PlayitTunnelId);
        // close what it opened on the router (ports another port-forwarded server uses stay open)
        if (s.Config.NetworkMode == "upnp") _ = App.Network.RemoveUpnpForServerAsync(s, true, s.Config.UpnpExtraPorts);
        if (deleteFiles)
        {
            await Task.Run(() => Util.DeleteDirectory(s.Folder));
        }
        else
        {
            // keep the files but stop showing it: rename the config so it isn't picked up again
            try { File.Move(s.ConfigPath, s.ConfigPath + ".removed", true); } catch { }
        }
        App.Events.Broadcast("servers", null);
    }

    /// <summary>Adds an existing server (a folder, or an extracted zip) with the choices from the import dialog.</summary>
    public async Task<ServerInstance> ImportAsync(ImportRequest r)
    {
        string root = r.Root;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new UserException("That folder does not exist.");
        if (ServerTypes.Get(r.Type) == null) throw new UserException("Pick the server type.");
        if (string.IsNullOrWhiteSpace(r.Mc)) throw new UserException("Enter the Minecraft version.");
        // a wrong earlier import of the picked (parent) folder is replaced by this one
        foreach (var old in map.Values.Where(s => r.Picked != null && s.Folder.Equals(r.Picked, StringComparison.OrdinalIgnoreCase)
                                                  && !s.Folder.Equals(root, StringComparison.OrdinalIgnoreCase) && !s.IsRunning).ToList())
        {
            Unregister(old);
            ServerImport.CleanLeftovers(old.Folder);
        }
        var analysis = ServerImport.Analyze(root);
        var launch = analysis.Launch;
        if (!string.IsNullOrEmpty(r.Jar) && r.Jar != analysis.Jar) launch = new LaunchInfo { Kind = "jar", Jar = r.Jar };

        var inPlace = map.Values.FirstOrDefault(s => s.Folder.Equals(root, StringComparison.OrdinalIgnoreCase));
        if (inPlace != null && !r.Copy)
        {
            if (inPlace.IsRunning) throw new UserException("Stop this server before importing it again.");
            Unregister(inPlace);
        }
        string folder = r.Copy ? Util.UniqueDir(SettingsStore.Current.ServersFolder, Util.SafeFolderName(r.Name ?? analysis.Name)) : root;
        var cfg = (r.Copy ? null : Json.ReadFile<ServerConfig>(Path.Combine(root, ServerInstance.ConfigFileName))) ?? new ServerConfig { CreatedAt = DateTime.Now };
        if (string.IsNullOrEmpty(cfg.Id) || map.ContainsKey(cfg.Id)) cfg.Id = Util.RandomId();
        cfg.Name = string.IsNullOrWhiteSpace(r.Name) ? analysis.Name : r.Name.Trim();
        cfg.Type = r.Type;
        cfg.McVersion = r.Mc.Trim();
        cfg.LoaderVersion = null;
        cfg.Launch = launch;
        cfg.JavaVersion = 0;
        cfg.MemoryMb = Util.Clamp(r.MemoryMb, 512, 262144);
        cfg.RconPassword ??= Util.RandomSecret(16);
        cfg.InstallState = r.Copy ? "installing" : "ready";
        cfg.InstallError = null;
        Directory.CreateDirectory(folder);
        var inst = new ServerInstance(cfg, folder);
        map[cfg.Id] = inst;
        cfg.RconPort = SuggestRconPort(inst);
        inst.SaveConfig();
        string serversRoot = SettingsStore.Current.ServersFolder.TrimEnd('\\');
        if (!Path.GetDirectoryName(folder.TrimEnd('\\'))!.Equals(serversRoot, StringComparison.OrdinalIgnoreCase))
            SettingsStore.Update(st => { if (!st.ExtraServers.Contains(folder, StringComparer.OrdinalIgnoreCase)) st.ExtraServers.Add(folder); });
        App.Events.Broadcast("servers", null);

        if (r.Copy)
        {
            inst.SetInstalling("Copying the server files", 0);
            _ = Task.Run(async () =>
            {
                try
                {
                    await CopyWithProgressAsync(root, folder, p => inst.SetInstalling("Copying the server files", p));
                    if (r.AcceptEula) WriteEula(folder);
                    inst.SaveConfig();   // the copy may have brought an old config along
                    inst.FinishInstall(true);
                    App.Events.Broadcast("installed", new { id = cfg.Id, name = cfg.Name });
                }
                catch (Exception ex) { inst.FinishInstall(false, "Copy failed: " + ex.Message); }
            });
        }
        else if (r.AcceptEula) WriteEula(folder);
        if (!string.IsNullOrEmpty(r.Staging) && !r.Staging.Equals(root, StringComparison.OrdinalIgnoreCase) && !root.StartsWith(r.Staging, StringComparison.OrdinalIgnoreCase))
            Util.TryDeleteDir(r.Staging);
        return inst;
    }

    static void WriteEula(string folder) =>
        File.WriteAllText(Path.Combine(folder, "eula.txt"), "# Accepted in Ferrite Hosting (https://aka.ms/MinecraftEULA)\neula=true\n");

    void Unregister(ServerInstance s)
    {
        map.TryRemove(s.Config.Id, out _);
        SettingsStore.Update(st => st.ExtraServers.RemoveAll(f => f.Equals(s.Folder, StringComparison.OrdinalIgnoreCase)));
    }

    static async Task CopyWithProgressAsync(string src, string dest, Action<double> progress)
    {
        await Task.Run(() =>
        {
            var files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
            long total = Math.Max(1, files.Sum(f => new FileInfo(f).Length)), done = 0;
            int i = 0;
            foreach (var file in files)
            {
                string target = Path.Combine(dest, Path.GetRelativePath(src, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (Path.GetFileName(file).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(file, target, true);
                done += new FileInfo(file).Length;
                if (++i % 20 == 0) progress((double)done / total);
            }
        });
    }

    /// <summary>Looks at a server's folder again (fixes servers whose files are in a sub folder, or a wrong type/jar).</summary>
    public ServerInstance Rescan(string id)
    {
        var s = Get(id);
        if (s.IsRunning) throw new UserException("Stop the server first.");
        var a = ServerImport.Analyze(s.Folder);
        if (a.Nested)
        {
            string oldFolder = s.Folder;
            SettingsStore.Update(st =>
            {
                st.ExtraServers.RemoveAll(f => f.Equals(oldFolder, StringComparison.OrdinalIgnoreCase));
                if (!st.ExtraServers.Contains(a.Root, StringComparer.OrdinalIgnoreCase)) st.ExtraServers.Add(a.Root);
            });
            s.MoveTo(a.Root);
            ServerImport.CleanLeftovers(oldFolder);
        }
        s.Config.Type = a.Type;
        if (a.Mc != null) s.Config.McVersion = a.Mc;
        s.Config.Launch = a.Launch;
        s.Config.JavaVersion = 0;
        s.InvalidateProps();
        s.SaveConfig();
        s.BroadcastStatus();
        App.Events.Broadcast("servers", null);
        return s;
    }

    /// <summary>Changes where new servers are created; optionally moves existing ones there.</summary>
    public async Task ChangeServersFolderAsync(string newFolder, bool move, Action<string> progress)
    {
        newFolder = Path.GetFullPath(newFolder);
        Directory.CreateDirectory(newFolder);
        string oldFolder = SettingsStore.Current.ServersFolder;
        var inOld = All.Where(s => Path.GetDirectoryName(s.Folder.TrimEnd('\\'))!.Equals(oldFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();
        if (move)
        {
            if (inOld.Any(s => s.IsRunning)) throw new UserException("Stop all servers before moving them.");
            foreach (var s in inOld)
            {
                string dest = Util.UniqueDir(newFolder, Path.GetFileName(s.Folder));
                progress?.Invoke($"Moving {s.Config.Name}...");
                await Task.Run(() => MoveDirectory(s.Folder, dest));
                s.MoveTo(dest);
            }
            SettingsStore.Update(st => st.ServersFolder = newFolder);
        }
        else
        {
            SettingsStore.Update(st =>
            {
                st.ServersFolder = newFolder;
                foreach (var s in inOld)
                    if (!st.ExtraServers.Contains(s.Folder, StringComparer.OrdinalIgnoreCase)) st.ExtraServers.Add(s.Folder);
            });
        }
        LoadAll();
    }

    static void MoveDirectory(string src, string dest)
    {
        if (Path.GetPathRoot(src)!.Equals(Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(src, dest);
            return;
        }
        CopyDirectory(src, dest);
        Util.DeleteDirectory(src);
    }

    public static void CopyDirectory(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, dir)));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(src, file)), true);
    }

    public async Task StopAllAsync()
    {
        var running = All.Where(s => s.IsRunning).ToList();
        await Task.WhenAll(running.Select(s => s.StopAsync(60)));
    }

    public void AutoStartAll()
    {
        foreach (var s in All.Where(s => s.Config.AutoStart && !s.IsRunning && s.Config.InstallState == "ready"))
            _ = Task.Run(async () => { try { await s.StartAsync(); } catch (Exception ex) { Log.Warn($"Auto start {s.Config.Name}: {ex.Message}"); } });
    }
}
