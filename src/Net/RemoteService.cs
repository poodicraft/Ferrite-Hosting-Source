using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

public sealed class RemoteSettings
{
    public string ApiKey { get; set; }
    public string AuthDomain { get; set; }
    public string DatabaseUrl { get; set; }
    public string ProjectId { get; set; }
    public string AppId { get; set; }
    public string WebClientId { get; set; }
    /// <summary>Testing only: host running the Firebase emulators.</summary>
    public string Emulator { get; set; }
    public bool Enabled { get; set; } = true;
    public string Uid { get; set; }
    public string Email { get; set; }
    public string DisplayName { get; set; }
    public string RefreshToken { get; set; }
    public string DeviceId { get; set; }
    public string DeviceName { get; set; }
    public List<PairedPhone> Phones { get; set; } = new();
}

public sealed class PairedPhone
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Secret { get; set; }
    public DateTime ApprovedAt { get; set; }
    public DateTime? LastUsed { get; set; }
}

/// <summary>
/// Phone remote control. The PC and the phone sign in to the same Firebase account (Google or email);
/// they talk through the user's own Firebase Realtime Database:
///   users/{uid}/devices/{deviceId}/info          this PC (name, last seen)
///   .../pairRequests/{id}                        phone asks to connect; the PC user approves (keys exchanged, ECDH)
///   .../cmd/{id}  ->  .../res/{id}               signed API calls from an approved phone and their answers
///   .../state                                    live server list while a phone is watching
///   .../live/{phoneId}                           phone heartbeat (app open)
/// </summary>
public sealed class RemoteService
{
    public const string AndroidPackage = "com.ferrite.hosting";
    public const string AndroidSha1 = "56:E6:92:45:BB:D2:3B:5D:F9:F2:D2:65:C9:BE:31:C6:37:70:31:73";
    public const string Rules = "{\n  \"rules\": {\n    \"users\": {\n      \"$uid\": {\n        \".read\": \"auth != null && auth.uid === $uid\",\n        \".write\": \"auth != null && auth.uid === $uid\"\n      }\n    }\n  }\n}";

    static readonly HttpClient StreamHttp = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    { Timeout = Timeout.InfiniteTimeSpan };

    sealed class PendingPair
    {
        public string Id, PhoneId, PhoneName, Model, Code;
        public byte[] PhoneKey;
        public ECDiffieHellman Ecdh;
        public DateTime At;
    }

    sealed class GoogleLogin { public string Nonce; public DateTime Expires; }

    readonly ConcurrentDictionary<string, PendingPair> pending = new();
    readonly ConcurrentDictionary<string, byte> seenCmds = new();
    readonly ConcurrentQueue<string> seenOrder = new();
    readonly SemaphoreSlim tokenGate = new(1, 1);
    GoogleLogin google;
    CancellationTokenSource runCts;
    string idToken;
    DateTime idTokenExp;
    string status = "off";
    string lastError;
    DateTime lastLive = DateTime.MinValue;
    string lastStateJson;
    DateTime lastStateAt;
    DateTime lastSaveUse;

    static RemoteSettings R => SettingsStore.Current.Remote;
    static bool Configured => !string.IsNullOrEmpty(R.ApiKey) && !string.IsNullOrEmpty(R.DatabaseUrl);
    static bool SignedIn => Configured && !string.IsNullOrEmpty(R.RefreshToken) && !string.IsNullOrEmpty(R.Uid);
    static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ------------------------------------------------------------------ status / config

    public void Start()
    {
        LoadBuiltIn();
        App.Events.Tap = OnAppEvent;
        if (string.IsNullOrEmpty(R.DeviceId)) SettingsStore.Update(s => s.Remote.DeviceId = Util.RandomId(12).ToLowerInvariant());
        if (string.IsNullOrEmpty(R.DeviceName)) SettingsStore.Update(s => s.Remote.DeviceName = Environment.MachineName);
        if (SignedIn && R.Enabled) Restart();
    }

    void Restart()
    {
        runCts?.Cancel();
        runCts = new CancellationTokenSource();
        var ct = runCts.Token;
        _ = Task.Run(() => RunAsync(ct));
    }

    void StopRun()
    {
        runCts?.Cancel();
        runCts = null;
        SetStatus("off");
    }

    void SetStatus(string s, string error = null)
    {
        status = s;
        lastError = error;
        App.Events.Broadcast("remote", Status());
    }

    public object Status() => new
    {
        configured = Configured,
        signedIn = SignedIn,
        enabled = R.Enabled,
        status = SignedIn ? (R.Enabled ? status : "off") : "signedOut",
        error = lastError,
        email = R.Email,
        displayName = R.DisplayName,
        deviceName = R.DeviceName,
        projectId = R.ProjectId,
        databaseUrl = R.DatabaseUrl,
        hasWebClientId = !string.IsNullOrEmpty(R.WebClientId),
        webClientId = R.WebClientId,
        emulator = R.Emulator,
        setupCode = Configured ? SetupCode() : null,
        androidPackage = AndroidPackage,
        androidSha1 = AndroidSha1,
        rules = Rules,
        phones = R.Phones.Select(p => new { p.Id, p.Name, p.ApprovedAt, p.LastUsed }).ToList(),
        pending = pending.Values.Select(PairInfo).ToList(),
        phoneLive = DateTime.UtcNow - lastLive < TimeSpan.FromSeconds(60),
        startWithWindows = SettingsStore.Current.StartWithWindows,
        onClose = SettingsStore.Current.OnClose,
        apk = FindApk(),
    };

    static string FindApk()
    {
        try
        {
            string dir = Path.Combine(Paths.Root, "release");
            if (!Directory.Exists(dir)) return null;
            return Directory.GetFiles(dir, "*.apk").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        catch { return null; }
    }

    static object PairInfo(PendingPair p) => new { id = p.Id, phoneName = p.PhoneName, model = p.Model, code = p.Code, at = p.At };

    /// <summary>The code the phone scans (or pastes) to learn which Firebase project to use.</summary>
    public static string SetupCode()
    {
        var o = new JsonObject { ["k"] = R.ApiKey, ["a"] = R.AuthDomain, ["d"] = R.DatabaseUrl, ["p"] = R.ProjectId, ["i"] = R.AppId };
        if (!string.IsNullOrEmpty(R.WebClientId)) o["w"] = R.WebClientId;
        if (!string.IsNullOrEmpty(R.Emulator)) o["e"] = R.Emulator;
        return "MCSH1." + Convert.ToBase64String(Encoding.UTF8.GetBytes(o.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Takes the config the Firebase console shows ("const firebaseConfig = {...}"), JSON, or a setup code.</summary>
    public async Task<object> ConfigureAsync(string text, string databaseUrl, string webClientId)
    {
        var f = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        text = (text ?? "").Trim();
        if (text.StartsWith("MCSH1."))
        {
            string b = text[6..].Replace('-', '+').Replace('_', '/');
            b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
            var j = Json.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b)));
            f["apiKey"] = j.Str("k"); f["authDomain"] = j.Str("a"); f["databaseURL"] = j.Str("d"); f["projectId"] = j.Str("p"); f["appId"] = j.Str("i");
            if (j["w"] != null) f["webClientId"] = j.Str("w");
            if (j["e"] != null) f["emulator"] = j.Str("e");
        }
        else
        {
            foreach (Match m in Regex.Matches(text, @"[""']?(\w+)[""']?\s*:\s*[""']([^""']+)[""']"))
                f[m.Groups[1].Value] = m.Groups[2].Value.Trim();
        }
        string apiKey = f.GetValueOrDefault("apiKey") ?? R.ApiKey;
        string projectId = f.GetValueOrDefault("projectId") ?? R.ProjectId;
        if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(projectId))
            throw new UserException("That doesn't look like a Firebase config. Copy the whole \"const firebaseConfig = { ... }\" part from Firebase.");
        string db = !string.IsNullOrWhiteSpace(databaseUrl) ? databaseUrl.Trim() : f.GetValueOrDefault("databaseURL");
        if (string.IsNullOrEmpty(db)) db = $"https://{projectId}-default-rtdb.firebaseio.com";
        db = db.TrimEnd('/');
        if (!db.StartsWith("https://") && f.GetValueOrDefault("emulator") == null) db = "https://" + db.Replace("http://", "");
        if (!Uri.TryCreate(db, UriKind.Absolute, out var dbUri)) throw new UserException("The database address is not valid.");
        string emulator = f.GetValueOrDefault("emulator");
        string warning = null;
        if (emulator == null)
        {
            // An existing, locked database answers "Permission denied" (401) without a sign-in.
            try
            {
                using var res = await Util.Http.GetAsync($"https://{dbUri.Host}/.json?shallow=true");
                string body = await res.Content.ReadAsStringAsync();
                if ((int)res.StatusCode == 404 || body.Contains("Firebase error", StringComparison.OrdinalIgnoreCase))
                    throw new UserException($"No Realtime Database found at {dbUri.Host}. Create it in Firebase (Build → Realtime Database), then paste its address (shown at the top of its Data tab) below.");
                if (res.IsSuccessStatusCode)
                    warning = "Your database is open to everyone (test mode). Paste the rules from step 4 and press Publish to lock it.";
            }
            catch (HttpRequestException ex) { throw new UserException("Could not reach Firebase: " + ex.Message); }
        }
        bool changedProject = R.ProjectId != projectId || R.Emulator != emulator;
        SettingsStore.Update(s =>
        {
            var r = s.Remote;
            r.ApiKey = apiKey;
            r.ProjectId = projectId;
            r.AuthDomain = f.GetValueOrDefault("authDomain") ?? $"{projectId}.firebaseapp.com";
            r.AppId = f.GetValueOrDefault("appId") ?? r.AppId;
            r.DatabaseUrl = $"{dbUri.Scheme}://{dbUri.Host}";
            r.Emulator = emulator;
            string wc = !string.IsNullOrWhiteSpace(webClientId) ? webClientId.Trim() : f.GetValueOrDefault("webClientId");
            if (!string.IsNullOrEmpty(wc)) r.WebClientId = wc;
            if (changedProject) { r.Uid = null; r.RefreshToken = null; r.Email = null; r.DisplayName = null; r.Phones = new(); }
        });
        if (changedProject) { StopRun(); idToken = null; }
        else if (SignedIn && R.Enabled) Restart();
        App.Events.Broadcast("remote", Status());
        return new { ok = true, warning, status = Status() };
    }

    public void SetWebClientId(string id)
    {
        SettingsStore.Update(s => s.Remote.WebClientId = string.IsNullOrWhiteSpace(id) ? null : id.Trim());
        App.Events.Broadcast("remote", Status());
    }

    public void ClearConfig()
    {
        StopRun();
        idToken = null;
        string dev = R.DeviceId, name = R.DeviceName;
        SettingsStore.Update(s => s.Remote = new RemoteSettings { DeviceId = dev, DeviceName = name });
        App.Events.Broadcast("remote", Status());
    }

    // ------------------------------------------------------------------ sign in

    string AuthBase => R.Emulator != null ? $"http://{R.Emulator}:9099/identitytoolkit.googleapis.com/v1" : "https://identitytoolkit.googleapis.com/v1";
    string TokenUrl => (R.Emulator != null ? $"http://{R.Emulator}:9099/securetoken.googleapis.com/v1/token" : "https://securetoken.googleapis.com/v1/token") + "?key=" + R.ApiKey;

    static string AuthError(string code) => (code ?? "").Split(' ', ':')[0] switch
    {
        "EMAIL_NOT_FOUND" or "INVALID_PASSWORD" or "INVALID_LOGIN_CREDENTIALS" => "Wrong email or password.",
        "EMAIL_EXISTS" => "That email already has an account. Choose \"Sign in\" instead.",
        "WEAK_PASSWORD" => "The password must be at least 6 characters.",
        "INVALID_EMAIL" => "That email address is not valid.",
        "MISSING_PASSWORD" => "Type a password.",
        "USER_DISABLED" => "This account was disabled in Firebase.",
        "TOO_MANY_ATTEMPTS_TRY_LATER" => "Too many tries. Wait a few minutes and try again.",
        "OPERATION_NOT_ALLOWED" or "PASSWORD_LOGIN_DISABLED" => "Email sign-in is not turned on in your Firebase project (Authentication → Sign-in method → Email/Password).",
        "CONFIGURATION_NOT_FOUND" => "Authentication is not set up in your Firebase project yet (Build → Authentication → Get started).",
        "API_KEY_INVALID" or "API" => "Firebase says the API key is not valid. Paste the config again.",
        _ => "Firebase: " + code,
    };

    async Task<JsonNode> AuthPostAsync(string action, object body)
    {
        if (!Configured) throw new UserException("Set up Firebase first.");
        using var res = await Util.Http.PostAsync($"{AuthBase}/{action}?key={R.ApiKey}",
            new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        string text = await res.Content.ReadAsStringAsync();
        JsonNode j = null;
        try { j = Json.Parse(text); } catch { }
        if (!res.IsSuccessStatusCode)
        {
            string msg = j?["error"]?["message"]?.ToString() ?? $"HTTP {(int)res.StatusCode}";
            if (msg.Contains("API key not valid")) msg = "API_KEY_INVALID";
            throw new UserException(AuthError(msg));
        }
        return j;
    }

    public async Task<object> SignInEmailAsync(string email, string password, bool create)
    {
        email = (email ?? "").Trim();
        var j = await AuthPostAsync(create ? "accounts:signUp" : "accounts:signInWithPassword", new { email, password, returnSecureToken = true });
        Accept(j.Str("localId"), j.Str("email") ?? email, j.Str("displayName"), j.Str("refreshToken"), j.Str("idToken"), j.Str("expiresIn"));
        return Status();
    }

    public async Task ResetPasswordAsync(string email)
    {
        await AuthPostAsync("accounts:sendOobCode", new { requestType = "PASSWORD_RESET", email = (email ?? "").Trim() });
    }

    void Accept(string uid, string email, string name, string refresh, string token, string expiresIn)
    {
        if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(refresh)) throw new UserException("Sign-in did not finish. Try again.");
        bool other = R.Uid != null && R.Uid != uid;
        SettingsStore.Update(s =>
        {
            var r = s.Remote;
            r.Uid = uid; r.Email = email; r.DisplayName = name; r.RefreshToken = refresh; r.Enabled = true;
            if (other) r.Phones = new();
        });
        idToken = token;
        idTokenExp = token != null && int.TryParse(expiresIn, out int sec) ? DateTime.UtcNow.AddSeconds(sec - 120) : DateTime.MinValue;
        Log.Info("Phone remote: signed in as " + (email ?? uid));
        Restart();
    }

    /// <summary>Google sign-in happens in the normal web browser (Google blocks sign-in inside apps).</summary>
    public string BeginGoogle()
    {
        if (!Configured) throw new UserException("Set up Firebase first.");
        google = new GoogleLogin { Nonce = Util.RandomSecret(16), Expires = DateTime.UtcNow.AddMinutes(15) };
        string url = $"http://localhost:{App.Web.Port}/remote-login.html#n={google.Nonce}&c={Uri.EscapeDataString(SetupCode())}";
        if (!App.Options.Headless) Util.OpenUrl(url);
        return url;
    }

    public object CompleteGoogle(JsonObject b)
    {
        var g = google;
        if (g == null || DateTime.UtcNow > g.Expires || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(b.Str("n") ?? ""), Encoding.UTF8.GetBytes(g.Nonce)))
            throw new UserException("This sign-in page expired. Press \"Continue with Google\" in the app again.", 403);
        google = null;
        Accept(b.Str("uid"), b.Str("email"), b.Str("name"), b.Str("refreshToken"), null, null);
        App.Window?.BringToFront2();
        App.Events.Broadcast("toast", new { kind = "success", title = "Signed in", text = "Phone remote is on for " + (b.Str("email") ?? "your account") });
        return new { ok = true };
    }

    public async Task SignOutAsync()
    {
        try { if (SignedIn) await DbAsync(HttpMethod.Patch, "~/pcs/" + R.DeviceId, new { online = false }); } catch { }
        StopRun();
        idToken = null;
        SettingsStore.Update(s => { var r = s.Remote; r.Uid = null; r.RefreshToken = null; r.Email = null; r.DisplayName = null; r.Phones = new(); });
        App.Events.Broadcast("remote", Status());
    }

    public void SetEnabled(bool on)
    {
        SettingsStore.Update(s => s.Remote.Enabled = on);
        if (on && SignedIn) Restart(); else StopRun();
        App.Events.Broadcast("remote", Status());
    }

    public async Task RenameAsync(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new UserException("Type a name.");
        if (name.Length > 40) name = name[..40];
        SettingsStore.Update(s => s.Remote.DeviceName = name);
        if (SignedIn && status == "online") { try { await PublishInfoAsync(true, default); } catch { } }
        App.Events.Broadcast("remote", Status());
    }

    async Task<string> TokenAsync(CancellationToken ct)
    {
        if (idToken != null && DateTime.UtcNow < idTokenExp) return idToken;
        await tokenGate.WaitAsync(ct);
        try
        {
            if (idToken != null && DateTime.UtcNow < idTokenExp) return idToken;
            using var res = await Util.Http.PostAsync(TokenUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = R.RefreshToken,
            }), ct);
            string text = await res.Content.ReadAsStringAsync(ct);
            JsonNode j = null;
            try { j = Json.Parse(text); } catch { }
            if (!res.IsSuccessStatusCode)
            {
                string msg = j?["error"]?["message"]?.ToString() ?? $"HTTP {(int)res.StatusCode}";
                if (msg is "TOKEN_EXPIRED" or "USER_DISABLED" or "USER_NOT_FOUND" or "INVALID_REFRESH_TOKEN" or "PROJECT_NUMBER_MISMATCH")
                {
                    SettingsStore.Update(s => { s.Remote.RefreshToken = null; });
                    throw new SignedOutException("You were signed out (" + msg + "). Sign in again on the Phone page.");
                }
                throw new Exception("Could not refresh the sign-in: " + msg);
            }
            idToken = j.Str("id_token");
            string newRefresh = j.Str("refresh_token");
            if (!string.IsNullOrEmpty(newRefresh) && newRefresh != R.RefreshToken) SettingsStore.Update(s => s.Remote.RefreshToken = newRefresh);
            idTokenExp = DateTime.UtcNow.AddSeconds((int.TryParse(j.Str("expires_in"), out int sec) ? sec : 3600) - 180);
            return idToken;
        }
        finally { tokenGate.Release(); }
    }

    sealed class SignedOutException : Exception { public SignedOutException(string m) : base(m) { } }

    // ------------------------------------------------------------------ database

    string DbUrl(string rel, string token)
    {
        var u = new Uri(R.DatabaseUrl);
        // "~/x" is relative to the user (users/{uid}/x); anything else to this PC's device node.
        string path = rel != null && rel.StartsWith("~/") ? $"users/{R.Uid}/{rel[2..]}"
            : $"users/{R.Uid}/devices/{R.DeviceId}" + (string.IsNullOrEmpty(rel) ? "" : "/" + rel);
        if (R.Emulator != null)
            return $"http://{R.Emulator}:9000/{path}.json?ns={u.Host.Split('.')[0]}&auth={token}";
        return $"https://{u.Host}/{path}.json?auth={token}";
    }

    async Task<JsonNode> DbAsync(HttpMethod method, string rel, object body = null, CancellationToken ct = default)
    {
        string token = await TokenAsync(ct);
        using var req = new HttpRequestMessage(method, DbUrl(rel, token));
        if (body != null)
            req.Content = new StringContent(body is JsonNode n ? n.ToJsonString() : body is string s ? s : JsonSerializer.Serialize(body, Json.Api), Encoding.UTF8, "application/json");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        using var res = await Util.Http.SendAsync(req, cts.Token);
        string text = await res.Content.ReadAsStringAsync(cts.Token);
        if ((int)res.StatusCode == 401)
        {
            idToken = null;
            throw new Exception("The database said \"Permission denied\". Check the database rules (step 4 on the Phone page).");
        }
        if (!res.IsSuccessStatusCode) throw new Exception($"Database error {(int)res.StatusCode}: {text}");
        return string.IsNullOrWhiteSpace(text) || text == "null" ? null : Json.Parse(text);
    }

    async Task RunAsync(CancellationToken ct)
    {
        int backoff = 2;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetStatus("connecting", null);
                await TokenAsync(ct);
                await PublishInfoAsync(true, ct);
                try { await DbAsync(HttpMethod.Delete, "ev", null, ct); await DbAsync(HttpMethod.Delete, "state", null, ct); } catch { }
                evKeys.Clear();
                SetStatus("online");
                backoff = 2;
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var tasks = new[]
                {
                    ListenAsync("in", Route, linked.Token),
                    EventLoopAsync(linked.Token),
                    PublishLoopAsync(linked.Token),
                };
                var first = await Task.WhenAny(tasks);
                linked.Cancel();
                if (first.IsFaulted) throw first.Exception!.GetBaseException();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (SignedOutException ex)
            {
                SetStatus("error", ex.Message);
                App.Events.Broadcast("toast", new { kind = "error", title = "Phone remote", text = ex.Message });
                return;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) break;
                Log.Warn("Phone remote: " + ex.Message);
                SetStatus("reconnecting", ex.Message);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(backoff), ct); } catch { break; }
            backoff = Math.Min(backoff * 2, 60);
        }
    }

    /// <summary>Firebase REST streaming (server-sent events) for one child of this device.</summary>
    async Task ListenAsync(string rel, Func<string, JsonNode, Task> onChild, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            string token = await TokenAsync(ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, DbUrl(rel, token));
            req.Headers.Accept.ParseAdd("text/event-stream");
            using var res = await StreamHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)res.StatusCode == 401) { idToken = null; throw new Exception("The database said \"Permission denied\". Check the database rules (step 4 on the Phone page)."); }
            if (!res.IsSuccessStatusCode) throw new Exception($"Database stream error {(int)res.StatusCode}");
            using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string ev = null;
            var data = new StringBuilder();
            bool reconnect = false;
            while (!ct.IsCancellationRequested && !reconnect)
            {
                var lineTask = reader.ReadLineAsync(ct).AsTask();
                if (await Task.WhenAny(lineTask, Task.Delay(TimeSpan.FromSeconds(75), ct)) != lineTask)
                    throw new Exception("The connection to Firebase went quiet.");
                string line = await lineTask ?? throw new Exception("Firebase closed the connection.");
                if (line.StartsWith("event:")) { ev = line[6..].Trim(); continue; }
                if (line.StartsWith("data:")) { data.Append(line[5..].Trim()); continue; }
                if (line.Length != 0 || ev == null) continue;
                string d = data.ToString();
                data.Clear();
                string e = ev;
                ev = null;
                switch (e)
                {
                    case "put":
                    case "patch":
                        var j = Json.Parse(d);
                        string path = j.Str("path") ?? "/";
                        var node = j["data"];
                        var segs = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                        if (segs.Length == 0 && node is JsonObject all)
                        {
                            foreach (var g in all.ToList())
                                if (g.Value is JsonObject go) foreach (var kv in go.ToList()) await SafeChild(onChild, g.Key + "/" + kv.Key, kv.Value);
                        }
                        else if (segs.Length == 1 && node is JsonObject grp)
                        {
                            foreach (var kv in grp.ToList()) await SafeChild(onChild, segs[0] + "/" + kv.Key, kv.Value);
                        }
                        else if (segs.Length == 2) await SafeChild(onChild, segs[0] + "/" + segs[1], node);
                        break;
                    case "auth_revoked":
                        idToken = null;
                        reconnect = true;
                        break;
                    case "cancel":
                        throw new Exception("Firebase stopped the connection. Check the database rules (step 4 on the Phone page).");
                }
            }
        }
    }

    /// <summary>The shared Firebase project built into the app (firebase-config.json). Test setups (emulator) keep their own.</summary>
    static void LoadBuiltIn()
    {
        if (R.Emulator != null) return;
        try
        {
            using var st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("firebase-config.json");
            if (st == null) return;
            var j = JsonNode.Parse(st);
            string key = j.Str("apiKey"), project = j.Str("projectId"), db = j.Str("databaseURL");
            if (string.IsNullOrEmpty(key) || key.StartsWith("PASTE") || string.IsNullOrEmpty(project)) return;
            if (string.IsNullOrEmpty(db)) db = $"https://{project}-default-rtdb.firebaseio.com";
            bool changed = R.ProjectId != project;
            SettingsStore.Update(s =>
            {
                var r = s.Remote;
                r.ApiKey = key; r.ProjectId = project; r.DatabaseUrl = db.TrimEnd('/');
                r.AuthDomain = string.IsNullOrEmpty(j.Str("authDomain")) ? $"{project}.firebaseapp.com" : j.Str("authDomain");
                r.AppId = j.Str("appId");
                r.WebClientId = string.IsNullOrEmpty(j.Str("webClientId")) ? null : j.Str("webClientId");
                if (changed) { r.Uid = null; r.RefreshToken = null; r.Email = null; r.DisplayName = null; r.Phones = new(); }
            });
        }
        catch (Exception ex) { Log.Warn("Built-in Firebase config: " + ex.Message); }
    }

    /// <summary>Everything the phone sends arrives under in/: cmd/{id}, pair/{id}, live/{phoneId}.</summary>
    Task Route(string path, JsonNode v)
    {
        int i = path.IndexOf('/');
        if (i <= 0) return Task.CompletedTask;
        string key = path[(i + 1)..];
        switch (path[..i])
        {
            case "cmd": return OnCommand(key, v);
            case "pair": return OnPairRequest(key, v);
            case "live":
                if (v != null && long.TryParse(v.ToString(), out long t) && Math.Abs(NowMs - t) < 60_000) lastLive = DateTime.UtcNow;
                return Task.CompletedTask;
            default: return Task.CompletedTask;
        }
    }

    static async Task SafeChild(Func<string, JsonNode, Task> f, string key, JsonNode value)
    {
        try { await f(key, value?.DeepClone()); }
        catch (Exception ex) { Log.Warn($"Phone remote ({key}): {ex.Message}"); }
    }

    async Task PublishInfoAsync(bool online, CancellationToken ct)
    {
        await DbAsync(HttpMethod.Put, "~/pcs/" + R.DeviceId, new
        {
            name = R.DeviceName ?? Environment.MachineName,
            os = "Windows",
            app = "1.0.0",
            online,
            lastSeen = NowMs,
            servers = App.Servers.All.Count(),
            running = App.Servers.All.Count(s => s.IsRunning),
        }, ct);
    }

    /// <summary>Keeps "last seen" fresh for the phone's PC list.</summary>
    async Task PublishLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(60), ct);
            await PublishInfoAsync(true, ct);
        }
    }

    // ------------------------------------------------------------------ live events for an open phone

    static readonly HashSet<string> NoRelay = new() { "remote", "remotePair", "closeRequest", "shutdown" };
    readonly ConcurrentQueue<string> evQueue = new();
    readonly Queue<(string key, DateTime at)> evKeys = new();
    int evSeq;

    void OnAppEvent(string type, object data)
    {
        if (NoRelay.Contains(type) || status != "online" || DateTime.UtcNow - lastLive > TimeSpan.FromSeconds(70)) return;
        try
        {
            evQueue.Enqueue(JsonSerializer.Serialize(new { type, data }, Json.Api));
            while (evQueue.Count > 3000 && evQueue.TryDequeue(out _)) { }
        }
        catch { }
    }

    /// <summary>Sends queued events in small batches to devices/{id}/ev (old batches are removed after a minute).</summary>
    async Task EventLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(400, ct);
            if (evQueue.IsEmpty) continue;
            var sb = new StringBuilder("[");
            int n = 0;
            while (sb.Length < 900_000 && evQueue.TryDequeue(out var e)) { if (n++ > 0) sb.Append(','); sb.Append(e); }
            sb.Append(']');
            string key = NowMs.ToString("D13") + (evSeq++ % 1000).ToString("D3");
            var patch = new JsonObject { [key] = sb.ToString() };
            while (evKeys.Count > 0 && DateTime.UtcNow - evKeys.Peek().at > TimeSpan.FromSeconds(60)) patch[evKeys.Dequeue().key] = null;
            evKeys.Enqueue((key, DateTime.UtcNow));
            await DbAsync(HttpMethod.Patch, "ev", patch, ct);
        }
    }

    /// <summary>Files sent from the phone arrive in parts under blob/{cmdId}; each file's SHA-256 is part of the signed command.</summary>
    async Task<HttpContent> BuildUploadAsync(string cmdId, JsonArray files)
    {
        var form = new MultipartFormDataContent();
        long total = 0;
        try
        {
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                string name = f.Str("n") ?? "file";
                int.TryParse(f["c"]?.ToString(), out int chunks);
                var sb = new StringBuilder();
                for (int c = 0; c < chunks; c++)
                {
                    var part = await DbAsync(HttpMethod.Get, $"blob/{cmdId}/{i}_{c}");
                    sb.Append(part?.GetValue<string>() ?? throw new UserException("Part of the upload is missing. Try again."));
                }
                byte[] bytes = Convert.FromBase64String(sb.ToString());
                if (Convert.ToBase64String(SHA256.HashData(bytes)) != f.Str("h")) throw new UserException("The upload got damaged on the way. Try again.");
                total += bytes.Length;
                if (total > 200L * 1024 * 1024) throw new UserException("That is too much to upload from the phone at once.");
                form.Add(new ByteArrayContent(bytes), "files", name);
            }
        }
        finally { _ = DbAsync(HttpMethod.Delete, $"blob/{cmdId}").ContinueWith(_ => { }); }
        return form;
    }

    // ------------------------------------------------------------------ pairing

    async Task OnPairRequest(string id, JsonNode r)
    {
        if (r is not JsonObject o || o.Str("status") != "pending" || pending.ContainsKey(id)) return;
        long at = o["at"]?.GetValue<long>() ?? 0;
        if (Math.Abs(NowMs - at) > 10 * 60_000)
        {
            await DbAsync(HttpMethod.Patch, $"in/pair/{id}", new { status = "expired" });
            return;
        }
        byte[] phoneKey;
        try { phoneKey = Convert.FromBase64String(o.Str("phoneKey") ?? ""); } catch { return; }
        if (phoneKey.Length != 65 || phoneKey[0] != 4) return;
        var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var prm = ecdh.ExportParameters(false);
        byte[] pcKey = new byte[65];
        pcKey[0] = 4;
        prm.Q.X!.CopyTo(pcKey, 1);
        prm.Q.Y!.CopyTo(pcKey, 33);
        var p = new PendingPair
        {
            Id = id,
            PhoneId = Clean(o.Str("phoneId"), 40),
            PhoneName = Clean(o.Str("phoneName"), 40) ?? "Phone",
            Model = Clean(o.Str("model"), 60),
            PhoneKey = phoneKey,
            Ecdh = ecdh,
            At = DateTime.Now,
            Code = PairCode(phoneKey, pcKey),
        };
        if (string.IsNullOrEmpty(p.PhoneId)) return;
        pending[id] = p;
        await DbAsync(HttpMethod.Patch, $"in/pair/{id}", new { pcKey = Convert.ToBase64String(pcKey) });
        Log.Info($"Phone remote: {p.PhoneName} asks to connect (code {p.Code})");
        App.Events.Broadcast("remotePair", PairInfo(p));
        App.Events.Broadcast("remote", Status());
        App.Window?.ShowFromTray();
        // forget it if nobody answers
        _ = Task.Delay(TimeSpan.FromMinutes(10)).ContinueWith(_ => { if (pending.TryRemove(id, out var x)) { x.Ecdh.Dispose(); App.Events.Broadcast("remote", Status()); } });
    }

    static string Clean(string s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = Regex.Replace(s.Trim(), @"[\u0000-\u001f]", "");
        return s.Length > max ? s[..max] : s;
    }

    static string PairCode(byte[] phoneKey, byte[] pcKey)
    {
        var h = SHA256.HashData(phoneKey.Concat(pcKey).ToArray());
        int n = ((h[0] << 16) | (h[1] << 8) | h[2]) % 1_000_000;
        string s = n.ToString("D6");
        return s[..3] + " " + s[3..];
    }

    public async Task<object> AnswerPairAsync(string id, bool approve)
    {
        if (!pending.TryRemove(id, out var p)) throw new UserException("That request is gone (it may have expired). Ask again from the phone.", 404);
        try
        {
            if (approve)
            {
                using var phonePub = ImportRaw(p.PhoneKey);
                byte[] secret = p.Ecdh.DeriveKeyFromHash(phonePub.PublicKey, HashAlgorithmName.SHA256);
                SettingsStore.Update(s =>
                {
                    s.Remote.Phones.RemoveAll(x => x.Id == p.PhoneId);
                    s.Remote.Phones.Add(new PairedPhone { Id = p.PhoneId, Name = p.PhoneName, Secret = Convert.ToBase64String(secret), ApprovedAt = DateTime.Now });
                });
                await DbAsync(HttpMethod.Put, $"phones/{p.PhoneId}", new { name = p.PhoneName, model = p.Model, approvedAt = NowMs });
                await DbAsync(HttpMethod.Patch, $"in/pair/{id}", new { status = "approved" });
                Log.Info($"Phone remote: approved {p.PhoneName}");
            }
            else await DbAsync(HttpMethod.Patch, $"in/pair/{id}", new { status = "denied" });
        }
        finally { p.Ecdh.Dispose(); }
        App.Events.Broadcast("remote", Status());
        return Status();
    }

    static ECDiffieHellman ImportRaw(byte[] raw) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = raw[1..33], Y = raw[33..65] },
    });

    public async Task RemovePhoneAsync(string phoneId)
    {
        SettingsStore.Update(s => s.Remote.Phones.RemoveAll(x => x.Id == phoneId));
        try { if (SignedIn) await DbAsync(HttpMethod.Delete, $"phones/{phoneId}"); } catch { }
        App.Events.Broadcast("remote", Status());
    }

    // ------------------------------------------------------------------ commands

    static readonly Regex[] Blocked =
    {
        new(@"^/api/remote(/|$)"),
        new(@"^/api/app/(?!info$|settings$)"),
        new(@"^/api/servers/import"),
        new(@"/open-folder$"), new(@"/open-native$"), new(@"/backups/reveal$"), new(@"/world/add$"),
        new(@"^/api/network/firewall$"),
        new(@"^/api/playit/login"),
    };

    static bool Allowed(string method, string path)
    {
        if (!path.StartsWith("/api/") || path.Contains("..") || path.Contains('\\')) return false;
        string p = path.Split('?')[0];
        if (Blocked.Any(r => r.IsMatch(p))) return false;
        return method is "GET" or "POST" or "PUT" or "PATCH" or "DELETE";
    }

    async Task OnCommand(string id, JsonNode c)
    {
        if (c is not JsonObject cmd || !Regex.IsMatch(id, @"^[A-Za-z0-9_-]{6,64}$")) return;
        if (!seenCmds.TryAdd(id, 0)) return;
        seenOrder.Enqueue(id);
        while (seenOrder.Count > 2000 && seenOrder.TryDequeue(out var old)) seenCmds.TryRemove(old, out _);
        _ = Task.Run(async () =>
        {
            // long actions: tell the phone right away that the PC got it
            if (!string.Equals(cmd.Str("m"), "GET", StringComparison.OrdinalIgnoreCase)) { try { await DbAsync(HttpMethod.Put, $"res/{id}", new { a = 1 }); } catch { } }
            JsonObject res;
            try { res = await ExecuteAsync(id, cmd); }
            catch (Exception ex) { res = Result(500, new { error = ex.Message }); }
            res["ts"] = NowMs;
            try
            {
                await DbAsync(HttpMethod.Put, $"res/{id}", res);
                await DbAsync(HttpMethod.Delete, $"in/cmd/{id}");
            }
            catch (Exception ex) { Log.Warn("Phone remote reply: " + ex.Message); }
        });
    }

    static JsonObject Result(int status, object body) => new() { ["s"] = status, ["ct"] = "application/json", ["b"] = JsonSerializer.Serialize(body, Json.Api) };

    async Task<JsonObject> ExecuteAsync(string id, JsonObject c)
    {
        string phoneId = c.Str("p");
        string method = (c.Str("m") ?? "GET").ToUpperInvariant();
        string path = c.Str("u") ?? "";
        string body = c.Str("b");
        string sig = c.Str("sig") ?? "";
        long ts = c["ts"]?.GetValue<long>() ?? 0;
        var phone = R.Phones.FirstOrDefault(x => x.Id == phoneId);
        if (phone == null) return Result(403, new { error = "This phone is not connected to this PC anymore. Connect it again.", unpaired = true });
        byte[] expected = HMACSHA256.HashData(Convert.FromBase64String(phone.Secret), Encoding.UTF8.GetBytes($"{id}\n{ts}\n{method}\n{path}\n{body ?? ""}"));
        byte[] given;
        try { given = Convert.FromBase64String(sig); } catch { given = Array.Empty<byte>(); }
        if (!CryptographicOperations.FixedTimeEquals(expected, given)) return Result(403, new { error = "This phone is not connected to this PC anymore. Connect it again.", unpaired = true });
        if (Math.Abs(NowMs - ts) > 5 * 60_000) return Result(408, new { error = "The request is too old (check the clock on your phone and PC)." });
        if (!Allowed(method, path)) return Result(403, new { error = "This can only be done on the PC." });
        if (DateTime.UtcNow - lastSaveUse > TimeSpan.FromMinutes(5))
        {
            lastSaveUse = DateTime.UtcNow;
            SettingsStore.Update(s => { var x = s.Remote.Phones.FirstOrDefault(q => q.Id == phoneId); if (x != null) x.LastUsed = DateTime.Now; });
        }
        lastLive = DateTime.UtcNow;
        using var req = new HttpRequestMessage(new HttpMethod(method), App.Web.BaseUrl + path);
        req.Headers.Add("X-Token", App.Web.Token);
        if (body != null && method != "GET")
        {
            JsonArray files = null;
            if (body.Contains("\"__files\"")) { try { files = (Json.Parse(body) as JsonObject)?["__files"] as JsonArray; } catch { } }
            req.Content = files != null ? await BuildUploadAsync(id, files) : new StringContent(body, Encoding.UTF8, "application/json");
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        using var r = await Util.Http.SendAsync(req, cts.Token);
        byte[] bytes = await r.Content.ReadAsByteArrayAsync(cts.Token);
        if (bytes.Length > 7_000_000) return Result(413, new { error = "Files over 7 MB can only be downloaded on the PC." });
        string ctype = r.Content.Headers.ContentType?.MediaType ?? "";
        var o = new JsonObject { ["s"] = (int)r.StatusCode, ["ct"] = ctype };
        if (ctype.Contains("json") || ctype.StartsWith("text/")) o["b"] = Encoding.UTF8.GetString(bytes);
        else o["b64"] = Convert.ToBase64String(bytes);
        return o;
    }

    public void Shutdown()
    {
        if (!SignedIn || status != "online") return;
        try { DbAsync(HttpMethod.Patch, "~/pcs/" + R.DeviceId, new { online = false, lastSeen = NowMs }).Wait(3000); } catch { }
        runCts?.Cancel();
    }
}
