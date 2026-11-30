using System.IO.Compression;
using System.Text.Json;

namespace McHost;

/// <summary>
/// Every item's inventory picture, kept in one small pack (data\cache\icons). The app ships none of Mojang's files:
/// on the first start it downloads the game from Mojang in the background, draws every item with IconRenderer and keeps
/// only the pictures (and item names). When a newer Minecraft release comes out, the pack is redrawn the same way.
/// </summary>
public static class IconPack
{
    sealed class Pack
    {
        public string Id, Version;
        public Dictionary<string, byte[]> Icons;
        public Dictionary<string, string> Lang;
    }

    static readonly object gate = new();
    static volatile Pack pack;
    static bool triedDisk;
    static Task job;
    static double progress;
    static string failed;
    static DateTime failedAt, lastNote;

    // items that were renamed: an older server's id -> the pack's picture
    static readonly Dictionary<string, string> Renames = new() { ["grass"] = "short_grass", ["scute"] = "turtle_scute", ["chain"] = "iron_chain" };

    static string Dir => Path.Combine(Paths.Cache, "icons");
    static string Suffix => "-r" + IconRenderer.Version + ".zip";

    static Pack Current
    {
        get
        {
            if (pack == null && !triedDisk)
                lock (gate)
                {
                    if (pack == null && !triedDisk)
                    {
                        triedDisk = true;
                        var f = Directory.Exists(Dir) ? new DirectoryInfo(Dir).GetFiles("*" + Suffix).OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault() : null;
                        if (f != null) pack = Read(f.FullName);
                    }
                }
            return pack;
        }
    }

    static Pack Read(string file)
    {
        try
        {
            var p = new Pack { Icons = new() };
            using var z = ZipFile.OpenRead(file);
            foreach (var e in z.Entries)
            {
                using var es = e.Open();
                var ms = new MemoryStream();
                es.CopyTo(ms);
                if (e.FullName.EndsWith(".png")) p.Icons[e.FullName[..^4]] = ms.ToArray();
                else if (e.FullName == "lang.json") p.Lang = JsonSerializer.Deserialize<Dictionary<string, string>>(ms.ToArray());
                else if (e.FullName == "pack.txt") p.Id = System.Text.Encoding.UTF8.GetString(ms.ToArray()).Trim();
            }
            if (p.Icons.Count == 0 || string.IsNullOrEmpty(p.Id)) return null;
            p.Version = p.Id[..p.Id.LastIndexOf("-r", StringComparison.Ordinal)];
            return p;
        }
        catch (Exception ex) { Log.Warn("Item picture pack could not be read: " + ex.Message); return null; }
    }

    /// <summary>What the UI needs: the pack id (changes with the pack, so cached pictures refresh) and how far the first download is.</summary>
    public static object State => new
    {
        id = Current?.Id ?? "",
        building = job is { IsCompleted: false },
        progress = Math.Round(progress),
        failed,
    };

    /// <summary>Item names from the pack's Minecraft version (used when a server's own files can't be read yet).</summary>
    public static Dictionary<string, string> Lang => Current?.Lang;

    /// <summary>The PNG for an item id (blocks without an item of their own borrow the matching item's picture), or null.</summary>
    public static byte[] Get(string itemId)
    {
        var p = Current;
        if (p == null) { Start(false); return null; }
        string n = (itemId ?? "").Replace("minecraft:", "").ToLowerInvariant();
        if (p.Icons.TryGetValue(n, out var b)) return b;
        if (Renames.TryGetValue(n, out var r) && p.Icons.TryGetValue(r, out b)) return b;
        return IconRenderer.Alias(n) is string a && p.Icons.TryGetValue(Renames.GetValueOrDefault(a, a), out b) ? b : null;
    }

    /// <summary>Every real item of the pack's Minecraft version (each one has a picture).</summary>
    public static IEnumerable<string> Items() => Current?.Icons.Keys.OrderBy(x => x) ?? Enumerable.Empty<string>();

    // ------------------------------------------------------------------ getting the pictures

    /// <summary>
    /// At app start: make (or refresh, after a new Minecraft release) the pack in the background.
    /// Later, when a picture is wanted and there is still no pack, try again (at most every 2 minutes after a failure).
    /// </summary>
    public static void Start(bool appStart, bool retryNow = false)
    {
        lock (gate)
        {
            if (job is { IsCompleted: false }) return;
            if (!appStart && (pack != null || (!retryNow && failed != null && DateTime.Now - failedAt < TimeSpan.FromMinutes(2)))) return;
            job = Task.Run(() => RunAsync(appStart));
        }
    }

    static async Task RunAsync(bool appStart)
    {
        try
        {
            if (appStart) await Task.Delay(TimeSpan.FromSeconds(4), App.Quit.Token);   // let the app finish starting first
            var cur = Current;
            string latest = null;
            try { latest = (await App.Versions.GetManifestAsync(App.Quit.Token))?["latest"]?["release"]?.ToString(); } catch { }
            if (cur != null && (latest == null || cur.Version == latest)) return;   // up to date (or offline: keep the one we have)
            if (latest == null) throw new UserException("Couldn't reach Mojang. Check the internet connection.");
            failed = null;
            progress = 0;
            Note(true);
            string file = await BuildAsync(latest, p => { progress = p; Note(false); }, App.Quit.Token);
            var fresh = Read(file) ?? throw new UserException("The new item pictures could not be read.");
            pack = fresh;
            foreach (var old in new DirectoryInfo(Dir).GetFiles("*.zip").Where(f => !f.FullName.Equals(file, StringComparison.OrdinalIgnoreCase))) Util.TryDelete(old.FullName);
            Util.TryDeleteDir(Path.Combine(Paths.Cache, "assets"));   // left over from older versions of the app
            Log.Info($"Item pictures ready: {fresh.Icons.Count} items from Minecraft {fresh.Version}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            failed = ex is UserException ? ex.Message : "Couldn't get the item pictures: " + ex.Message;
            failedAt = DateTime.Now;
            Log.Warn("Item pictures: " + ex.Message);
        }
        finally
        {
            progress = pack != null ? 100 : progress;
            App.Events.Broadcast("icons", new { id = pack?.Id ?? "", building = false, progress = Math.Round(progress), failed });
        }
    }

    static void Note(bool force)
    {
        if (!force && DateTime.Now - lastNote < TimeSpan.FromMilliseconds(700)) return;
        lastNote = DateTime.Now;
        App.Events.Broadcast("icons", new { id = pack?.Id ?? "", building = true, progress = Math.Round(progress), failed = (string)null });
    }

    /// <summary>Downloads Minecraft's client from Mojang, draws every item and writes the pack (pictures + item names). Returns its path.</summary>
    static async Task<string> BuildAsync(string ver, Action<double> report, CancellationToken ct)
    {
        var vjson = await App.Versions.GetMojangVersionJsonAsync(ver, ct) ?? throw new UserException("Unknown Minecraft version " + ver);
        var client = vjson["downloads"]?["client"] ?? throw new UserException("No client download for " + ver);
        string jar = Path.Combine(Paths.Temp, $"client-{Util.SafeFolderName(ver)}.jar");
        string work = Path.Combine(Paths.Temp, "iconpack-" + Util.SafeFolderName(ver));
        try
        {
            await Util.DownloadAsync(client.Str("url"), jar, (p, _, _) => report(p * 80), ct, expectSha1: client.Str("sha1"));
            Util.TryDeleteDir(work);
            string[] keep =
            {
                "assets/minecraft/items/", "assets/minecraft/models/item/", "assets/minecraft/models/block/",
                "assets/minecraft/textures/item/", "assets/minecraft/textures/block/", "assets/minecraft/textures/entity/",
                "assets/minecraft/textures/colormap/", "assets/minecraft/lang/en_us.json",
            };
            using (var z = ZipFile.OpenRead(jar))
                foreach (var e in z.Entries)
                {
                    if (e.FullName.EndsWith("/") || e.FullName.EndsWith(".mcmeta") || !keep.Any(k => e.FullName.StartsWith(k))) continue;
                    string dest = Path.Combine(work, e.FullName["assets/minecraft/".Length..].Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, true);
                }
            Util.TryDelete(jar);

            // 1.21.4+ list every item in items/; older versions only have item models
            string itemsDir = Path.Combine(work, "items");
            var names = (Directory.Exists(itemsDir)
                ? Directory.GetFiles(itemsDir, "*.json").Select(Path.GetFileNameWithoutExtension)
                : Directory.GetFiles(Path.Combine(work, "models", "item"), "*.json").Select(Path.GetFileNameWithoutExtension)
                    .Where(n => !n.StartsWith("template_") && !n.Contains("_in_hand") && !n.Contains("_pulling") && !n.Contains("_throwing")))
                .Where(n => n != "air").OrderBy(n => n).ToList();
            var renderer = new IconRenderer(work);
            Directory.CreateDirectory(Dir);
            string file = Path.Combine(Dir, Util.SafeFolderName(ver) + Suffix);
            string tmp = file + ".tmp";
            using (var fs = File.Create(tmp))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                for (int i = 0; i < names.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[] png = null;
                    try { png = renderer.Render(names[i]); } catch (Exception ex) { Log.Warn($"Item picture {names[i]}: {ex.Message}"); }
                    if (png != null)
                        using (var es = zip.CreateEntry(names[i] + ".png", CompressionLevel.NoCompression).Open()) es.Write(png);
                    if (i % 40 == 0) report(80 + 20.0 * i / names.Count);
                }
                string langFile = Path.Combine(work, "lang", "en_us.json");
                if (File.Exists(langFile))
                {
                    var all = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langFile));
                    var keepNames = all.Where(kv => kv.Key.StartsWith("item.") || kv.Key.StartsWith("block.") || kv.Key.StartsWith("effect.") ||
                                                    kv.Key.StartsWith("entity.") || kv.Key.StartsWith("enchantment."))
                                       .ToDictionary(kv => kv.Key, kv => kv.Value);
                    using var es = zip.CreateEntry("lang.json", CompressionLevel.SmallestSize).Open();
                    es.Write(JsonSerializer.SerializeToUtf8Bytes(keepNames));
                }
                using (var es = zip.CreateEntry("pack.txt").Open())
                    es.Write(System.Text.Encoding.UTF8.GetBytes($"{ver}-r{IconRenderer.Version}"));
            }
            File.Move(tmp, file, true);
            return file;
        }
        finally
        {
            Util.TryDeleteDir(work);
            Util.TryDelete(jar);
        }
    }
}
