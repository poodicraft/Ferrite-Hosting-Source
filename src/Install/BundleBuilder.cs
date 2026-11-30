namespace McHost;

/// <summary>
/// "--build-bundle" mode: downloads and pre-installs the latest version of every server type into
/// resources/servers so the app can create those servers without internet.
/// </summary>
public static class BundleBuilder
{
    public static async Task<int> RunAsync(AppOptions o)
    {
        try
        {
            string latest = (await App.Versions.GetManifestAsync())["latest"]["release"].ToString();
            var targets = new List<(string type, string mc)>();
            if (o.BundleSpec == "default" || string.IsNullOrWhiteSpace(o.BundleSpec))
            {
                foreach (var t in new[] { "vanilla", "paper", "purpur", "fabric", "forge", "neoforge" }) targets.Add((t, latest));
            }
            else
            {
                foreach (var part in o.BundleSpec.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split(':');
                    targets.Add((kv[0].Trim(), kv.Length > 1 ? kv[1].Trim() : latest));
                }
            }
            Log.Info($"Building offline bundle for: {string.Join(", ", targets.Select(t => t.type + " " + t.mc))}");
            foreach (var (type, mc) in targets)
            {
                string work = Path.Combine(Paths.Data, "bundle-build", $"{type}-{mc}");
                Util.TryDeleteDir(work);
                Directory.CreateDirectory(work);
                Log.Info($"== {type} {mc} ==");
                string lastStep = "";
                var res = await App.Installer.InstallAsync(type, mc, null, work, (s, p) =>
                {
                    string step = s.Split('(')[0].Trim();
                    if (step != lastStep) { lastStep = step; Log.Info($"   {s}"); }
                }, CancellationToken.None, allowBundle: false);
                Cleanup(work);
                var tpl = App.Bundle.AddFromFolder(work, type, mc, res.Loader, res.Java, res.Launch);
                Log.Info($"   added {type} {mc} (loader {res.Loader ?? "-"}, java {res.Java}, {tpl.Files.Count} files, {Util.FormatBytes(tpl.Size)})");
                Util.TryDeleteDir(work);
            }
            App.Bundle.Prune();
            Log.Info($"Bundle ready. Store size: {Util.FormatBytes(App.Bundle.StoreSize())}");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Bundle build failed", ex);
            return 1;
        }
    }

    static void Cleanup(string dir)
    {
        foreach (var name in new[] { "logs", "crash-reports" }) Util.TryDeleteDir(Path.Combine(dir, name));
        foreach (var f in Directory.GetFiles(dir, "*.log")) Util.TryDelete(f);
        foreach (var f in new[] { "eula.txt", "server.properties", "usercache.json" }) Util.TryDelete(Path.Combine(dir, f));
    }
}
