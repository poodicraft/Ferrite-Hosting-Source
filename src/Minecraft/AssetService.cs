using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McHost;

/// <summary>
/// Friendly names (from the server jar's own language file - works offline) and player heads.
/// Item pictures are drawn on this PC from Mojang's game files (see IconPack).
/// </summary>
public sealed class AssetService
{
    readonly ConcurrentDictionary<string, Dictionary<string, string>> langs = new();

    static string LangCache(string ver) => Path.Combine(Paths.Cache, "lang", Util.SafeFolderName(ver) + ".json");

    // ------------------------------------------------------------------ language

    public Dictionary<string, string> GetLang(ServerInstance s)
    {
        string ver = s.Config.McVersion ?? "unknown";
        if (langs.TryGetValue(ver, out var cached)) return cached;
        var file = LangCache(ver);
        Dictionary<string, string> d = null;
        if (File.Exists(file))
        {
            try { d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)); } catch { }
        }
        if (d == null)
        {
            d = ExtractLangFromServer(s);
            if (d != null)
            {
                // keep only what the UI needs
                d = d.Where(kv => kv.Key.StartsWith("item.") || kv.Key.StartsWith("block.") || kv.Key.StartsWith("effect.") ||
                                  kv.Key.StartsWith("entity.") || kv.Key.StartsWith("enchantment.") || kv.Key.StartsWith("stat.") ||
                                  kv.Key.StartsWith("gamerule.") || kv.Key.StartsWith("advancements.") || kv.Key.StartsWith("biome."))
                     .ToDictionary(kv => kv.Key, kv => kv.Value);
                try { Util.WriteAllTextAtomic(file, JsonSerializer.Serialize(d)); } catch { }
            }
        }
        if (d == null || d.Count == 0) return IconPack.Lang ?? new Dictionary<string, string>();   // the picture pack's names until the server's own files exist
        langs[ver] = d;
        return d;
    }

    Dictionary<string, string> ExtractLangFromServer(ServerInstance s)
    {
        var candidates = new List<string>();
        void Add(string p) { if (File.Exists(p)) candidates.Add(p); }
        Add(Path.Combine(s.Folder, "server.jar"));
        foreach (var dir in new[] { "versions", "cache", Path.Combine("libraries", "net", "minecraft", "server") })
        {
            var full = Path.Combine(s.Folder, dir);
            if (Directory.Exists(full)) candidates.AddRange(Directory.GetFiles(full, "*.jar", SearchOption.AllDirectories));
        }
        // bundled vanilla jar for the same version
        if (App.Bundle.TryFind("vanilla", s.Config.McVersion, null, out var t))
        {
            var f = t.Files.FirstOrDefault(x => x[0] == "server.jar");
            if (f != null) Add(Path.Combine(Paths.BundleDir, "store", f[1][..2], f[1]));
        }
        foreach (var jar in candidates.OrderByDescending(c => c.Contains("extra")).ThenBy(c => new FileInfo(c).Length))
        {
            try
            {
                var d = ReadLangFromJar(File.OpenRead(jar), 0);
                if (d != null) return d;
            }
            catch { }
        }
        return null;
    }

    static Dictionary<string, string> ReadLangFromJar(Stream s, int depth)
    {
        using var z = new ZipArchive(s, ZipArchiveMode.Read);
        var e = z.GetEntry("assets/minecraft/lang/en_us.json");
        if (e != null)
        {
            using var r = new StreamReader(e.Open());
            return JsonSerializer.Deserialize<Dictionary<string, string>>(r.ReadToEnd());
        }
        if (depth > 0) return null;
        // 1.18+ bundler jars keep the real server jar inside META-INF/versions
        var inner = z.Entries.FirstOrDefault(x => x.FullName.StartsWith("META-INF/versions/") && x.FullName.EndsWith(".jar"));
        if (inner == null) return null;
        var ms = new MemoryStream();
        using (var es = inner.Open()) es.CopyTo(ms);
        ms.Position = 0;
        return ReadLangFromJar(ms, depth + 1);
    }

    // ------------------------------------------------------------------ player heads

    public async Task<string> HeadAsync(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 40 || key.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.')))
            return null;
        string dir = Path.Combine(Paths.Cache, "heads");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, key.ToLowerInvariant() + ".png");
        if (File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromDays(3)) return file;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var bytes = await Util.Http.GetByteArrayAsync($"https://mc-heads.net/avatar/{key}/64", cts.Token);
            if (bytes.Length > 100) { Util.WriteAllBytesAtomic(file, bytes); return file; }
        }
        catch { }
        return File.Exists(file) ? file : null;
    }
}
