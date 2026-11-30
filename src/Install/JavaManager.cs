using System.IO.Compression;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>Finds bundled Java runtimes and downloads missing ones (Eclipse Temurin) when needed.</summary>
public sealed class JavaManager
{
    public sealed record JavaInstall(int Major, string Version, string Home, string Exe, string Source);

    readonly SemaphoreSlim downloadGate = new(1, 1);

    public List<JavaInstall> List()
    {
        var res = new List<JavaInstall>();
        foreach (var (root, source) in new[] { (Paths.BundledJava, "bundled"), (Paths.JavaDownloads, "downloaded") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var exe = Path.Combine(dir, "bin", "java.exe");
                if (!File.Exists(exe)) continue;
                var (major, ver) = ReadRelease(dir);
                if (major > 0) res.Add(new JavaInstall(major, ver, dir, exe, source));
            }
        }
        return res.OrderByDescending(j => j.Major).ToList();
    }

    static (int, string) ReadRelease(string home)
    {
        try
        {
            var rel = Path.Combine(home, "release");
            if (File.Exists(rel))
            {
                var m = Regex.Match(File.ReadAllText(rel), "JAVA_VERSION=\"([^\"]+)\"");
                if (m.Success) return (MajorOf(m.Groups[1].Value), m.Groups[1].Value);
            }
        }
        catch { }
        var dm = Regex.Match(Path.GetFileName(home), @"(\d+)");
        return dm.Success ? (int.Parse(dm.Groups[1].Value), dm.Groups[1].Value) : (0, "");
    }

    static int MajorOf(string v)
    {
        var parts = v.Split('.', '_', '+', '-');
        if (parts[0] == "1" && parts.Length > 1) return int.TryParse(parts[1], out var m1) ? m1 : 0;
        return int.TryParse(parts[0], out var m) ? m : 0;
    }

    /// <summary>Best guess of the Java version a Minecraft version needs.</summary>
    public static int GuessJava(string mc)
    {
        var v = Util.ParseVer(mc);
        if (v[0] >= 26) return 25;
        if (v[0] == 1)
        {
            int minor = v.Length > 1 ? v[1] : 0, patch = v.Length > 2 ? v[2] : 0;
            if (minor >= 21 || (minor == 20 && patch >= 5)) return 21;
            if (minor >= 17) return 17;
            return 8;
        }
        return 21;
    }

    public async Task<int> RequiredForAsync(string mc, CancellationToken ct = default)
    {
        try
        {
            var j = await App.Versions.GetMojangVersionJsonAsync(mc, ct);
            var major = j?["javaVersion"]?["majorVersion"]?.GetValue<int>();
            if (major is > 0)
            {
                // Java 16 builds are hard to find - 17 runs those versions fine.
                return major == 16 ? 17 : major.Value;
            }
        }
        catch { }
        return GuessJava(mc);
    }

    public JavaInstall Find(int major) => List().Where(j => j.Major == major).OrderBy(j => j.Source == "bundled" ? 0 : 1).FirstOrDefault();

    /// <summary>Returns java.exe for the given major version, downloading it if it is not there yet.</summary>
    public async Task<JavaInstall> EnsureAsync(int major, Action<string, double> progress = null, CancellationToken ct = default)
    {
        var have = Find(major);
        if (have != null) return have;
        await downloadGate.WaitAsync(ct);
        try
        {
            have = Find(major);
            if (have != null) return have;
            progress?.Invoke($"Downloading Java {major}", 0);
            string link = null;
            foreach (var imageType in new[] { "jre", "jdk" })
            {
                try
                {
                    var arr = await Util.GetJsonAsync($"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture=x64&image_type={imageType}&os=windows&vendor=eclipse", ct);
                    foreach (var a in arr.AsArray())
                    {
                        var pkg = a?["binary"]?["package"];
                        var l = pkg?.Str("link");
                        if (l != null && l.EndsWith(".zip")) { link = l; break; }
                    }
                }
                catch (Exception ex) { Log.Warn($"Adoptium lookup failed for {major}/{imageType}: {ex.Message}"); }
                if (link != null) break;
            }
            if (link == null) throw new UserException($"Java {major} is needed but could not be downloaded. Check your internet connection.");
            Directory.CreateDirectory(Paths.Temp);
            string zip = Path.Combine(Paths.Temp, $"java-{major}.zip");
            await Util.DownloadAsync(link, zip, (p, _, _) => progress?.Invoke($"Downloading Java {major}", p * 0.85), ct);
            progress?.Invoke($"Installing Java {major}", 0.9);
            string extract = Path.Combine(Paths.Temp, $"java-{major}-extract");
            Util.TryDeleteDir(extract);
            ZipFile.ExtractToDirectory(zip, extract);
            var inner = Directory.GetDirectories(extract).FirstOrDefault(d => File.Exists(Path.Combine(d, "bin", "java.exe"))) ?? extract;
            string dest = Path.Combine(Paths.JavaDownloads, $"java-{major}");
            Util.TryDeleteDir(dest);
            Directory.CreateDirectory(Paths.JavaDownloads);
            Directory.Move(inner, dest);
            Util.TryDeleteDir(extract);
            Util.TryDelete(zip);
            progress?.Invoke($"Java {major} ready", 1);
            return Find(major) ?? throw new UserException($"Java {major} install failed.");
        }
        finally
        {
            downloadGate.Release();
        }
    }

    /// <summary>Picks java.exe for a server: its custom path, else the required version (downloaded if needed).</summary>
    public async Task<string> ResolveForServerAsync(ServerConfig cfg, Action<string, double> progress, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(cfg.JavaPath))
        {
            if (File.Exists(cfg.JavaPath)) return cfg.JavaPath;
            throw new UserException($"The custom Java path does not exist: {cfg.JavaPath}");
        }
        int major = cfg.JavaVersion > 0 ? cfg.JavaVersion : await RequiredForAsync(cfg.McVersion, ct);
        try
        {
            return (await EnsureAsync(major, progress, ct)).Exe;
        }
        catch (UserException)
        {
            // Offline fallback: a newer Java usually still runs vanilla-based servers.
            var newer = List().Where(j => j.Major >= major).OrderBy(j => j.Major).FirstOrDefault();
            if (newer != null) return newer.Exe;
            throw;
        }
    }
}
