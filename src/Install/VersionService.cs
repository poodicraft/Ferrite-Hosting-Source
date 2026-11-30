using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace McHost;

public sealed class VersionInfo
{
    public string Mc { get; set; }
    public string Loader { get; set; }
    public bool Stable { get; set; } = true;
    public bool Bundled { get; set; }
    public int Java { get; set; }
}

public sealed class VersionList
{
    public string Type { get; set; }
    public List<VersionInfo> Versions { get; set; } = new();
    public bool Offline { get; set; }
    public string Error { get; set; }
}

/// <summary>Lists available versions for every server type (online) merged with the bundled offline ones.</summary>
public sealed class VersionService
{
    readonly ConcurrentDictionary<string, (DateTime at, VersionList list)> cache = new();
    JsonNode manifest;
    DateTime manifestAt;
    readonly SemaphoreSlim manifestGate = new(1, 1);

    public async Task<JsonNode> GetManifestAsync(CancellationToken ct = default)
    {
        if (manifest != null && DateTime.UtcNow - manifestAt < TimeSpan.FromMinutes(20)) return manifest;
        await manifestGate.WaitAsync(ct);
        try
        {
            if (manifest != null && DateTime.UtcNow - manifestAt < TimeSpan.FromMinutes(20)) return manifest;
            string cacheFile = Path.Combine(Paths.Cache, "mojang-manifest.json");
            try
            {
                var text = await Util.GetStringAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json", ct, 20);
                manifest = Json.Parse(text);
                manifestAt = DateTime.UtcNow;
                Util.WriteAllTextAtomic(cacheFile, text);
            }
            catch when (File.Exists(cacheFile) && manifest == null)
            {
                manifest = Json.Parse(File.ReadAllText(cacheFile));
                manifestAt = DateTime.UtcNow.AddMinutes(-15);
            }
            return manifest;
        }
        finally { manifestGate.Release(); }
    }

    public async Task<JsonNode> GetMojangVersionJsonAsync(string mc, CancellationToken ct = default)
    {
        string dir = Path.Combine(Paths.Cache, "versions");
        string file = Path.Combine(dir, Util.SafeFolderName(mc) + ".json");
        if (File.Exists(file)) return Json.Parse(File.ReadAllText(file));
        var m = await GetManifestAsync(ct);
        var entry = m?["versions"]?.AsArray().FirstOrDefault(v => v?.Str("id") == mc);
        if (entry == null) return null;
        var text = await Util.GetStringAsync(entry.Str("url"), ct, 20);
        Util.WriteAllTextAtomic(file, text);
        return Json.Parse(text);
    }

    public async Task<VersionList> GetAsync(string type, bool snapshots, CancellationToken ct = default)
    {
        string key = type + (snapshots ? ":s" : "");
        if (cache.TryGetValue(key, out var c) && DateTime.UtcNow - c.at < TimeSpan.FromMinutes(20)) return c.list;
        var list = new VersionList { Type = type };
        try
        {
            list.Versions = type switch
            {
                "vanilla" => await VanillaAsync(snapshots, ct),
                "paper" or "folia" => await FillAsync(type, snapshots, ct),
                "purpur" => await PurpurAsync(ct),
                "fabric" => await FabricAsync(snapshots, ct),
                "forge" => await ForgeAsync(ct),
                "neoforge" => await NeoForgeAsync(snapshots, ct),
                _ => new List<VersionInfo>(),
            };
        }
        catch (Exception ex)
        {
            list.Offline = true;
            list.Error = ex.Message;
            Log.Warn($"Version list for {type} failed: {ex.Message}");
        }
        // Bundled (offline) templates first.
        foreach (var t in App.Bundle.Templates.Where(t => t.Type == type).OrderByDescending(t => t.Mc, Comparer<string>.Create(Util.CompareMc)))
        {
            var existing = list.Versions.FirstOrDefault(v => v.Mc == t.Mc);
            if (existing != null) list.Versions.Remove(existing);
            list.Versions.Insert(0, new VersionInfo { Mc = t.Mc, Loader = t.Loader, Bundled = true, Java = t.Java });
        }
        list.Versions = list.Versions.OrderByDescending(v => v.Bundled).ThenByDescending(v => v.Mc, Comparer<string>.Create(Util.CompareMc)).ToList();
        if (!list.Offline) cache[key] = (DateTime.UtcNow, list);
        return list;
    }

    async Task<List<VersionInfo>> VanillaAsync(bool snapshots, CancellationToken ct)
    {
        var m = await GetManifestAsync(ct);
        return m["versions"].AsArray()
            .Where(v => v.Str("type") == "release" || (snapshots && v.Str("type") == "snapshot"))
            .Select(v => new VersionInfo { Mc = v.Str("id"), Stable = v.Str("type") == "release" })
            .ToList();
    }

    async Task<List<VersionInfo>> FillAsync(string project, bool snapshots, CancellationToken ct)
    {
        var j = await Util.GetJsonAsync($"https://fill.papermc.io/v3/projects/{project}", ct);
        var res = new List<VersionInfo>();
        foreach (var group in j["versions"].AsObject())
        {
            foreach (var v in group.Value.AsArray())
            {
                string id = v.ToString();
                bool pre = id.Contains("-pre") || id.Contains("-rc") || id.Contains("snapshot");
                if (pre && !snapshots) continue;
                res.Add(new VersionInfo { Mc = id, Stable = !pre });
            }
        }
        return res;
    }

    async Task<List<VersionInfo>> PurpurAsync(CancellationToken ct)
    {
        var j = await Util.GetJsonAsync("https://api.purpurmc.org/v2/purpur", ct);
        return j["versions"].AsArray().Select(v => new VersionInfo { Mc = v.ToString() }).Reverse().ToList();
    }

    async Task<List<VersionInfo>> FabricAsync(bool snapshots, CancellationToken ct)
    {
        var j = await Util.GetJsonAsync("https://meta.fabricmc.net/v2/versions/game", ct);
        return j.AsArray()
            .Where(v => snapshots || v["stable"]?.GetValue<bool>() == true)
            .Select(v => new VersionInfo { Mc = v.Str("version"), Stable = v["stable"]?.GetValue<bool>() == true })
            .ToList();
    }

    async Task<List<VersionInfo>> ForgeAsync(CancellationToken ct)
    {
        var j = await Util.GetJsonAsync("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json", ct);
        var promos = j["promos"].AsObject();
        var mcs = new HashSet<string>();
        foreach (var kv in promos)
        {
            var m = Regex.Match(kv.Key, "^(.*)-(latest|recommended)$");
            if (m.Success) mcs.Add(m.Groups[1].Value);
        }
        return mcs
            .Select(mc =>
            {
                string rec = promos[mc + "-recommended"]?.ToString();
                string lat = promos[mc + "-latest"]?.ToString();
                return new VersionInfo { Mc = mc, Loader = rec ?? lat, Stable = rec != null };
            })
            .OrderByDescending(v => v.Mc, Comparer<string>.Create(Util.CompareMc))
            .ToList();
    }

    async Task<List<string>> NeoForgeRawAsync(CancellationToken ct)
    {
        var j = await Util.GetJsonAsync("https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge", ct);
        return j["versions"].AsArray().Select(v => v.ToString()).ToList();
    }

    /// <summary>NeoForge 21.1.77 -> MC 1.21.1, 20.4.237 -> 1.20.4, 26.3.0.99 -> 26.3, 26.1.2.5 -> 26.1.2</summary>
    public static string NeoForgeToMc(string nf)
    {
        var p = nf.Split('-')[0].Split('.');
        if (p.Length < 3 || !int.TryParse(p[0], out int major)) return null;
        if (major >= 26)
        {
            // year.drop.hotfix.build
            if (p.Length >= 4) return p[2] == "0" ? $"{p[0]}.{p[1]}" : $"{p[0]}.{p[1]}.{p[2]}";
            return $"{p[0]}.{p[1]}";
        }
        if (major < 20) return null;
        return p[1] == "0" ? $"1.{p[0]}" : $"1.{p[0]}.{p[1]}";
    }

    async Task<List<VersionInfo>> NeoForgeAsync(bool snapshots, CancellationToken ct)
    {
        var raw = await NeoForgeRawAsync(ct);
        var byMc = new Dictionary<string, (string stable, string any)>();
        foreach (var v in raw)
        {
            string mc = NeoForgeToMc(v);
            if (mc == null) continue;
            bool beta = v.Contains("-beta") || v.Contains("-alpha");
            byMc.TryGetValue(mc, out var cur);
            // the list is oldest -> newest so later entries win
            if (!beta) cur.stable = v;
            cur.any = v;
            byMc[mc] = cur;
        }
        return byMc
            .Where(kv => kv.Value.stable != null || snapshots || true)
            .Select(kv => new VersionInfo { Mc = kv.Key, Loader = kv.Value.stable ?? kv.Value.any, Stable = kv.Value.stable != null })
            .OrderByDescending(v => v.Mc, Comparer<string>.Create(Util.CompareMc))
            .ToList();
    }

    /// <summary>All loader/build versions for one Minecraft version (advanced picker).</summary>
    public async Task<List<string>> LoaderVersionsAsync(string type, string mc, CancellationToken ct = default)
    {
        switch (type)
        {
            case "paper":
            case "folia":
            {
                var j = await Util.GetJsonAsync($"https://fill.papermc.io/v3/projects/{type}/versions/{mc}/builds", ct);
                return j.AsArray().Select(b => b["id"].ToString()).Take(40).ToList();
            }
            case "purpur":
            {
                var j = await Util.GetJsonAsync($"https://api.purpurmc.org/v2/purpur/{mc}", ct);
                return j["builds"]["all"].AsArray().Select(b => b.ToString()).Reverse().Take(40).ToList();
            }
            case "fabric":
            {
                var j = await Util.GetJsonAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}", ct);
                return j.AsArray().Select(b => b["loader"].Str("version")).Take(40).ToList();
            }
            case "forge":
            {
                var xml = XDocument.Parse(await Util.GetStringAsync("https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml", ct));
                return xml.Descendants("version").Select(v => v.Value)
                    .Where(v => v.StartsWith(mc + "-"))
                    .Select(v => v[(mc.Length + 1)..])
                    .Reverse().Take(40).ToList();
            }
            case "neoforge":
            {
                var raw = await NeoForgeRawAsync(ct);
                return raw.Where(v => NeoForgeToMc(v) == mc).Reverse().Take(40).ToList();
            }
        }
        return new List<string>();
    }
}
