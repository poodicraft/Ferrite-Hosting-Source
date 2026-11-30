using System.IO.Compression;
using System.Text.RegularExpressions;

namespace McHost;

public sealed class ImportAnalysis
{
    public string Picked { get; set; }        // what the user chose
    public string Root { get; set; }          // where the server really is (may be a sub folder)
    public bool Nested { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string Mc { get; set; }
    public string Jar { get; set; }
    public LaunchInfo Launch { get; set; }
    public int MemoryMb { get; set; }
    public List<string> Jars { get; set; } = new();
    public List<string> Worlds { get; set; } = new();
    public int Plugins { get; set; }
    public int Mods { get; set; }
    public bool Eula { get; set; }
    public bool Found { get; set; }
    public string Staging { get; set; }       // folder we extracted a zip into
}

public sealed class ImportRequest
{
    public string Picked { get; set; }
    public string Root { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string Mc { get; set; }
    public string Jar { get; set; }
    public int MemoryMb { get; set; } = 3072;
    public bool Copy { get; set; }
    public bool AcceptEula { get; set; }
    public string Staging { get; set; }
}

/// <summary>Works out what kind of server a folder holds: finds the real server folder (even nested),
/// reads the jars to tell Paper/Spigot/Purpur/Fabric/Forge/NeoForge/Vanilla apart, finds the version and start command.</summary>
public static class ServerImport
{
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "libraries", "versions", "cache", "logs", "plugins", "mods", "config", "node_modules", ".git", "crash-reports", "backups",
        "region", "entities", "poi", "data", "playerdata", "players", "datapacks", "dimensions", "DIM-1", "DIM1", "bundler", ".fabric", ".paper",
    };
    static readonly Regex VerRe = new(@"(?<![\d.])(1\.\d{1,2}(?:\.\d{1,2})?|2\d\.\d{1,2}(?:\.\d{1,2})?)(?![\d])", RegexOptions.Compiled);

    static bool IsWorld(string dir) => File.Exists(Path.Combine(dir, "level.dat"));

    static IEnumerable<string> ServerJars(string dir)
    {
        try
        {
            return Directory.GetFiles(dir, "*.jar")
                .Where(j => !Path.GetFileName(j).Contains("installer", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch { return Enumerable.Empty<string>(); }
    }

    static IEnumerable<string> StartScripts(string dir)
    {
        try
        {
            return Directory.GetFiles(dir).Where(f => Regex.IsMatch(Path.GetFileName(f), @"\.(bat|cmd|sh|command)$", RegexOptions.IgnoreCase)).ToList();
        }
        catch { return Enumerable.Empty<string>(); }
    }

    static int Score(string dir)
    {
        int score = 0;
        bool Has(string n) => File.Exists(Path.Combine(dir, n)) || Directory.Exists(Path.Combine(dir, n));
        if (Has("server.properties")) score += 3;
        if (Has("eula.txt")) score += 1;
        if (ServerJars(dir).Any()) score += 3;
        if (StartScripts(dir).Any(f => SafeRead(f).Contains("java", StringComparison.OrdinalIgnoreCase))) score += 2;
        foreach (var d in new[] { "plugins", "mods", "libraries", "versions", "world" }) if (Has(d)) score += 1;
        if (Has("bukkit.yml") || Has("spigot.yml")) score += 1;
        return score;
    }

    static string SafeRead(string f)
    {
        try { return new FileInfo(f).Length < 200_000 ? File.ReadAllText(f) : ""; } catch { return ""; }
    }

    /// <summary>The folder (the picked one or one up to 3 levels below) that looks most like a server.</summary>
    public static string FindRoot(string picked)
    {
        string best = picked;
        int bestScore = Score(picked);
        var queue = new Queue<(string dir, int depth)>();
        queue.Enqueue((picked, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth >= 3) continue;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { continue; }
            foreach (var sub in subs)
            {
                if (SkipDirs.Contains(Path.GetFileName(sub)) || IsWorld(sub)) continue;
                int sc = Score(sub);
                if (sc >= 5 && sc > bestScore) { best = sub; bestScore = sc; }
                queue.Enqueue((sub, depth + 1));
            }
        }
        return best;
    }

    /// <summary>Peeks inside a jar: what kind of server it starts and for which Minecraft version.</summary>
    public static (string kind, string mc) InspectJar(string path)
    {
        string kind = null, mc = null;
        try
        {
            using var z = ZipFile.OpenRead(path);
            string Read(string n)
            {
                var e = z.GetEntry(n);
                if (e == null || e.Length > 2_000_000) return null;
                using var r = new StreamReader(e.Open());
                return r.ReadToEnd();
            }
            bool Has(string n) => z.GetEntry(n) != null;
            var manifest = Read("META-INF/MANIFEST.MF") ?? "";
            string main = Regex.Match(manifest, @"Main-Class:\s*(\S+)").Groups[1].Value;
            var vlist = Read("META-INF/versions.list");
            if (vlist != null)
            {
                var parts = vlist.Trim().Split('\n')[0].Split('\t');
                if (parts.Length >= 3)
                {
                    mc = parts[1];
                    string inner = parts[2].ToLowerInvariant();
                    kind = inner.Contains("purpur") ? "purpur" : inner.Contains("folia") ? "folia" : inner.Contains("server-") ? "vanilla" : "paper";
                }
            }
            if (kind == null)
            {
                if (main.StartsWith("net.neoforged") || Has("net/neoforged/")) kind = "neoforge";
                else if (main.StartsWith("net.minecraftforge") || main.StartsWith("cpw.mods") || Has("net/minecraftforge/")) kind = "forge";
                else if (main.StartsWith("net.fabricmc") || main.StartsWith("org.quiltmc") || Has("install.properties")) kind = "fabric";
                else if (main.StartsWith("com.mohistmc") || main.StartsWith("io.izzel.arclight")) kind = "forge";
                else if (main.StartsWith("io.papermc") || main.StartsWith("com.destroystokyo") || Has("META-INF/download-context") || Has("patch.properties")) kind = "paper";
                else if (main.StartsWith("org.bukkit") || Has("org/bukkit/craftbukkit/Main.class") || Has("org/spigotmc/")) kind = "paper";
                else if (main.StartsWith("net.minecraft") || Has("net/minecraft/server/Main.class") || Has("net/minecraft/bundler/Main.class") || Has("version.json")) kind = "vanilla";
            }
            if (mc == null)
            {
                var vjson = Read("version.json");
                if (vjson != null) { try { mc = Json.Parse(vjson)?.Str("id"); } catch { } }
            }
            if (mc == null)
            {
                var props = Read("install.properties") ?? Read("patch.properties") ?? "";
                var m = Regex.Match(props, @"(?:game-version|version)\s*=\s*(\S+)");
                if (m.Success && VerRe.IsMatch(m.Groups[1].Value)) mc = VerRe.Match(m.Groups[1].Value).Value;
            }
            if (mc == null)
            {
                var m = Regex.Match(manifest, @"MC:\s*([\d.]+)");
                if (m.Success) mc = m.Groups[1].Value;
            }
        }
        catch { }
        return (kind, mc);
    }

    public static ImportAnalysis Analyze(string picked)
    {
        if (!Directory.Exists(picked)) throw new UserException("That folder does not exist.");
        string root = FindRoot(picked);
        var a = new ImportAnalysis { Picked = picked, Root = root, Nested = !root.Equals(picked, StringComparison.OrdinalIgnoreCase) };
        bool Has(string n) => File.Exists(Path.Combine(root, n)) || Directory.Exists(Path.Combine(root, n));
        var jars = ServerJars(root).ToList();
        a.Jars = jars.Select(Path.GetFileName).ToList();
        a.Found = jars.Count > 0 || Has("libraries") || Has("run.bat");

        // 1) start scripts tell us exactly how the owner started it
        LaunchInfo launch = null;
        foreach (var script in StartScripts(root).OrderByDescending(f => Path.GetFileName(f).StartsWith("run", StringComparison.OrdinalIgnoreCase)))
        {
            string text = SafeRead(script);
            foreach (var line in text.Split('\n').Reverse())
            {
                if (!line.Contains("java", StringComparison.OrdinalIgnoreCase) || line.Contains("--onlyCheckJava")) continue;
                var am = Regex.Match(line, @"@""?(libraries[\\/][^\s""]+?args\.txt)");
                var jm = Regex.Match(line, @"-jar\s+""?([^\s""]+\.jar)", RegexOptions.IgnoreCase);
                if (am.Success && File.Exists(Path.Combine(root, am.Groups[1].Value)))
                    launch = new LaunchInfo { Kind = "argsfile", ArgsFile = am.Groups[1].Value.Replace('\\', '/') };
                else if (jm.Success && File.Exists(Path.Combine(root, jm.Groups[1].Value)))
                    launch = new LaunchInfo { Kind = "jar", Jar = jm.Groups[1].Value };
                var mem = Regex.Match(line, @"-Xmx(\d+)([GgMm])");
                if (mem.Success && a.MemoryMb == 0) a.MemoryMb = int.Parse(mem.Groups[1].Value) * (mem.Groups[2].Value.ToUpperInvariant() == "G" ? 1024 : 1);
                if (launch != null) break;
            }
            if (launch != null) break;
        }

        // 2) look inside the jars
        var inspected = jars.Select(j => (name: Path.GetFileName(j), info: InspectJar(j))).ToList();
        if (launch?.Kind == "jar")
        {
            var info = inspected.FirstOrDefault(i => i.name.Equals(launch.Jar, StringComparison.OrdinalIgnoreCase)).info;
            a.Type = info.kind;
            a.Mc = info.mc;
        }
        if (a.Type == null)
        {
            var rank = new[] { "neoforge", "forge", "fabric", "purpur", "folia", "paper", "vanilla" };
            var bestJar = inspected.Where(i => i.info.kind != null).OrderBy(i => Array.IndexOf(rank, i.info.kind)).FirstOrDefault();
            if (bestJar.name != null)
            {
                a.Type = bestJar.info.kind;
                a.Mc ??= bestJar.info.mc;
                launch ??= a.Type is "forge" or "neoforge" ? Installer.DetectLaunch(root) : new LaunchInfo { Kind = "jar", Jar = bestJar.name };
            }
        }
        // 3) folder clues
        if (Has("libraries/net/neoforged")) a.Type = "neoforge";
        else if (Has("libraries/net/minecraftforge") && a.Type is null or "vanilla") a.Type = "forge";
        else if ((Has(".fabric") || Has("libraries/net/fabricmc")) && a.Type is null or "vanilla") a.Type = "fabric";
        a.Type ??= Has("plugins") ? "paper" : "vanilla";
        if (launch == null && a.Type is "forge" or "neoforge") launch = Installer.DetectLaunch(root);
        launch ??= new LaunchInfo { Kind = "jar", Jar = a.Jars.FirstOrDefault() ?? "server.jar" };
        if (File.Exists(Path.Combine(root, "user_jvm_args.txt")) && launch.Kind == "argsfile") launch.JvmArgsFiles = new List<string> { "user_jvm_args.txt" };
        a.Launch = launch;
        a.Jar = launch.Jar;

        // 4) Minecraft version from what the server left behind
        a.Mc ??= McFromFolder(root, launch) ?? a.Jars.Select(j => VerRe.Match(j)).FirstOrDefault(m => m.Success)?.Value;

        // 5) what's in it
        try { a.Plugins = Has("plugins") ? Directory.GetFiles(Path.Combine(root, "plugins"), "*.jar").Length : 0; } catch { }
        try { a.Mods = Has("mods") ? Directory.GetFiles(Path.Combine(root, "mods"), "*.jar").Length : 0; } catch { }
        try { a.Worlds = Directory.GetDirectories(root).Where(IsWorld).Select(Path.GetFileName).ToList(); } catch { }
        try { a.Eula = Regex.IsMatch(File.ReadAllText(Path.Combine(root, "eula.txt")), @"eula\s*=\s*true", RegexOptions.IgnoreCase); } catch { }
        if (a.MemoryMb == 0) a.MemoryMb = a.Type is "forge" or "neoforge" or "fabric" && a.Mods > 0 ? 6144 : 3072;
        a.Name = Path.GetFileName((a.Nested ? picked : root).TrimEnd('\\'));
        return a;
    }

    static string McFromFolder(string root, LaunchInfo launch)
    {
        try
        {
            var hist = Path.Combine(root, "version_history.json");
            if (File.Exists(hist))
            {
                var m = Regex.Match(File.ReadAllText(hist), @"MC:\s*([\d.]+)");
                if (m.Success) return m.Groups[1].Value;
            }
            if (launch?.ArgsFile != null)
            {
                var fm = Regex.Match(launch.ArgsFile, @"forge/([\d.]+)-");
                if (fm.Success) return fm.Groups[1].Value;
                var nm = Regex.Match(launch.ArgsFile, @"neoforge/([\d.]+[^/]*)/");
                if (nm.Success) return VersionService.NeoForgeToMc(nm.Groups[1].Value);
            }
            foreach (var dir in new[] { "versions", Path.Combine("libraries", "net", "minecraft", "server") })
            {
                var p = Path.Combine(root, dir);
                if (!Directory.Exists(p)) continue;
                var v = Directory.GetDirectories(p).Select(Path.GetFileName).Where(n => VerRe.IsMatch(n) && VerRe.Match(n).Value == n)
                    .OrderByDescending(n => n, Comparer<string>.Create(Util.CompareMc)).FirstOrDefault();
                if (v != null) return v;
            }
            var cache = Path.Combine(root, "cache");
            if (Directory.Exists(cache))
                foreach (var f in Directory.GetFiles(cache, "mojang_*.jar"))
                    return Path.GetFileNameWithoutExtension(f)[7..];
        }
        catch { }
        return null;
    }

    /// <summary>Extracts a server pack / world zip into a new folder inside the servers folder.</summary>
    public static async Task<string> ExtractZipAsync(string zipPath, Action<double> progress)
    {
        if (!File.Exists(zipPath)) throw new UserException("Zip file not found.");
        string dest = Util.UniqueDir(SettingsStore.Current.ServersFolder, Util.SafeFolderName(Path.GetFileNameWithoutExtension(zipPath)));
        Directory.CreateDirectory(dest);
        await Task.Run(() =>
        {
            using var z = ZipFile.OpenRead(zipPath);
            long total = Math.Max(1, z.Entries.Sum(e => e.Length)), done = 0;
            int i = 0;
            foreach (var e in z.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;
                string target = Util.SafeJoin(dest, e.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
                done += e.Length;
                if (++i % 25 == 0) progress?.Invoke((double)done / total);
            }
        });
        // a zip with one top folder: use what's inside
        var entries = Directory.GetFileSystemEntries(dest);
        if (entries.Length == 1 && Directory.Exists(entries[0]))
        {
            string inner = entries[0], tmp = dest + "_tmp";
            Directory.Move(inner, tmp);
            Directory.Delete(dest);
            Directory.Move(tmp, dest);
        }
        return dest;
    }

    /// <summary>Copies a world (folder or zip) into a server. Returns the world folder name.</summary>
    public static async Task<string> AddWorldAsync(ServerInstance s, string source, string name)
    {
        string tempDir = null;
        try
        {
            string from = source;
            if (File.Exists(source) && source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                tempDir = Path.Combine(Paths.Temp, "world-" + Util.RandomId());
                ZipFile.ExtractToDirectory(source, tempDir);
                from = tempDir;
            }
            if (!Directory.Exists(from)) throw new UserException("Pick a world folder or a .zip file.");
            // find the folder that has level.dat
            string world = IsWorld(from) ? from : Directory.GetDirectories(from, "*", SearchOption.AllDirectories).FirstOrDefault(IsWorld)
                           ?? throw new UserException("No Minecraft world (level.dat) found in there.");
            name = Util.SafeFolderName(string.IsNullOrWhiteSpace(name) ? Path.GetFileName(world) : name).Replace(' ', '_');
            string dest = Path.Combine(s.Folder, name);
            if (Directory.Exists(dest)) throw new UserException($"This server already has a folder called \"{name}\".");
            await Task.Run(() => ServerManager.CopyDirectory(world, dest));
            Util.TryDelete(Path.Combine(dest, "session.lock"));
            return name;
        }
        finally { if (tempDir != null) Util.TryDeleteDir(tempDir); }
    }

    /// <summary>Removes files this app wrote into a folder that turned out not to be the server itself.</summary>
    public static void CleanLeftovers(string dir)
    {
        try
        {
            Util.TryDelete(Path.Combine(dir, ServerInstance.ConfigFileName));
            string props = Path.Combine(dir, "server.properties");
            if (File.Exists(props) && File.ReadAllLines(props).Where(l => l.Trim().Length > 0)
                    .All(l => l.StartsWith("enable-rcon") || l.StartsWith("rcon.") || l.StartsWith("broadcast-rcon")))
                Util.TryDelete(props);
            string eula = Path.Combine(dir, "eula.txt");
            if (File.Exists(eula) && File.ReadAllText(eula) is var et && (et.Contains("Minecraft Server Hosting") || et.Contains("orbicube", StringComparison.OrdinalIgnoreCase) || et.Contains("Ferrite Hosting"))) Util.TryDelete(eula);
        }
        catch { }
    }
}
