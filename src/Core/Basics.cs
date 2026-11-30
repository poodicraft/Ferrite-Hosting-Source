using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>Command line switches.</summary>
public sealed class AppOptions
{
    public bool Dev;            // fixed port + token "dev", serve UI from source folder
    public bool Headless;       // no window (for testing in a browser)
    public bool Tray;           // start hidden in the system tray (used by "Start with Windows")
    public string UiDir;        // serve UI files from this folder instead of embedded resources
    public string Root;         // override app root folder
    public int Port;            // fixed HTTP port
    public string Token;        // fixed auth token
    public bool BuildBundle;    // build the offline server templates and exit
    public string StartServer;  // --start <id>: start that server and open its page (desktop shortcut files)
    public string OpenServer;   // --open <id>: open the app on that server's page (desktop button)
    public bool Buttons;        // --buttons: show the desktop buttons (their own small process)
    public string AppExe;       // --app <exe>: the app the desktop buttons start (they run from a copy)
    public string BundleSpec = "default";

    public static AppOptions Parse(string[] args)
    {
        var o = new AppOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (a)
            {
                case "--dev": o.Dev = true; break;
                case "--headless": o.Headless = true; break;
                case "--tray": o.Tray = true; break;
                case "--ui-dir": o.UiDir = Next(); break;
                case "--root": o.Root = Next().Trim('"', ' '); break;
                case "--port": o.Port = int.TryParse(Next(), out var p) ? p : 0; break;
                case "--token": o.Token = Next(); break;
                case "--start": o.StartServer = Next(); break;
                case "--open": o.OpenServer = Next(); break;
                case "--buttons": o.Buttons = true; break;
                case "--app": o.AppExe = Next().Trim('"', ' '); break;
                case "--build-bundle": o.BuildBundle = true; if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) o.BundleSpec = Next(); break;
            }
        }
        if (o.Dev)
        {
            if (o.Port == 0) o.Port = 27099;
            o.Token ??= "dev";
        }
        return o;
    }
}

public static class Paths
{
    public static string Root { get; private set; }
    public static string Resources => Path.Combine(Root, "resources");
    public static string Data => Path.Combine(Root, "data");
    public static string Logs => Path.Combine(Data, "logs");
    public static string Cache => Path.Combine(Data, "cache");
    public static string JavaDownloads => Path.Combine(Data, "java");
    public static string WebView => Path.Combine(Data, "webview");
    public static string SettingsFile => Path.Combine(Data, "settings.json");
    public static string DefaultServers => Path.Combine(Root, "Servers");
    public static string BundleDir => Path.Combine(Resources, "servers");
    public static string BundledJava => Path.Combine(Resources, "java");
    public static string PlayitExe => Path.Combine(Resources, "playit", "playit.exe");
    public static string PlayitData => Path.Combine(Data, "playit");
    public static string Temp => Path.Combine(Data, "temp");

    public static void Init(AppOptions o)
    {
        string start = AppContext.BaseDirectory;
        Root = !string.IsNullOrEmpty(o.Root) ? Path.GetFullPath(o.Root) : FindRoot(start);
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Cache);
        Directory.CreateDirectory(Temp);
    }

    static string FindRoot(string start)
    {
        // The exe lives in the main folder next to "resources". When running from the
        // build output (source/bin/...), walk up until we find that folder.
        var d = new DirectoryInfo(start);
        while (d != null)
        {
            if (Directory.Exists(Path.Combine(d.FullName, "resources"))) return d.FullName;
            d = d.Parent;
        }
        return start.TrimEnd('\\', '/');
    }
}

public static class Log
{
    static readonly object Gate = new();
    static string file;
    public static bool ToConsole;

    public static void Init(string dir)
    {
        file = Path.Combine(dir, "app.log");
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length > 4 * 1024 * 1024)
            {
                File.Copy(file, Path.Combine(dir, "app.old.log"), true);
                File.Delete(file);
            }
        }
        catch { }
    }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception ex = null) => Write("ERROR", ex == null ? msg : msg + ": " + ex);

    static void Write(string level, string msg)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}";
        if (ToConsole) Console.WriteLine(line);
        if (file == null) return;
        lock (Gate)
        {
            try { File.AppendAllText(file, line + Environment.NewLine); } catch { }
        }
    }
}

/// <summary>An error that should be shown to the user as-is.</summary>
public sealed class UserException : Exception
{
    public int Status { get; }
    public UserException(string message, int status = 400) : base(message) { Status = status; }
}

public static class Json
{
    public static readonly JsonSerializerOptions Api = Make(false);
    public static readonly JsonSerializerOptions File = Make(true);

    static JsonSerializerOptions Make(bool indented)
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = indented,
            IncludeFields = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals | JsonNumberHandling.AllowReadingFromString,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    public static T ReadFile<T>(string path) where T : class
    {
        try
        {
            if (!System.IO.File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(System.IO.File.ReadAllText(path), File);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read {path}: {ex.Message}");
            return null;
        }
    }

    public static void WriteFile(string path, object value)
    {
        Util.WriteAllTextAtomic(path, JsonSerializer.Serialize(value, value.GetType(), File));
    }

    public static JsonNode Parse(string text)
    {
        return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    }

    public static string Str(this JsonNode n, string key)
    {
        try { return n?[key]?.GetValue<string>(); } catch { return n?[key]?.ToString(); }
    }
}

public static class Util
{
    public static readonly HttpClient Http = CreateHttp();
    static readonly Random Rng = new();

    static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MinecraftServerHosting", "1.0"));
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(local-desktop-app)"));
        return c;
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default, int timeoutSec = 30)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        using var res = await Http.GetAsync(url, cts.Token);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(cts.Token);
    }

    public static async Task<JsonNode> GetJsonAsync(string url, CancellationToken ct = default, int timeoutSec = 30)
    {
        return Json.Parse(await GetStringAsync(url, ct, timeoutSec));
    }

    /// <summary>Downloads a file with progress (0..1). Writes to a temp file first.</summary>
    public static async Task DownloadAsync(string url, string dest, Action<double, long, long> progress = null,
        CancellationToken ct = default, string expectSha1 = null, string expectSha256 = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        string tmp = dest + ".part";
        Exception last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? -1;
                await using (var src = await res.Content.ReadAsStreamAsync(ct))
                await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    var buf = new byte[1 << 16];
                    long done = 0;
                    var sw = Stopwatch.StartNew();
                    int n;
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    while (true)
                    {
                        idle.CancelAfter(TimeSpan.FromSeconds(60));
                        n = await src.ReadAsync(buf, idle.Token);
                        if (n <= 0) break;
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        done += n;
                        if (progress != null && sw.ElapsedMilliseconds > 150)
                        {
                            sw.Restart();
                            progress(total > 0 ? (double)done / total : -1, done, total);
                        }
                    }
                    progress?.Invoke(1, done, total);
                }
                if (expectSha1 != null && !string.Equals(Sha1File(tmp), expectSha1, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Downloaded file is corrupted (SHA-1 mismatch): " + url);
                if (expectSha256 != null && !string.Equals(Sha256File(tmp), expectSha256, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Downloaded file is corrupted (SHA-256 mismatch): " + url);
                File.Move(tmp, dest, true);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { TryDelete(tmp); throw; }
            catch (Exception ex)
            {
                last = ex;
                TryDelete(tmp);
                Log.Warn($"Download attempt {attempt + 1} failed for {url}: {ex.Message}");
                await Task.Delay(1000 * (attempt + 1), ct);
            }
        }
        throw new UserException("Download failed: " + (last?.Message ?? url));
    }

    public static string Sha1File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant();
    }

    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public static string RandomId(int len = 8)
    {
        const string chars = "abcdefghijkmnopqrstuvwxyz23456789";
        var sb = new StringBuilder(len);
        var bytes = RandomNumberGenerator.GetBytes(len);
        foreach (var b in bytes) sb.Append(chars[b % chars.Length]);
        return sb.ToString();
    }

    public static string RandomSecret(int bytes = 24) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

    public static void WriteAllTextAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    public static void WriteAllBytesAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) DeleteDirectory(path); } catch (Exception ex) { Log.Warn($"Could not delete {path}: {ex.Message}"); }
    }

    /// <summary>Deletes a directory tree, clearing read-only flags first.</summary>
    public static void DeleteDirectory(string path)
    {
        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(path, true);
    }

    public static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (char c in name.Trim())
            sb.Append(invalid.Contains(c) ? '_' : c);
        string s = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(s)) s = "Server";
        if (s.Length > 60) s = s[..60];
        return s;
    }

    public static string UniqueDir(string parent, string name)
    {
        string p = Path.Combine(parent, name);
        int i = 2;
        while (Directory.Exists(p) || File.Exists(p)) p = Path.Combine(parent, $"{name} ({i++})");
        return p;
    }

    public static long DirSize(string path)
    {
        long total = 0;
        try
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { total += f.Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    /// <summary>Resolves a user supplied relative path inside root, refusing anything outside it.</summary>
    public static string SafeJoin(string root, string rel)
    {
        rel = (rel ?? "").Replace('/', '\\').TrimStart('\\');
        string full = Path.GetFullPath(Path.Combine(root, rel));
        string r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        if (!(full + "\\").StartsWith(r, StringComparison.OrdinalIgnoreCase))
            throw new UserException("That path is outside the server folder.");
        return full;
    }

    public static void OpenInExplorer(string path, bool select = false)
    {
        try
        {
            if (select && File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex) { throw new UserException("Could not open: " + ex.Message); }
    }

    public static void OpenUrl(string url)
    {
        if (!url.StartsWith("https://") && !url.StartsWith("http://")) throw new UserException("Only web links can be opened.");
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }

    public static bool IsPortFree(int port)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch { return false; }
    }

    public static int Clamp(int v, int min, int max) => Math.Max(min, Math.Min(max, v));

    /// <summary>Compares Minecraft versions like 1.20.1, 1.21, 26.3, 26.1.2. Returns -1/0/1.</summary>
    public static int CompareMc(string a, string b)
    {
        var pa = ParseVer(a); var pb = ParseVer(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return 0;
    }

    public static int[] ParseVer(string v)
    {
        var m = Regex.Match(v ?? "", @"^(\d+(?:\.\d+)*)");
        if (!m.Success) return new[] { 0 };
        return m.Groups[1].Value.Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
    }

    /// <summary>True when the version is at least the given one (only for release-style ids).</summary>
    public static bool McAtLeast(string version, string min) => CompareMc(version, min) >= 0;

    public static string FormatBytes(long b)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {u[i]}";
    }

    public static string StripAnsi(string s) => AnsiRegex.Replace(s ?? "", "");
    static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B[@-Z\\-_]", RegexOptions.Compiled);

    public static string StripMcColors(string s) => Regex.Replace(s ?? "", "§.", "");

    public static int NextRandom(int max) { lock (Rng) return Rng.Next(max); }
}
