using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

public sealed class InstallResult
{
    public LaunchInfo Launch;
    public int Java;
    public string Loader;
    public bool FromBundle;
}

/// <summary>Installs a server type into a folder: from the offline bundle when possible, otherwise from the internet.</summary>
public sealed class Installer
{
    public async Task<InstallResult> InstallAsync(string type, string mc, string loader, string dir,
        Action<string, double> progress, CancellationToken ct, bool allowBundle = true)
    {
        Directory.CreateDirectory(dir);
        progress ??= (_, _) => { };
        if (allowBundle && App.Bundle.TryFind(type, mc, loader, out var tpl))
        {
            progress("Copying offline server files", 0);
            await App.Bundle.ApplyAsync(tpl, dir, p => progress("Copying offline server files", p), ct);
            return new InstallResult { Launch = tpl.Launch, Java = tpl.Java, Loader = tpl.Loader, FromBundle = true };
        }

        progress("Checking Java", 0.01);
        int javaMajor = await App.Java.RequiredForAsync(mc, ct);
        Func<Task<string>> javaExe = async () => (await App.Java.EnsureAsync(javaMajor, (s, p) => progress(s, 0.05 + p * 0.2), ct)).Exe;

        var res = type switch
        {
            "vanilla" => await InstallVanillaAsync(mc, dir, progress, ct),
            "paper" or "folia" or "purpur" => await InstallPaperLikeAsync(type, mc, loader, dir, javaExe, progress, ct),
            "fabric" => await InstallFabricAsync(mc, loader, dir, javaExe, progress, ct),
            "forge" => await InstallForgeAsync(mc, loader, dir, javaExe, progress, ct),
            "neoforge" => await InstallNeoForgeAsync(mc, loader, dir, javaExe, progress, ct),
            _ => throw new UserException("Unknown server type: " + type),
        };
        res.Java = javaMajor;
        progress("Done", 1);
        return res;
    }

    static Action<double, long, long> Dl(Action<string, double> progress, string label, double from, double to) =>
        (p, done, total) => progress($"{label} ({Util.FormatBytes(done)}{(total > 0 ? " / " + Util.FormatBytes(total) : "")})", from + Math.Max(0, p) * (to - from));

    async Task<InstallResult> InstallVanillaAsync(string mc, string dir, Action<string, double> progress, CancellationToken ct)
    {
        var v = await App.Versions.GetMojangVersionJsonAsync(mc, ct) ?? throw new UserException($"Minecraft {mc} was not found.");
        var server = v["downloads"]?["server"] ?? throw new UserException($"Minecraft {mc} has no server download.");
        await Util.DownloadAsync(server.Str("url"), Path.Combine(dir, "server.jar"), Dl(progress, "Downloading Minecraft server", 0.25, 0.95), ct, expectSha1: server.Str("sha1"));
        return new InstallResult { Launch = new LaunchInfo { Kind = "jar", Jar = "server.jar" }, Loader = null };
    }

    async Task<InstallResult> InstallPaperLikeAsync(string project, string mc, string loader, string dir, Func<Task<string>> javaExe,
        Action<string, double> progress, CancellationToken ct)
    {
        string url, fileName, build, sha256 = null;
        string label = ServerTypes.Get(project)?.Name ?? project;
        if (project == "purpur")
        {
            build = loader;
            if (string.IsNullOrEmpty(build))
            {
                var j = await Util.GetJsonAsync($"https://api.purpurmc.org/v2/purpur/{mc}", ct);
                build = j["builds"]?["latest"]?.ToString() ?? throw new UserException($"No Purpur build for {mc}.");
            }
            url = $"https://api.purpurmc.org/v2/purpur/{mc}/{build}/download";
            fileName = $"purpur-{mc}-{build}.jar";
        }
        else
        {
            var builds = (await Util.GetJsonAsync($"https://fill.papermc.io/v3/projects/{project}/versions/{mc}/builds", ct)).AsArray();
            if (builds.Count == 0) throw new UserException($"No {label} build for {mc}.");
            JsonNode pick = null;
            if (!string.IsNullOrEmpty(loader)) pick = builds.FirstOrDefault(b => b["id"]?.ToString() == loader);
            pick ??= builds.FirstOrDefault(b => b.Str("channel") == "STABLE") ?? builds[0];
            build = pick["id"].ToString();
            var d = pick["downloads"]?["server:default"] ?? throw new UserException($"{label} build {build} has no server download.");
            url = d.Str("url");
            fileName = d.Str("name") ?? $"{project}-{mc}-{build}.jar";
            sha256 = d["checksums"]?.Str("sha256");
        }
        string jar = Path.Combine(dir, fileName);
        await Util.DownloadAsync(url, jar, Dl(progress, $"Downloading {label}", 0.25, 0.6), ct, expectSha256: sha256);

        // Paperclip needs the original Mojang jar; download it now so the first start works offline.
        var ctx = ReadDownloadContext(jar);
        if (ctx != null)
        {
            string target = Path.Combine(dir, "cache", ctx.Value.file);
            await Util.DownloadAsync(ctx.Value.url, target, Dl(progress, "Downloading Minecraft", 0.6, 0.85), ct, expectSha256: ctx.Value.sha256);
            progress($"Patching {label}", 0.88);
            string java = await javaExe();
            int code = await ProcessRunner.RunAsync(java, new[] { "-Dpaperclip.patchonly=true", "-jar", fileName }, dir,
                line => progress($"Patching {label}: {Trim(line)}", 0.9), ct, TimeSpan.FromMinutes(10));
            if (code != 0) Log.Warn($"Paperclip patch exited with {code} (the server will patch itself on first start)");
        }
        return new InstallResult { Launch = new LaunchInfo { Kind = "jar", Jar = fileName }, Loader = build };
    }

    static (string sha256, string url, string file)? ReadDownloadContext(string jar)
    {
        try
        {
            using var z = ZipFile.OpenRead(jar);
            var e = z.GetEntry("META-INF/download-context");
            if (e == null) return null;
            using var r = new StreamReader(e.Open());
            var parts = r.ReadToEnd().Trim().Split('\t');
            return parts.Length >= 3 ? (parts[0], parts[1], parts[2]) : null;
        }
        catch { return null; }
    }

    async Task<InstallResult> InstallFabricAsync(string mc, string loader, string dir, Func<Task<string>> javaExe,
        Action<string, double> progress, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(loader))
        {
            var loaders = (await Util.GetJsonAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}", ct)).AsArray();
            if (loaders.Count == 0) throw new UserException($"Fabric does not support Minecraft {mc} yet.");
            var stable = loaders.FirstOrDefault(l => l["loader"]?["stable"]?.GetValue<bool>() == true) ?? loaders[0];
            loader = stable["loader"].Str("version");
        }
        var installers = (await Util.GetJsonAsync("https://meta.fabricmc.net/v2/versions/installer", ct)).AsArray();
        var inst = installers.FirstOrDefault(i => i["stable"]?.GetValue<bool>() == true) ?? installers[0];
        string iv = inst.Str("version");
        string instJar = Path.Combine(dir, "fabric-installer.jar");
        await Util.DownloadAsync(inst.Str("url") ?? $"https://maven.fabricmc.net/net/fabricmc/fabric-installer/{iv}/fabric-installer-{iv}.jar",
            instJar, Dl(progress, "Downloading Fabric installer", 0.25, 0.35), ct);
        string java = await javaExe();
        progress("Installing Fabric (downloads Minecraft + libraries)", 0.4);
        int lines = 0;
        int code = await ProcessRunner.RunAsync(java,
            new[] { "-jar", "fabric-installer.jar", "server", "-dir", dir, "-mcversion", mc, "-loader", loader, "-downloadMinecraft" },
            dir, line => progress("Installing Fabric: " + Trim(line), Math.Min(0.95, 0.4 + (++lines) * 0.01)), ct, TimeSpan.FromMinutes(15));
        Util.TryDelete(instJar);
        if (code != 0 || !File.Exists(Path.Combine(dir, "fabric-server-launch.jar")))
            throw new UserException($"The Fabric installer failed (exit code {code}).");
        return new InstallResult { Launch = new LaunchInfo { Kind = "jar", Jar = "fabric-server-launch.jar" }, Loader = loader };
    }

    async Task<InstallResult> InstallForgeAsync(string mc, string loader, string dir, Func<Task<string>> javaExe,
        Action<string, double> progress, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(loader))
        {
            var promos = (await Util.GetJsonAsync("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json", ct))["promos"];
            loader = promos?[mc + "-recommended"]?.ToString() ?? promos?[mc + "-latest"]?.ToString()
                ?? throw new UserException($"Forge does not support Minecraft {mc}.");
        }
        string full = $"{mc}-{loader}";
        string instJar = Path.Combine(dir, "forge-installer.jar");
        await Util.DownloadAsync($"https://maven.minecraftforge.net/net/minecraftforge/forge/{full}/forge-{full}-installer.jar",
            instJar, Dl(progress, "Downloading Forge installer", 0.25, 0.35), ct);
        await RunModInstallerAsync("Forge", instJar, new[] { "--installServer", dir }, dir, javaExe, progress, ct);
        return new InstallResult { Launch = DetectLaunch(dir) ?? throw new UserException("Forge installed but no start file was found."), Loader = loader };
    }

    async Task<InstallResult> InstallNeoForgeAsync(string mc, string loader, string dir, Func<Task<string>> javaExe,
        Action<string, double> progress, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(loader))
        {
            var list = await App.Versions.GetAsync("neoforge", true, ct);
            loader = list.Versions.FirstOrDefault(v => v.Mc == mc && !v.Bundled)?.Loader
                ?? throw new UserException($"NeoForge does not support Minecraft {mc}.");
        }
        string instJar = Path.Combine(dir, "neoforge-installer.jar");
        await Util.DownloadAsync($"https://maven.neoforged.net/releases/net/neoforged/neoforge/{loader}/neoforge-{loader}-installer.jar",
            instJar, Dl(progress, "Downloading NeoForge installer", 0.25, 0.35), ct);
        await RunModInstallerAsync("NeoForge", instJar, new[] { "--install-server", dir }, dir, javaExe, progress, ct);
        return new InstallResult { Launch = DetectLaunch(dir) ?? throw new UserException("NeoForge installed but no start file was found."), Loader = loader };
    }

    async Task RunModInstallerAsync(string name, string instJar, string[] args, string dir, Func<Task<string>> javaExe,
        Action<string, double> progress, CancellationToken ct)
    {
        string java = await javaExe();
        progress($"Installing {name} (downloads Minecraft + libraries)", 0.4);
        int lines = 0;
        var all = new List<string> { "-jar", Path.GetFileName(instJar) };
        all.AddRange(args);
        var tail = new Queue<string>();
        int code = await ProcessRunner.RunAsync(java, all, dir, line =>
        {
            tail.Enqueue(line);
            if (tail.Count > 15) tail.Dequeue();
            progress($"Installing {name}: {Trim(line)}", Math.Min(0.97, 0.4 + (++lines) * 0.0015));
        }, ct, TimeSpan.FromMinutes(30));
        Util.TryDelete(instJar);
        Util.TryDelete(instJar + ".log");
        foreach (var log in Directory.GetFiles(dir, "*installer*.log")) Util.TryDelete(log);
        if (code != 0)
            throw new UserException($"The {name} installer failed (exit code {code}).\n" + string.Join("\n", tail));
    }

    /// <summary>Works out how to start a Forge/NeoForge style server from its run.bat.</summary>
    public static LaunchInfo DetectLaunch(string dir)
    {
        string bat = Path.Combine(dir, "run.bat");
        var jvmFiles = File.Exists(Path.Combine(dir, "user_jvm_args.txt")) ? new List<string> { "user_jvm_args.txt" } : new List<string>();
        if (File.Exists(bat))
        {
            foreach (var line in File.ReadAllLines(bat).Reverse())
            {
                if (!Regex.IsMatch(line, @"^\s*""?java", RegexOptions.IgnoreCase) || line.Contains("--onlyCheckJava")) continue;
                var am = Regex.Match(line, @"@(libraries[\\/][^\s""]+?win_args\.txt)");
                if (am.Success) return new LaunchInfo { Kind = "argsfile", ArgsFile = am.Groups[1].Value.Replace('\\', '/'), JvmArgsFiles = jvmFiles };
                var jm = Regex.Match(line, @"-jar\s+""?([^\s""]+\.jar)");
                if (jm.Success) return new LaunchInfo { Kind = "jar", Jar = jm.Groups[1].Value, JvmArgsFiles = jvmFiles };
            }
        }
        var libs = Path.Combine(dir, "libraries");
        if (Directory.Exists(libs))
        {
            var args = Directory.GetFiles(libs, "win_args.txt", SearchOption.AllDirectories).FirstOrDefault();
            if (args != null) return new LaunchInfo { Kind = "argsfile", ArgsFile = Path.GetRelativePath(dir, args).Replace('\\', '/'), JvmArgsFiles = jvmFiles };
        }
        var jar = Directory.GetFiles(dir, "*.jar")
            .Select(Path.GetFileName)
            .Where(n => !n.Contains("installer", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.Contains("forge", StringComparison.OrdinalIgnoreCase) || n.Contains("server", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        return jar != null ? new LaunchInfo { Kind = "jar", Jar = jar, JvmArgsFiles = jvmFiles } : null;
    }

    static string Trim(string s)
    {
        s = Util.StripAnsi(s ?? "").Trim();
        return s.Length > 90 ? s[..90] + "…" : s;
    }
}

public static class ProcessRunner
{
    public static async Task<int> RunAsync(string exe, IEnumerable<string> args, string cwd, Action<string> onLine,
        CancellationToken ct, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { try { onLine?.Invoke(e.Data); } catch { } } };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { try { onLine?.Invoke(e.Data); } catch { } } };
        p.Start();
        p.StandardInput.Close();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new UserException("The installer took too long and was stopped.");
        }
        return p.ExitCode;
    }
}
