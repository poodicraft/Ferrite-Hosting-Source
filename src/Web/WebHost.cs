using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace McHost;

/// <summary>The local web server (127.0.0.1 only) that serves the UI and the API.</summary>
public sealed class WebHost
{
    WebApplication app;
    public int Port { get; private set; }
    public string Token { get; private set; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    Dictionary<string, byte[]> embedded;

    public async Task StartAsync()
    {
        Token = App.Options.Token ?? Util.RandomSecret(24);
        LoadEmbeddedUi();
        int port = App.Options.Port > 0 ? App.Options.Port : SettingsStore.Current.PreferredPort;
        if (port <= 0 || !IsLoopbackPortFree(port)) port = 0;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = Paths.Root,
            EnvironmentName = "Production",
            Args = Array.Empty<string>(),
        });
        builder.Logging.ClearProviders();
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            var src = Json.Api;
            o.SerializerOptions.PropertyNamingPolicy = src.PropertyNamingPolicy;
            o.SerializerOptions.IncludeFields = true;
            o.SerializerOptions.Encoder = src.Encoder;
            o.SerializerOptions.NumberHandling = src.NumberHandling;
            foreach (var c in src.Converters) o.SerializerOptions.Converters.Add(c);
        });
        builder.Services.Configure<FormOptions>(o =>
        {
            o.MultipartBodyLengthLimit = long.MaxValue;
            o.ValueLengthLimit = int.MaxValue;
        });
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, port);
            k.Limits.MaxRequestBodySize = null;
        });
        app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Use(Guard);
        Api.Map(app);
        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await App.Events.HandleAsync(ws, App.Quit.Token);
        });
        app.MapFallback("{**path}", ServeStatic);
        await app.StartAsync();
        var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Port = new Uri(addr).Port;
        if (Port != SettingsStore.Current.PreferredPort && App.Options.Port == 0)
            SettingsStore.Update(s => s.PreferredPort = Port);
    }

    public async Task StopAsync()
    {
        if (app != null) await app.StopAsync(new CancellationTokenSource(TimeSpan.FromSeconds(3)).Token);
    }

    static bool IsLoopbackPortFree(int port)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch { return false; }
    }

    async Task Guard(HttpContext ctx, RequestDelegate next)
    {
        string host = ctx.Request.Host.Host;
        if (host != "127.0.0.1" && host != "localhost")
        {
            ctx.Response.StatusCode = 403;
            return;
        }
        string path = ctx.Request.Path.Value ?? "/";
        if (path == "/" && ctx.Request.Query["t"] == Token)
        {
            ctx.Response.Cookies.Append("mcsh", Token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
        }
        bool needsAuth = path.StartsWith("/api/") || path == "/ws";
        if (needsAuth)
        {
            string supplied = ctx.Request.Headers["X-Token"].FirstOrDefault()
                              ?? ctx.Request.Query["t"].FirstOrDefault()
                              ?? ctx.Request.Cookies["mcsh"];
            if (supplied != Token)
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            // Writes must carry the header (a web page elsewhere can't add it), cookies alone aren't enough.
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && ctx.Request.Headers["X-Token"] != Token)
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            string origin = ctx.Request.Headers.Origin.FirstOrDefault();
            if (origin != null && origin != BaseUrl && origin != $"http://localhost:{Port}")
            {
                ctx.Response.StatusCode = 403;
                return;
            }
        }
        await next(ctx);
    }

    void LoadEmbeddedUi()
    {
        embedded = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith("ui/")) continue;
            using var s = asm.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            embedded[name[3..].Replace('\\', '/')] = ms.ToArray();
        }
    }

    static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8",
        [".png"] = "image/png", [".svg"] = "image/svg+xml", [".woff2"] = "font/woff2", [".json"] = "application/json",
        [".ico"] = "image/x-icon", [".jpg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp", [".mp3"] = "audio/mpeg",
    };

    async Task ServeStatic(HttpContext ctx)
    {
        string path = (ctx.Request.Path.Value ?? "/").TrimStart('/');
        if (path.Length == 0) path = "index.html";
        if (path.StartsWith("api/")) { ctx.Response.StatusCode = 404; return; }
        byte[] data = null;
        if (!string.IsNullOrEmpty(App.Options.UiDir))
        {
            try
            {
                string f = Util.SafeJoin(App.Options.UiDir, path);
                if (File.Exists(f)) data = await File.ReadAllBytesAsync(f);
            }
            catch { }
        }
        else embedded.TryGetValue(path, out data);
        if (data == null)
        {
            if (!Path.HasExtension(path) && embedded.TryGetValue("index.html", out data)) path = "index.html";
            else { ctx.Response.StatusCode = 404; return; }
        }
        ctx.Response.ContentType = Mime.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (path == "index.html")
            ctx.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'self' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https://cdn.modrinth.com https://*.modrinth.com; font-src 'self'; connect-src 'self' ws://127.0.0.1:* ws://localhost:*; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
        await ctx.Response.Body.WriteAsync(data);
    }
}
