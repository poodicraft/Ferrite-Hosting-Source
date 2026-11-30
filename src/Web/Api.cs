using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost;

/// <summary>All HTTP endpoints used by the UI.</summary>
public static class Api
{
    static IResult Ok(object o) => Results.Json(o ?? new { ok = true }, Json.Api);
    static IResult Done() => Results.Json(new { ok = true }, Json.Api);

    static async Task<JsonObject> Body(HttpContext ctx)
    {
        try
        {
            using var r = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            string text = await r.ReadToEndAsync();
            return string.IsNullOrWhiteSpace(text) ? new JsonObject() : (Json.Parse(text) as JsonObject ?? new JsonObject());
        }
        catch { throw new UserException("Invalid request."); }
    }

    static bool Bool(this JsonObject o, string k, bool def = false)
    {
        var n = o[k];
        if (n == null) return def;
        try { return n.GetValue<bool>(); } catch { return n.ToString() is "true" or "1"; }
    }

    static int? IntOrNull(this JsonObject o, string k) => o[k] != null && int.TryParse(o[k].ToString(), out var v) ? v : null;

    static ServerInstance S(string id) => App.Servers.Get(id);

    public static void Map(WebApplication app)
    {
        // error handling for every endpoint
        app.Use(async (ctx, next) =>
        {
            try { await next(ctx); }
            catch (UserException ex)
            {
                if (ctx.Response.HasStarted) return;
                ctx.Response.StatusCode = ex.Status;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }, Json.Api);
            }
            catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Error($"API {ctx.Request.Method} {ctx.Request.Path}", ex);
                if (ctx.Response.HasStarted) return;
                ctx.Response.StatusCode = 500;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }, Json.Api);
            }
        });

        MapApp(app);
        MapServers(app);
        MapPlayers(app);
        MapFilesAndAddons(app);
        MapNetwork(app);
        MapAssets(app);
        MapRemote(app);
    }

    // ------------------------------------------------------------------ app

    static void MapApp(WebApplication app)
    {
        app.MapGet("/api/app/info", () =>
        {
            var st = SettingsStore.Current;
            var mem = GC.GetGCMemoryInfo();
            return Ok(new
            {
                version = "1.0.0",
                icons = IconPack.State,
                root = Paths.Root,
                serversFolder = st.ServersFolder,
                theme = st.Theme,
                sounds = st.Sounds,
                animations = st.Animations,
                onClose = st.OnClose,
                startWithWindows = st.StartWithWindows,
                welcomeDone = st.WelcomeDone,
                headless = App.Options.Headless,
                system = new { ramMb = mem.TotalAvailableMemoryBytes / (1024 * 1024), cpus = Environment.ProcessorCount, os = Environment.OSVersion.VersionString },
                bundle = App.Bundle.Templates.Select(t => new { t.Type, t.Mc, t.Loader, t.Size, t.Java }),
                javas = App.Java.List(),
            });
        });

        app.MapPut("/api/app/settings", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            SettingsStore.Update(s =>
            {
                if (b["theme"] != null) s.Theme = b.Str("theme");
                if (b["sounds"] != null) s.Sounds = b.Bool("sounds");
                if (b["animations"] != null) s.Animations = b.Bool("animations");
                if (b["onClose"] != null && b.Str("onClose") is "ask" or "stop" or "background" or "tray") s.OnClose = b.Str("onClose");
                if (b["welcomeDone"] != null) s.WelcomeDone = b.Bool("welcomeDone");
            });
            if (b["startWithWindows"] != null) Startup.Set(b.Bool("startWithWindows"));
            if (b["theme"] != null && App.Window != null) App.Window.BeginInvoke(() => App.Window.ApplyTitleBar(SettingsStore.Current.Theme));
            return Done();
        });

        app.MapPost("/api/app/pick-folder", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var path = await Task.Run(() => Dialogs.PickFolder(b.Str("title") ?? "Choose a folder", b.Str("initial")));
            return Ok(new { path });
        });

        app.MapPost("/api/app/pick-file", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var path = await Task.Run(() => Dialogs.PickFile(b.Str("title") ?? "Choose a file", b.Str("filter") ?? "All files|*.*"));
            return Ok(new { path });
        });

        app.MapPost("/api/app/servers-folder", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string path = b.Str("path");
            if (string.IsNullOrWhiteSpace(path)) throw new UserException("Choose a folder.");
            await App.Servers.ChangeServersFolderAsync(path, b.Bool("move"), msg => App.Events.Broadcast("toast", new { kind = "info", title = "Moving servers", text = msg }));
            return Ok(new { serversFolder = SettingsStore.Current.ServersFolder });
        });

        app.MapPost("/api/app/open", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string what = b.Str("what");
            string path = what switch
            {
                "servers" => SettingsStore.Current.ServersFolder,
                "root" => Paths.Root,
                "data" => Paths.Data,
                "logs" => Paths.Logs,
                _ => throw new UserException("Unknown folder."),
            };
            Directory.CreateDirectory(path);
            Util.OpenInExplorer(path);
            return Done();
        });

        app.MapPost("/api/app/open-url", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            Util.OpenUrl(b.Str("url") ?? "");
            return Done();
        });

        app.MapPost("/api/app/popup", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string url = b.Str("url") ?? "";
            if (!url.StartsWith("https://")) throw new UserException("Only https links.");
            if (App.Window != null) App.Window.OpenPopup(url, b.Str("title"));
            else Util.OpenUrl(url);
            return Done();
        });

        app.MapPost("/api/app/exit", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string mode = b.Str("mode") switch { "background" => "background", "tray" => "tray", _ => "stop" };
            if (b.Bool("remember")) SettingsStore.Update(s => s.OnClose = mode);
            if (mode == "tray")
            {
                App.Window?.CancelExit();
                App.Window?.HideToTray();
                return Done();
            }
            if (App.Window != null) App.Window.BeginExit(mode);
            else
            {
                App.QuitMode = mode;
                _ = Task.Run(async () => { await Task.Delay(300); App.Quit.Cancel(); });
            }
            return Done();
        });

        app.MapPost("/api/app/cancel-exit", () => { App.Window?.CancelExit(); return Done(); });

        app.MapGet("/api/types", () => Ok(ServerTypes.All.Select(t => new
        {
            t.Id, t.Name, t.Kind, t.Addons, t.Tagline, t.Description, t.Color, t.Advanced,
            bundled = App.Bundle.Templates.Where(b => b.Type == t.Id).Select(b => b.Mc).ToList(),
        })));

        app.MapGet("/api/versions/{type}", async (string type, HttpContext ctx) =>
            Ok(await App.Versions.GetAsync(type, ctx.Request.Query["snapshots"] == "1")));

        app.MapGet("/api/versions/{type}/{mc}/loaders", async (string type, string mc) =>
        {
            try { return Ok(new { loaders = await App.Versions.LoaderVersionsAsync(type, mc) }); }
            catch (Exception ex) { return Ok(new { loaders = new List<string>(), error = ex.Message }); }
        });

        app.MapGet("/api/java", () => Ok(App.Java.List()));
        app.MapPost("/api/java/{major:int}/download", async (int major) =>
        {
            var j = await App.Java.EnsureAsync(major, (s, p) => App.Events.Broadcast("javaProgress", new { major, step = s, percent = Math.Round(p * 100) }));
            return Ok(j);
        });
    }

    // ------------------------------------------------------------------ servers

    static object Details(ServerInstance s)
    {
        var c = s.Config;
        return new
        {
            server = s.Snapshot(),
            config = new
            {
                c.Name, c.Icon, c.Color, c.MemoryMb, c.JavaPath, c.JavaVersion, c.JvmArgs, c.OptimizedFlags, c.AutoRestart, c.AutoStart,
                c.AutoBackupHours, c.KeepBackups, c.NetworkMode, c.Launch, c.RconPort, c.LoaderVersion,
            },
            eula = File.Exists(Path.Combine(s.Folder, "eula.txt")) && Regex.IsMatch(File.ReadAllText(Path.Combine(s.Folder, "eula.txt")), @"eula\s*=\s*true", RegexOptions.IgnoreCase),
            folder = s.Folder,
            args = s.BuildArgs(),
        };
    }

    static void MapServers(WebApplication app)
    {
        app.MapGet("/api/servers", () => Ok(App.Servers.All.Select(s => s.Snapshot())));

        app.MapPost("/api/servers", async (CreateServerRequest r) => Ok((await App.Servers.CreateAsync(r)).Snapshot()));

        app.MapPost("/api/servers/import/analyze", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(await Task.Run(() => ServerImport.Analyze(b.Str("path"))));
        });

        app.MapPost("/api/servers/import/analyze-zip", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string dir = await ServerImport.ExtractZipAsync(b.Str("path"), p => App.Events.Broadcast("importProgress", new { percent = Math.Round(p * 100) }));
            var a = await Task.Run(() => ServerImport.Analyze(dir));
            a.Staging = dir;
            return Ok(a);
        });

        app.MapPost("/api/servers/import/cancel", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string dir = b.Str("staging");
            string root = Path.GetFullPath(SettingsStore.Current.ServersFolder).TrimEnd('\\') + "\\";
            if (!string.IsNullOrEmpty(dir) && Path.GetFullPath(dir).StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && !App.Servers.All.Any(s => s.Folder.StartsWith(dir, StringComparison.OrdinalIgnoreCase)))
                Util.TryDeleteDir(dir);
            return Done();
        });

        app.MapPost("/api/servers/import", async (ImportRequest r) => Ok((await App.Servers.ImportAsync(r)).Snapshot()));

        app.MapPost("/api/servers/{id}/rescan", (string id) => Ok(App.Servers.Rescan(id).Snapshot()));

        app.MapPost("/api/servers/{id}/world/add", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            string name = await ServerImport.AddWorldAsync(s, b.Str("path"), b.Str("name"));
            if (b.Bool("main"))
            {
                if (s.IsRunning) throw new UserException("World added. Stop the server to make it the main world.");
                var p = PropertiesFile.Load(s.PropertiesPath);
                p.Set("level-name", name);
                p.Save(s.PropertiesPath);
                s.InvalidateProps();
            }
            return Ok(new { name });
        });

        app.MapPost("/api/servers/rescan", () => { App.Servers.LoadAll(); return Done(); });

        app.MapGet("/api/servers/{id}", (string id) => Ok(Details(S(id))));

        app.MapMethods("/api/servers/{id}/config", new[] { "PATCH" }, async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            var b = await Body(ctx);
            var c = s.Config;
            if (b["name"] != null) { var n = b.Str("name")?.Trim(); if (!string.IsNullOrEmpty(n)) c.Name = n.Length > 60 ? n[..60] : n; }
            if (b["icon"] != null) c.Icon = b.Str("icon");
            if (b["color"] != null) c.Color = b.Str("color");
            if (b.IntOrNull("memoryMb") is int mem) c.MemoryMb = Util.Clamp(mem, 512, 262144);
            if (b["javaPath"] != null) c.JavaPath = string.IsNullOrWhiteSpace(b.Str("javaPath")) ? null : b.Str("javaPath").Trim().Trim('"');
            if (b.IntOrNull("javaVersion") is int jv) c.JavaVersion = jv;
            if (b["jvmArgs"] != null) c.JvmArgs = b.Str("jvmArgs") ?? "";
            if (b["optimizedFlags"] != null) c.OptimizedFlags = b.Bool("optimizedFlags");
            if (b["autoRestart"] != null) c.AutoRestart = b.Bool("autoRestart");
            if (b["autoStart"] != null) c.AutoStart = b.Bool("autoStart");
            if (b.IntOrNull("autoBackupHours") is int abh) c.AutoBackupHours = Util.Clamp(abh, 0, 168);
            if (b.IntOrNull("keepBackups") is int kb) c.KeepBackups = Util.Clamp(kb, 0, 500);
            s.SaveConfig();
            s.BroadcastStatus();
            return Ok(Details(s));
        });

        app.MapDelete("/api/servers/{id}", async (string id, HttpContext ctx) =>
        {
            await App.Servers.DeleteAsync(id, ctx.Request.Query["files"] == "1");
            QuickStart.Forget(id);
            return Done();
        });

        app.MapPost("/api/servers/{id}/start", async (string id) => { await S(id).StartAsync(); return Done(); });

        // one-click starts from the desktop (a real button, or a shortcut file)
        app.MapGet("/api/quickstart", () => Ok(QuickStart.State()));
        app.MapPost("/api/servers/{id}/desktop-button", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            S(id);
            QuickButtons.Set(id, b.Bool("on"), b["onTop"] != null ? b.Bool("onTop") : null);
            return Ok(QuickStart.State());
        });
        app.MapPost("/api/servers/{id}/desktop-file", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            if (b.Bool("on")) QuickStart.AddShortcut(s); else QuickStart.RemoveShortcut(id);
            return Ok(QuickStart.State());
        });
        app.MapPost("/api/servers/{id}/stop", (string id) => { _ = S(id).StopAsync(); return Done(); });
        app.MapPost("/api/servers/{id}/restart", (string id) =>
        {
            var s = S(id);
            _ = Task.Run(async () =>
            {
                try { await s.RestartAsync(); }
                catch (Exception ex) { App.Events.Broadcast("toast", new { kind = "error", title = "Restart failed", text = ex.Message }); }
            });
            return Done();
        });
        app.MapPost("/api/servers/{id}/kill", (string id) => { S(id).Kill(); return Done(); });

        app.MapGet("/api/servers/{id}/console", (string id, HttpContext ctx) =>
        {
            long.TryParse(ctx.Request.Query["after"], out long after);
            int max = int.TryParse(ctx.Request.Query["max"], out int m) ? Math.Clamp(m, 1, 2000) : 2000;
            return Ok(S(id).GetConsole(after, max));
        });
        app.MapPost("/api/servers/{id}/console", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            await S(id).SendConsoleCommandAsync(b.Str("command"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/console/clear", (string id) => { S(id).ClearConsole(); return Done(); });
        app.MapGet("/api/servers/{id}/history", (string id) => Ok(S(id).History()));

        app.MapPost("/api/servers/{id}/command", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string cmd = (b.Str("command") ?? "").Trim().TrimStart('/');
            if (cmd.Length == 0) throw new UserException("Empty command.");
            if (b.Bool("capture")) return Ok(new { result = await S(id).CaptureCommandAsync(cmd, Math.Clamp(b.IntOrNull("wait") ?? 6000, 500, 30000)) });
            var res = await S(id).RunCommandAsync(cmd, echo: b.Bool("echo", true));
            return Ok(new { result = res });
        });

        app.MapGet("/api/servers/{id}/properties", (string id) =>
        {
            var s = S(id);
            var p = PropertiesFile.Load(s.PropertiesPath);
            return Ok(new { values = p.ToDictionary(), exists = File.Exists(s.PropertiesPath) });
        });
        app.MapPut("/api/servers/{id}/properties", async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            var b = await Body(ctx);
            var p = PropertiesFile.Load(s.PropertiesPath);
            if (b["values"] is JsonObject vals)
            {
                foreach (var kv in vals)
                {
                    if (!Regex.IsMatch(kv.Key, @"^[A-Za-z0-9._\-]{1,80}$")) continue;
                    if (kv.Key is "rcon.password" or "enable-rcon" or "rcon.port") continue; // managed by the app
                    p.Set(kv.Key, kv.Value?.ToString() ?? "");
                }
            }
            p.Save(s.PropertiesPath);
            s.InvalidateProps();
            if (s.Config.NetworkMode == "playit" && App.Playit.Claimed) _ = App.Playit.EnsureTunnelAsync(s).ContinueWith(_ => { });
            s.BroadcastStatus();
            return Ok(new { ok = true, restartNeeded = s.IsRunning });
        });

        app.MapPost("/api/servers/{id}/eula", (string id) =>
        {
            var s = S(id);
            File.WriteAllText(Path.Combine(s.Folder, "eula.txt"), "# Accepted in Ferrite Hosting (https://aka.ms/MinecraftEULA)\neula=true\n");
            return Done();
        });

        app.MapGet("/api/servers/{id}/gamerules", async (string id) => Ok(await LevelData.GetRulesAsync(S(id))));
        app.MapPut("/api/servers/{id}/gamerules", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(new { result = await LevelData.SetRuleAsync(S(id), b.Str("id"), b.Str("value")) });
        });

        app.MapGet("/api/servers/{id}/world", (string id) => Ok(LevelData.Worlds(S(id))));
        app.MapPost("/api/servers/{id}/world/reset", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            if (b.Bool("backup")) await BackupService.CreateAsync(s, "before-reset");
            BackupService.ResetWorld(s, b["seed"] != null ? b.Str("seed") : null);
            return Done();
        });

        app.MapGet("/api/servers/{id}/backups", (string id) => Ok(BackupService.List(S(id))));
        app.MapPost("/api/servers/{id}/backups", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(new { name = await BackupService.CreateAsync(S(id), b.Str("label")) });
        });
        app.MapPost("/api/servers/{id}/backups/restore", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            await BackupService.RestoreAsync(S(id), b.Str("name"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/backups/delete", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            BackupService.Delete(S(id), b.Str("name"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/backups/reveal", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            string dir = Path.Combine(s.Folder, "backups");
            Directory.CreateDirectory(dir);
            string f = b.Str("name") is string n ? Util.SafeJoin(dir, n) : dir;
            Util.OpenInExplorer(f, File.Exists(f));
            return Done();
        });

        app.MapGet("/api/servers/{id}/icon", (string id) =>
        {
            var f = Path.Combine(S(id).Folder, "server-icon.png");
            return File.Exists(f) ? Results.File(File.ReadAllBytes(f), "image/png") : Results.NotFound();
        });
        app.MapPost("/api/servers/{id}/icon", async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms);
            var bytes = ms.ToArray();
            if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50) throw new UserException("The icon must be a PNG image.");
            Util.WriteAllBytesAtomic(Path.Combine(s.Folder, "server-icon.png"), bytes);
            s.BroadcastStatus();
            return Done();
        });
        app.MapDelete("/api/servers/{id}/icon", (string id) =>
        {
            var s = S(id);
            Util.TryDelete(Path.Combine(s.Folder, "server-icon.png"));
            s.BroadcastStatus();
            return Done();
        });

        app.MapPost("/api/servers/{id}/open-folder", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            string p = Util.SafeJoin(s.Folder, b.Str("path") ?? "");
            if (!Directory.Exists(p) && !File.Exists(p)) Directory.CreateDirectory(p);
            Util.OpenInExplorer(p, File.Exists(p));
            return Done();
        });

        app.MapGet("/api/servers/{id}/lang", (string id) => Ok(App.Assets.GetLang(S(id))));
    }

    // ------------------------------------------------------------------ players

    static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        string h = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{h[..8]}-{h[8..12]}-{h[12..16]}-{h[16..20]}-{h[20..]}";
    }

    static async Task<(string uuid, string name)> LookupUuidAsync(ServerInstance s, string name)
    {
        if (!s.Props().GetBool("online-mode", true)) return (OfflineUuid(name), name);
        try
        {
            var j = await Util.GetJsonAsync("https://api.mojang.com/users/profiles/minecraft/" + Uri.EscapeDataString(name), default, 10);
            string id = j.Str("id");
            if (id != null && id.Length == 32)
                return ($"{id[..8]}-{id[8..12]}-{id[12..16]}-{id[16..20]}-{id[20..]}", j.Str("name") ?? name);
        }
        catch { }
        throw new UserException($"Could not find the Minecraft account \"{name}\". Check the spelling (or start the server and try again).");
    }

    static void MapPlayers(WebApplication app)
    {
        app.MapGet("/api/servers/{id}/players", (string id) => Ok(PlayerService.List(S(id))));

        app.MapGet("/api/servers/{id}/players/detail", async (string id, HttpContext ctx) =>
        {
            string uuid = ctx.Request.Query["uuid"];
            string name = ctx.Request.Query["name"];
            if (string.IsNullOrEmpty(uuid)) uuid = null;
            if (string.IsNullOrEmpty(name)) name = null;
            return Ok(await PlayerService.DetailsAsync(S(id), uuid, name));
        });

        app.MapPost("/api/servers/{id}/players/action", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var res = await PlayerService.ActionAsync(S(id), b.Str("name"), b);
            return Ok(new { result = res == null ? null : Util.StripMcColors(res) });
        });

        app.MapPost("/api/servers/{id}/players/edit", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(PlayerService.EditOffline(S(id), b.Str("uuid"), b["changes"] as JsonObject ?? new JsonObject()));
        });

        app.MapGet("/api/servers/{id}/lists", (string id) =>
        {
            var s = S(id);
            JsonNode Read(string f)
            {
                var p = Path.Combine(s.Folder, f);
                try { return File.Exists(p) ? Json.Parse(File.ReadAllText(p)) : new JsonArray(); } catch { return new JsonArray(); }
            }
            return Ok(new { ops = Read("ops.json"), whitelist = Read("whitelist.json"), banned = Read("banned-players.json"), bannedIps = Read("banned-ips.json") });
        });

        app.MapPost("/api/servers/{id}/lists/{list}", async (string id, string list, HttpContext ctx) =>
        {
            var s = S(id);
            var b = await Body(ctx);
            string name = (b.Str("name") ?? "").Trim();
            bool add = b.Str("action") != "remove";
            if (list == "bannedIps")
            {
                if (!Regex.IsMatch(name, @"^[0-9a-fA-F:.]{3,45}$")) throw new UserException("Invalid IP address.");
            }
            else if (!Regex.IsMatch(name, @"^[A-Za-z0-9_.]{1,20}$")) throw new UserException("Invalid player name.");
            if (s.IsRunning)
            {
                string cmd = list switch
                {
                    "ops" => add ? $"op {name}" : $"deop {name}",
                    "whitelist" => add ? $"whitelist add {name}" : $"whitelist remove {name}",
                    "banned" => add ? $"ban {name} {b.Str("reason") ?? ""}".Trim() : $"pardon {name}",
                    "bannedIps" => add ? $"ban-ip {name}" : $"pardon-ip {name}",
                    _ => throw new UserException("Unknown list."),
                };
                return Ok(new { result = Util.StripMcColors(await s.RunCommandAsync(cmd) ?? "") });
            }
            string file = list switch { "ops" => "ops.json", "whitelist" => "whitelist.json", "banned" => "banned-players.json", "bannedIps" => "banned-ips.json", _ => throw new UserException("Unknown list.") };
            string path = Path.Combine(s.Folder, file);
            var arr = File.Exists(path) ? (Json.Parse(File.ReadAllText(path)) as JsonArray ?? new JsonArray()) : new JsonArray();
            string key = list == "bannedIps" ? "ip" : "name";
            for (int i = arr.Count - 1; i >= 0; i--)
                if (string.Equals(arr[i]?.Str(key), name, StringComparison.OrdinalIgnoreCase)) arr.RemoveAt(i);
            if (add)
            {
                string created = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " +0000";
                if (list == "bannedIps")
                    arr.Add(new JsonObject { ["ip"] = name, ["created"] = created, ["source"] = "Server", ["expires"] = "forever", ["reason"] = b.Str("reason") ?? "Banned by an operator." });
                else
                {
                    var (uuid, realName) = await LookupUuidAsync(s, name);
                    var o = new JsonObject { ["uuid"] = uuid, ["name"] = realName };
                    if (list == "ops") { o["level"] = 4; o["bypassesPlayerLimit"] = false; }
                    if (list == "banned") { o["created"] = created; o["source"] = "Server"; o["expires"] = "forever"; o["reason"] = b.Str("reason") ?? "Banned by an operator."; }
                    arr.Add(o);
                }
            }
            Util.WriteAllTextAtomic(path, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return Done();
        });
    }

    // ------------------------------------------------------------------ files & addons

    static void MapFilesAndAddons(WebApplication app)
    {
        app.MapGet("/api/servers/{id}/files", (string id, HttpContext ctx) => Ok(FileService.List(S(id), ctx.Request.Query["path"])));
        app.MapGet("/api/servers/{id}/files/content", (string id, HttpContext ctx) => Ok(FileService.Read(S(id), ctx.Request.Query["path"])));
        app.MapPut("/api/servers/{id}/files/content", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.Write(S(id), b.Str("path"), b.Str("content"), b.Str("mode"), b.Str("encoding"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/files/new", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.Create(S(id), b.Str("path"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/files/open-native", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.OpenNative(S(id), b.Str("path"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/files/upload", async (string id, HttpContext ctx) =>
        {
            var form = await ctx.Request.ReadFormAsync();
            int n = await FileService.SaveUploadsAsync(S(id), ctx.Request.Query["path"], form.Files);
            return Ok(new { saved = n });
        });
        app.MapPost("/api/servers/{id}/files/delete", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.Delete(S(id), (b["paths"] as JsonArray ?? new JsonArray()).Select(p => p?.ToString()).Where(p => p != null));
            return Done();
        });
        app.MapPost("/api/servers/{id}/files/rename", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.Rename(S(id), b.Str("path"), b.Str("name"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/files/mkdir", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            FileService.MakeDir(S(id), b.Str("path"));
            return Done();
        });
        app.MapGet("/api/servers/{id}/files/download", (string id, HttpContext ctx) =>
        {
            string f = Util.SafeJoin(S(id).Folder, ctx.Request.Query["path"]);
            if (!File.Exists(f)) throw new UserException("File not found.", 404);
            return Results.File(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), "application/octet-stream", Path.GetFileName(f));
        });

        app.MapGet("/api/servers/{id}/addons", (string id) => Ok(AddonService.List(S(id))));
        app.MapPost("/api/servers/{id}/addons/toggle", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            AddonService.Toggle(S(id), b.Str("file"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/addons/delete", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            AddonService.Delete(S(id), b.Str("file"));
            return Done();
        });
        app.MapPost("/api/servers/{id}/addons/upload", async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            var form = await ctx.Request.ReadFormAsync();
            string rel = Path.GetRelativePath(s.Folder, AddonService.Folder(s));
            int n = await FileService.SaveUploadsAsync(s, rel, form.Files);
            return Ok(new { saved = n });
        });
        app.MapGet("/api/servers/{id}/addons/icon", (string id, HttpContext ctx) =>
        {
            var bytes = AddonService.Icon(S(id), ctx.Request.Query["file"]);
            return bytes == null ? Results.NotFound() : Results.File(bytes, "image/png");
        });
        app.MapGet("/api/servers/{id}/addons/search", async (string id, HttpContext ctx) =>
        {
            int.TryParse(ctx.Request.Query["offset"], out int offset);
            return Ok(await AddonService.SearchAsync(S(id), ctx.Request.Query["q"], offset));
        });
        app.MapPost("/api/servers/{id}/addons/install", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(await AddonService.InstallAsync(S(id), b.Str("projectId"), b.Bool("anyVersion")));
        });

        // featured add-ons: their settings files, LuckPerms' groups, and their pictures/download counts
        app.MapGet("/api/servers/{id}/addon-config", (string id, HttpContext ctx) =>
        {
            string dir = ctx.Request.Query["dir"];
            return Ok(string.IsNullOrEmpty(dir) ? AddonConfig.ReadFile(S(id), ctx.Request.Query["path"]) : AddonConfig.ReadDir(S(id), dir, ctx.Request.Query["ext"]));
        });
        app.MapPost("/api/servers/{id}/addon-config", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(AddonConfig.Apply(S(id), b.Str("path"), b["edits"] as JsonArray, b.Bool("create")));
        });
        app.MapGet("/api/servers/{id}/luckperms", async (string id) => Ok(await AddonConfig.LuckPermsAsync(S(id))));
        // (HttpRequest, not HttpContext: a lambda taking only HttpContext would be treated as a raw handler and its result dropped)
        app.MapGet("/api/featured/meta", async (HttpRequest req) =>
            Ok(await AddonConfig.FeaturedMetaAsync(((string)req.Query["slugs"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))));
    }

    // ------------------------------------------------------------------ network

    static void MapNetwork(WebApplication app)
    {
        // A one-line lambda that only takes HttpContext binds as a RequestDelegate and its result is thrown
        // away (an empty 200). A block body with "return" keeps the answer.
        app.MapGet("/api/network", async (HttpContext ctx) => { return Ok(await App.Network.InfoAsync(ctx.Request.Query["refresh"] == "1")); });
        app.MapPost("/api/network/firewall", async () => Ok(await App.Network.AddFirewallRulesAsync()));

        app.MapGet("/api/servers/{id}/addresses", async (string id) =>
        {
            var s = S(id);
            int port = s.Port;
            string P(string host) => port == 25565 ? host : $"{host}:{port}";
            var locals = UpnpClient.LocalIPv4s();
            string pub = await App.Network.GetPublicIpAsync();
            var dns = SettingsStore.Current.Dns;
            string custom = dns.Enabled && (dns.ServerId == s.Config.Id || (dns.ServerId == null && App.Servers.All.FirstOrDefault() == s)) ? App.Dns.DisplayAddress() : null;
            return Ok(new
            {
                mode = s.Config.NetworkMode,
                port,
                thisPc = P("localhost"),
                lan = locals.Select(P).ToList(),
                publicAddress = pub == null ? null : s.Config.NetworkMode == "upnp" && s.Config.UpnpExternalPort > 0 ? $"{pub}:{s.Config.UpnpExternalPort}" : P(pub),
                playit = s.Config.PlayitAddress,
                custom,
                extraPorts = s.Config.UpnpExtraPorts ?? new List<ForwardedPort>(),
            });
        });

        // more ports opened on the router with the game port, for plugins friends reach directly (resource pack...)
        app.MapPost("/api/servers/{id}/network/extra-ports", async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            var b = await Body(ctx);
            var list = new List<ForwardedPort>();
            int gameExt = s.Config.UpnpExternalPort > 0 ? s.Config.UpnpExternalPort : s.Port;
            foreach (var n in b["ports"] as JsonArray ?? new JsonArray())
            {
                if (!int.TryParse(n?["port"]?.ToString(), out int port) || port < 1 || port > 65535)
                    throw new UserException("A port is a number from 1 to 65535.");
                string proto = string.Equals(n.Str("protocol"), "UDP", StringComparison.OrdinalIgnoreCase) ? "UDP" : "TCP";
                if (App.Servers.All.Any(x => x.Config.RconPort == port))
                    throw new UserException($"Port {port} is the app's private control port (RCON). It must never be opened to the internet.");
                if (proto == "TCP" && (port == s.Port || port == gameExt))
                    throw new UserException($"Port {port} is the server's own port - it's already forwarded.");
                var fp = new ForwardedPort { Port = port, Protocol = proto };
                if (!list.Any(x => x.Same(fp))) list.Add(fp);
            }
            if (list.Count > 10) throw new UserException("Keep it to 10 extra ports or fewer.");
            var removed = (s.Config.UpnpExtraPorts ?? new()).Where(o => !list.Any(x => x.Same(o))).ToList();
            s.Config.UpnpExtraPorts = list;
            s.SaveConfig();
            object result = null;
            if (s.Config.NetworkMode == "upnp")
            {
                await App.Network.RemoveUpnpForServerAsync(s, false, removed);
                result = await App.Network.EnsureUpnpForServerAsync(s);
            }
            return Ok(new { ports = list, result });
        });

        app.MapPost("/api/servers/{id}/network", async (string id, HttpContext ctx) =>
        {
            var s = S(id);
            var b = await Body(ctx);
            string mode = b.Str("mode") switch { "upnp" => "upnp", "playit" => "playit", _ => "local" };
            string old = s.Config.NetworkMode;
            s.Config.NetworkMode = mode;
            s.SaveConfig();
            s.BroadcastStatus();
            object result = null;
            if (old == "upnp" && mode != "upnp") _ = App.Network.RemoveUpnpForServerAsync(s, true, s.Config.UpnpExtraPorts);
            if (mode == "upnp") result = await App.Network.EnsureUpnpForServerAsync(s);
            if (mode == "playit" && App.Playit.Claimed)
            {
                try { result = new { ok = true, address = await App.Playit.EnsureTunnelAsync(s) }; }
                catch (UserException ex) { result = new { ok = false, error = ex.Message }; }
            }
            return Ok(new { mode, result });
        });

        app.MapPost("/api/servers/{id}/network/check", async (string id, HttpContext ctx) =>
        {
            var b = await Body(ctx);
            var s = S(id);
            string address = b.Str("address");
            string host = address;
            int port = 0;
            var m = Regex.Match(address ?? "", @"^(.+):(\d+)$");
            if (m.Success) { host = m.Groups[1].Value; port = int.Parse(m.Groups[2].Value); }
            return Ok(await App.Network.CheckReachableAsync(host, port));
        });

        app.MapGet("/api/playit", () => Ok(App.Playit.Status()));
        app.MapPost("/api/playit/claim", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            string url = App.Playit.StartClaim();
            if (b.Bool("popup", true) && App.Window != null) App.Window.OpenPopup(url, "Connect playit.gg - click Approve / Add Agent");
            else if (b.Bool("browser")) Util.OpenUrl(url);
            return Ok(App.Playit.Status());
        });
        app.MapPost("/api/playit/claim/cancel", () => { App.Playit.CancelClaim(); return Done(); });
        app.MapPost("/api/playit/reset", async () => { await App.Playit.ResetAsync(); return Done(); });
        app.MapPost("/api/playit/refresh", async () => { await App.Playit.RefreshRunDataAsync(); return Ok(App.Playit.Status()); });
        app.MapPost("/api/playit/login", async () =>
        {
            string url = await App.Playit.GuestLoginUrlAsync();
            Util.OpenUrl(url);
            return Ok(new { url });
        });
        app.MapGet("/api/playit/log", () => Ok(new { log = App.Playit.AgentLogTail() }));
        app.MapPost("/api/servers/{id}/playit", async (string id) => Ok(new { address = await App.Playit.EnsureTunnelAsync(S(id)) }));

        app.MapGet("/api/dns", () => Ok(App.Dns.Status()));
        app.MapPut("/api/dns", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(await App.Dns.ConfigureAsync(b.Str("provider"), b.Str("domain"), b.Str("token"), b.Bool("enabled"), b.Str("serverId")));
        });
        app.MapPost("/api/dns/update", async () => Ok(await App.Dns.UpdateAsync(true)));
    }

    // ------------------------------------------------------------------ assets

    static void MapAssets(WebApplication app)
    {
        app.MapGet("/api/icons", () => Ok(new { state = IconPack.State, items = IconPack.Items() }));
        app.MapPost("/api/icons/retry", () => { IconPack.Start(false, retryNow: true); return Ok(IconPack.State); });
        app.MapGet("/api/icons/{id}", (string id, HttpContext ctx) =>
        {
            var png = IconPack.Get(id);
            if (png == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "max-age=31536000, immutable";   // the URL carries the pack id
            return Results.File(png, "image/png");
        });
        app.MapGet("/api/head/{key}", async (string key, HttpContext ctx) =>
        {
            var f = await App.Assets.HeadAsync(key);
            if (f == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "max-age=3600";
            return Results.File(File.ReadAllBytes(f), "image/png");
        });
    }

    // ------------------------------------------------------------------ phone remote

    static void MapRemote(WebApplication app)
    {
        app.MapGet("/api/remote", () => Ok(App.Remote.Status()));
        app.MapPost("/api/remote/config", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(await App.Remote.ConfigureAsync(b.Str("text"), b.Str("databaseUrl"), b.Str("webClientId")));
        });
        app.MapPost("/api/remote/web-client-id", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            App.Remote.SetWebClientId(b.Str("webClientId"));
            return Ok(App.Remote.Status());
        });
        app.MapPost("/api/remote/config/clear", () => { App.Remote.ClearConfig(); return Ok(App.Remote.Status()); });
        app.MapPost("/api/remote/login", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            return Ok(await App.Remote.SignInEmailAsync(b.Str("email"), b.Str("password"), b.Bool("create")));
        });
        app.MapPost("/api/remote/reset-password", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            await App.Remote.ResetPasswordAsync(b.Str("email"));
            return Done();
        });
        app.MapPost("/api/remote/google", () => Ok(new { url = App.Remote.BeginGoogle() }));
        app.MapPost("/api/remote/logout", async () => { await App.Remote.SignOutAsync(); return Ok(App.Remote.Status()); });
        app.MapPost("/api/remote/enabled", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            App.Remote.SetEnabled(b.Bool("enabled", true));
            return Ok(App.Remote.Status());
        });
        app.MapPost("/api/remote/device", async (HttpContext ctx) =>
        {
            var b = await Body(ctx);
            await App.Remote.RenameAsync(b.Str("name"));
            return Ok(App.Remote.Status());
        });
        app.MapPost("/api/remote/pair/{id}/{answer}", async (string id, string answer) => Ok(await App.Remote.AnswerPairAsync(id, answer == "approve")));
        app.MapDelete("/api/remote/phones/{id}", async (string id) => { await App.Remote.RemovePhoneAsync(id); return Ok(App.Remote.Status()); });
        app.MapPost("/api/remote/apk/reveal", () =>
        {
            string dir = Path.Combine(Paths.Root, "release");
            var apk = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.apk").FirstOrDefault() : null;
            if (apk != null) Util.OpenInExplorer(apk, true);
            else if (Directory.Exists(dir)) Util.OpenInExplorer(dir);
            else throw new UserException("The release folder with the phone app was not found next to the app.");
            return Done();
        });
        // The Google sign-in page runs in the normal browser; the one-time code in its link protects this call.
        app.MapPost("/remote-auth/complete", async (HttpContext ctx) => { return Ok(App.Remote.CompleteGoogle(await Body(ctx))); });
    }
}
