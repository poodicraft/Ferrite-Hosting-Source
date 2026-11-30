namespace McHost;

public sealed class LaunchInfo
{
    public string Kind { get; set; } = "jar";   // jar | argsfile
    public string Jar { get; set; }
    public string ArgsFile { get; set; }
    public List<string> JvmArgsFiles { get; set; } = new();   // e.g. user_jvm_args.txt
}

public sealed class BundleTemplate
{
    public string Type { get; set; }
    public string Mc { get; set; }
    public string Loader { get; set; }
    public int Java { get; set; }
    public LaunchInfo Launch { get; set; }
    public long Size { get; set; }
    public DateTime BuiltAt { get; set; }
    /// <summary>[relative path, sha1, size]</summary>
    public List<string[]> Files { get; set; } = new();
}

public sealed class BundleIndex
{
    public int Version { get; set; } = 1;
    public List<BundleTemplate> Templates { get; set; } = new();
}

/// <summary>
/// Offline server templates shipped next to the app (resources/servers). Files are stored once by
/// their SHA-1 (store/ab/abcdef...) because many server types share the same Minecraft jar and libraries.
/// </summary>
public sealed class BundleStore
{
    public List<BundleTemplate> Templates { get; private set; } = new();
    string IndexFile => Path.Combine(Paths.BundleDir, "templates.json");
    string StoreDir => Path.Combine(Paths.BundleDir, "store");

    public void Load()
    {
        var idx = Json.ReadFile<BundleIndex>(IndexFile);
        Templates = idx?.Templates ?? new List<BundleTemplate>();
        // Drop templates whose files are missing (e.g. a partially copied folder).
        Templates = Templates.Where(t => t.Files.All(f => File.Exists(StorePath(f[1])))).ToList();
        Log.Info($"Bundle: {Templates.Count} offline templates");
    }

    string StorePath(string sha1) => Path.Combine(StoreDir, sha1[..2], sha1);

    public bool TryFind(string type, string mc, string loader, out BundleTemplate template)
    {
        template = Templates.FirstOrDefault(t => t.Type == type && t.Mc == mc && (string.IsNullOrEmpty(loader) || t.Loader == loader));
        return template != null;
    }

    public async Task ApplyAsync(BundleTemplate t, string dest, Action<double> progress, CancellationToken ct)
    {
        long total = Math.Max(1, t.Size), done = 0;
        int i = 0;
        foreach (var f in t.Files)
        {
            ct.ThrowIfCancellationRequested();
            string target = Util.SafeJoin(dest, f[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await Task.Run(() => File.Copy(StorePath(f[1]), target, true), ct);
            done += long.Parse(f[2]);
            if (++i % 20 == 0 || done == total) progress?.Invoke((double)done / total);
        }
        progress?.Invoke(1);
    }

    /// <summary>Adds every file of a prepared server folder to the store and records the template.</summary>
    public BundleTemplate AddFromFolder(string folder, string type, string mc, string loader, int java, LaunchInfo launch)
    {
        var t = new BundleTemplate { Type = type, Mc = mc, Loader = loader, Java = java, Launch = launch, BuiltAt = DateTime.UtcNow };
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(folder, file).Replace('\\', '/');
            string sha = Util.Sha1File(file);
            long size = new FileInfo(file).Length;
            string sp = StorePath(sha);
            if (!File.Exists(sp))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(sp)!);
                File.Copy(file, sp);
            }
            t.Files.Add(new[] { rel, sha, size.ToString() });
            t.Size += size;
        }
        Templates.RemoveAll(x => x.Type == type && x.Mc == mc);
        Templates.Add(t);
        Save();
        return t;
    }

    public void Save()
    {
        Json.WriteFile(IndexFile, new BundleIndex { Templates = Templates });
    }

    /// <summary>Removes store files no template uses any more.</summary>
    public void Prune()
    {
        var used = new HashSet<string>(Templates.SelectMany(t => t.Files.Select(f => f[1])));
        if (!Directory.Exists(StoreDir)) return;
        foreach (var f in Directory.EnumerateFiles(StoreDir, "*", SearchOption.AllDirectories).ToList())
            if (!used.Contains(Path.GetFileName(f))) Util.TryDelete(f);
    }

    public long StoreSize() => Directory.Exists(StoreDir) ? Util.DirSize(StoreDir) : 0;
}
