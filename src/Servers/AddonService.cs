using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>Plugins (Paper/Purpur), mods (Fabric/Forge/NeoForge) and datapacks (Vanilla) + Modrinth search/install.</summary>
public static class AddonService
{
    public static string Folder(ServerInstance s)
    {
        string kind = ServerTypes.Get(s.Config.Type)?.Addons;
        return kind switch
        {
            "plugins" => Path.Combine(s.Folder, "plugins"),
            "mods" => Path.Combine(s.Folder, "mods"),
            _ => Path.Combine(s.WorldPath, "datapacks"),
        };
    }

    public static object List(ServerInstance s)
    {
        string dir = Folder(s);
        string kind = ServerTypes.Get(s.Config.Type)?.Addons ?? "datapacks";
        var items = new List<object>();
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir).OrderBy(Path.GetFileName))
            {
                string name = Path.GetFileName(f);
                bool enabled;
                if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) enabled = true;
                else if (name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)) enabled = false;
                else if (kind == "datapacks" && (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))) enabled = true;
                else if (kind == "datapacks" && name.EndsWith(".zip.disabled", StringComparison.OrdinalIgnoreCase)) enabled = false;
                else continue;
                var meta = ReadMeta(f);
                items.Add(new
                {
                    file = name,
                    enabled,
                    size = new FileInfo(f).Length,
                    modified = File.GetLastWriteTime(f),
                    name = meta.name ?? Regex.Replace(name, @"(\.jar|\.zip)(\.disabled)?$", ""),
                    version = meta.version,
                    description = meta.description,
                    authors = meta.authors,
                    hasIcon = meta.icon != null,
                });
            }
            if (kind == "datapacks")
                foreach (var d in Directory.GetDirectories(dir))
                    items.Add(new { file = Path.GetFileName(d), enabled = true, size = 0L, modified = Directory.GetLastWriteTime(d), name = Path.GetFileName(d), version = (string)null, description = "Datapack folder", authors = (string)null, hasIcon = false });
        }
        return new { kind, folder = dir, items };
    }

    public static (string name, string version, string description, string authors, string icon) ReadMeta(string jarPath)
    {
        try
        {
            using var z = ZipFile.OpenRead(jarPath);
            string Read(string n)
            {
                var e = z.GetEntry(n);
                if (e == null) return null;
                using var r = new StreamReader(e.Open());
                return r.ReadToEnd();
            }
            var fabric = Read("fabric.mod.json") ?? Read("quilt.mod.json");
            if (fabric != null)
            {
                var j = Json.Parse(fabric);
                var q = j["quilt_loader"]?["metadata"];
                string authors = null;
                if (j["authors"] is JsonArray arr) authors = string.Join(", ", arr.Select(a => a is JsonObject ao ? ao.Str("name") : a?.ToString()).Where(x => x != null).Take(4));
                string icon = j["icon"] is JsonValue iv ? iv.ToString() : j["icon"] is JsonObject io ? io.Select(kv => kv.Value?.ToString()).LastOrDefault() : null;
                return (j.Str("name") ?? q?.Str("name") ?? j.Str("id"), j.Str("version") ?? j["quilt_loader"]?.Str("version"), j.Str("description") ?? q?.Str("description"), authors, icon);
            }
            var toml = Read("META-INF/neoforge.mods.toml") ?? Read("META-INF/mods.toml");
            if (toml != null)
            {
                string T(string key)
                {
                    var m = Regex.Match(toml, @"(?m)^\s*" + key + @"\s*=\s*(?:""""""([\s\S]*?)""""""|""([^""]*)""|'([^']*)')");
                    return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim() : null;
                }
                string version = T("version");
                if (version == null || version.Contains("${"))
                {
                    var mf = Read("META-INF/MANIFEST.MF");
                    var mv = mf != null ? Regex.Match(mf, @"Implementation-Version:\s*(\S+)") : Match.Empty;
                    version = mv.Success ? mv.Groups[1].Value : version;
                }
                return (T("displayName") ?? T("modId"), version, T("description"), T("authors"), T("logoFile"));
            }
            var yml = Read("paper-plugin.yml") ?? Read("plugin.yml");
            if (yml != null)
            {
                string Y(string key)
                {
                    var m = Regex.Match(yml, @"(?m)^" + key + @":\s*['""]?(.+?)['""]?\s*$");
                    return m.Success ? m.Groups[1].Value : null;
                }
                string authors = Y("author");
                var am = Regex.Match(yml, @"(?m)^authors:\s*\[(.*)\]");
                if (am.Success) authors = am.Groups[1].Value.Replace("'", "").Replace("\"", "");
                return (Y("name"), Y("version"), Y("description"), authors, null);
            }
            var pack = Read("pack.mcmeta");
            if (pack != null)
            {
                var j = Json.Parse(pack);
                var d = j["pack"]?["description"];
                return (null, null, d is JsonValue ? d.ToString() : d?["text"]?.ToString(), null, Read("pack.png") != null ? "pack.png" : null);
            }
        }
        catch { }
        return (null, null, null, null, null);
    }

    public static byte[] Icon(ServerInstance s, string file)
    {
        string path = Util.SafeJoin(Folder(s), file);
        var meta = ReadMeta(path);
        if (meta.icon == null) return null;
        using var z = ZipFile.OpenRead(path);
        var e = z.GetEntry(meta.icon.TrimStart('/'));
        if (e == null || e.Length > 2_000_000) return null;
        using var ms = new MemoryStream();
        using (var es = e.Open()) es.CopyTo(ms);
        return ms.ToArray();
    }

    public static void Toggle(ServerInstance s, string file)
    {
        string path = Util.SafeJoin(Folder(s), file);
        if (!File.Exists(path)) throw new UserException("Not found.", 404);
        string dest = path.EndsWith(".disabled") ? path[..^".disabled".Length] : path + ".disabled";
        File.Move(path, dest, true);
    }

    public static void Delete(ServerInstance s, string file)
    {
        string path = Util.SafeJoin(Folder(s), file);
        if (Directory.Exists(path)) Util.DeleteDirectory(path);
        else Util.TryDelete(path);
    }

    // ------------------------------------------------------------------ Modrinth

    static (string projectType, string[] loaders) ModrinthFilter(ServerInstance s) => s.Config.Type switch
    {
        "paper" => ("plugin", new[] { "paper", "spigot", "bukkit" }),
        "purpur" => ("plugin", new[] { "purpur", "paper", "spigot", "bukkit" }),
        "folia" => ("plugin", new[] { "folia" }),
        "fabric" => ("mod", new[] { "fabric" }),
        "forge" => ("mod", new[] { "forge" }),
        "neoforge" => ("mod", new[] { "neoforge" }),
        _ => ("datapack", new[] { "datapack" }),
    };

    public static async Task<object> SearchAsync(ServerInstance s, string query, int offset)
    {
        var (ptype, loaders) = ModrinthFilter(s);
        var facets = new JsonArray(
            new JsonArray($"project_type:{ptype}"),
            new JsonArray(loaders.Select(l => (JsonNode)$"categories:{l}").ToArray()),
            new JsonArray($"versions:{s.Config.McVersion}"));
        if (ptype == "mod") facets.Add(new JsonArray("server_side:required", "server_side:optional"));
        string url = $"https://api.modrinth.com/v2/search?limit=24&offset={offset}&index={(string.IsNullOrWhiteSpace(query) ? "downloads" : "relevance")}" +
                     $"&query={Uri.EscapeDataString(query ?? "")}&facets={Uri.EscapeDataString(facets.ToJsonString())}";
        var j = await Util.GetJsonAsync(url);
        var hits = j["hits"].AsArray().Select(h => new
        {
            id = h.Str("project_id"),
            slug = h.Str("slug"),
            title = h.Str("title"),
            description = h.Str("description"),
            author = h.Str("author"),
            downloads = h["downloads"]?.GetValue<long>() ?? 0,
            icon = h.Str("icon_url"),
            categories = h["categories"]?.AsArray().Select(c => c.ToString()).ToList(),
        }).ToList();
        return new { hits, total = j["total_hits"]?.GetValue<int>() ?? hits.Count };
    }

    /// <param name="anyVersion">When nothing is made for this exact Minecraft version, take the newest one for the same
    /// server type (featured add-ons: popular plugins often run fine on a newer Minecraft before their update is out).</param>
    public static async Task<object> InstallAsync(ServerInstance s, string projectId, bool anyVersion = false)
    {
        var notes = new List<string>();
        var installed = await InstallRecursiveAsync(s, projectId, new HashSet<string>(), anyVersion, notes);
        return new { installed, note = notes.FirstOrDefault() };
    }

    static async Task<List<string>> InstallRecursiveAsync(ServerInstance s, string projectId, HashSet<string> seen, bool anyVersion = false, List<string> notes = null)
    {
        if (!seen.Add(projectId)) return new List<string>();
        var (_, loaders) = ModrinthFilter(s);
        string url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version" +
                     $"?loaders={Uri.EscapeDataString(new JsonArray(loaders.Select(l => (JsonNode)l).ToArray()).ToJsonString())}";
        var versions = (await Util.GetJsonAsync(url + $"&game_versions={Uri.EscapeDataString(new JsonArray(s.Config.McVersion).ToJsonString())}")).AsArray();
        if (versions.Count == 0 && anyVersion)
        {
            versions = (await Util.GetJsonAsync(url)).AsArray();
            var newest = versions.FirstOrDefault(x => x.Str("version_type") == "release") ?? versions.FirstOrDefault();
            if (newest != null)
                notes?.Add($"There's no version made for Minecraft {s.Config.McVersion} yet, so the newest one (made for {newest["game_versions"]?.AsArray().LastOrDefault()}) was added. It usually works - check the console after starting.");
        }
        if (versions.Count == 0) throw new UserException($"No version of this project works with {ServerTypes.Get(s.Config.Type)?.Name} {s.Config.McVersion}.");
        var v = versions.FirstOrDefault(x => x.Str("version_type") == "release") ?? versions[0];
        var files = v["files"].AsArray();
        var file = files.FirstOrDefault(f => f["primary"]?.GetValue<bool>() == true) ?? files[0];
        string dir = Folder(s);
        Directory.CreateDirectory(dir);
        string name = Path.GetFileName(file.Str("filename"));
        await Util.DownloadAsync(file.Str("url"), Path.Combine(dir, name), expectSha1: file["hashes"]?.Str("sha1"));
        var installed = new List<string> { name };
        foreach (var dep in v["dependencies"]?.AsArray() ?? new JsonArray())
        {
            if (dep.Str("dependency_type") != "required" || dep.Str("project_id") is not string pid) continue;
            try { installed.AddRange(await InstallRecursiveAsync(s, pid, seen, anyVersion, notes)); }
            catch (Exception ex) { Log.Warn("Dependency install failed: " + ex.Message); }
        }
        return installed;
    }
}
