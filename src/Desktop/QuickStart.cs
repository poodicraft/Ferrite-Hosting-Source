using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace McHost;

/// <summary>
/// One-click server starts from outside the app: the desktop button (QuickButtonForm), a desktop shortcut file
/// ("Ferrite Hosting.exe --start id", which starts the server and opens its page) and the phone's home-screen
/// shortcut (made by the phone app itself). Also draws the server's icon for them.
/// </summary>
public static class QuickStart
{
    // the same pictures the app shows for a server (components.js: CHOICE_TEX / TYPE_ICON)
    static readonly Dictionary<string, string> ChoiceTex = new()
    {
        ["grass"] = "mc/grass_block", ["diamond"] = "mc/diamond", ["sword"] = "mc/diamond_sword", ["pickaxe"] = "mc/iron_pickaxe",
        ["tnt"] = "mc/tnt", ["chest"] = "mc/barrel", ["heart"] = "mc/heart", ["cake"] = "mc/cake", ["star"] = "mc/nether_star",
        ["potion"] = "mc/potion", ["apple"] = "mc/golden_apple", ["skull"] = "mc/bone", ["fire"] = "mc/fire_charge",
        ["crown"] = "mc/golden_helmet", ["slime"] = "mc/slime_ball", ["pearl"] = "mc/ender_pearl",
        ["vanilla"] = "mc/grass_block", ["paper"] = "logos/paper", ["fabric"] = "logos/fabric", ["neoforge"] = "logos/neoforge", ["folia"] = "logos/folia",
    };

    public static Color ParseColor(string hex)
    {
        try { return ColorTranslator.FromHtml(string.IsNullOrWhiteSpace(hex) ? "#5ec44a" : hex); }
        catch { return Color.FromArgb(94, 196, 74); }
    }

    static string CustomIcon(string folder) => Path.Combine(folder ?? "", "server-icon.png");

    /// <summary>Changes whenever the server's picture does.</summary>
    public static string IconKey(string folder, string icon)
    {
        var f = CustomIcon(folder);
        return folder != null && File.Exists(f) ? "file:" + File.GetLastWriteTimeUtc(f).Ticks : "pick:" + icon;
    }

    public static Bitmap ServerIcon(ServerInstance s) => ServerIcon(s.Folder, s.Config.Icon);

    /// <summary>The server's picture: its own server-icon.png, or the item / logo picked for it in the app.</summary>
    public static Bitmap ServerIcon(string folder, string icon)
    {
        try
        {
            var f = CustomIcon(folder);
            if (folder != null && File.Exists(f)) return new Bitmap(new MemoryStream(File.ReadAllBytes(f)));
        }
        catch { }
        string tex = ChoiceTex.GetValueOrDefault(icon ?? "", "mc/grass_block");
        foreach (var ext in new[] { ".png", ".jpg" })
            if (UiFile("img/" + tex + ext) is byte[] b)
                try { return new Bitmap(new MemoryStream(b)); } catch { }
        return null;
    }

    /// <summary>A file of the app's own screens (from --ui-dir while developing, else built into the app).</summary>
    static byte[] UiFile(string rel)
    {
        if (!string.IsNullOrEmpty(App.Options.UiDir))
        {
            var p = Path.Combine(App.Options.UiDir, rel.Replace('/', '\\'));
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
        // built-in files are named like "ui/img\mc\x.png" (folders keep Windows' backslashes)
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("ui/" + rel) ?? asm.GetManifestResourceStream("ui/" + rel.Replace('/', '\\'));
        if (s == null) return null;
        var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ starting

    /// <summary>Starts the server (if it's off) and, if asked, opens the app on its page with the launch screen.</summary>
    public static void Launch(string id, bool openApp)
    {
        var s = App.Servers.All.FirstOrDefault(x => x.Config.Id == id);
        if (s != null && s.Status is ServerStatus.Stopped or ServerStatus.Crashed && s.Config.InstallState == "ready")
            Task.Run(async () =>
            {
                try { await s.StartAsync(); }
                catch (Exception ex)
                {
                    Log.Warn($"Quick start of {s.Config.Name} failed: {ex.Message}");
                    App.Events.Broadcast("quickLaunchError", new { id, error = ex.Message });
                }
            });
        if (openApp) App.Window?.ShowServer(id, launch: true);
    }

    public static void OpenInApp(string id) => App.Window?.ShowServer(id, launch: false);

    public static object State() => new
    {
        canButton = true,
        startWithWindows = SettingsStore.Current.StartWithWindows,
        items = App.Servers.All.Select(s => new
        {
            id = s.Config.Id,
            button = QuickButtons.IsOn(s.Config.Id),
            onTop = QuickButtons.OnTop(s.Config.Id),
            file = HasShortcut(s.Config.Id),
        }),
    };

    // ------------------------------------------------------------------ desktop shortcut file

    static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public static bool HasShortcut(string id) =>
        SettingsStore.Current.QuickFiles.TryGetValue(id, out var path) && File.Exists(path);

    /// <summary>Puts "Start (server).lnk" on the desktop, with the server's picture and a green play badge as its icon.</summary>
    public static string AddShortcut(ServerInstance s)
    {
        RemoveShortcut(s.Config.Id);
        string exe = Environment.ProcessPath ?? throw new UserException("Can't find the app's own file.");
        string args = $"--start {s.Config.Id}" + QuickButtonHost.RootArg(exe);
        string dir = Path.Combine(Paths.Data, "shortcuts");
        Directory.CreateDirectory(dir);
        string ico = Path.Combine(dir, s.Config.Id + ".ico");
        File.WriteAllBytes(ico, MakeIco(s));

        string baseName = "Start " + string.Concat((s.Config.Name ?? "server").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        string lnk = Path.Combine(Desktop, baseName + ".lnk");
        for (int i = 2; File.Exists(lnk); i++) lnk = Path.Combine(Desktop, $"{baseName} ({i}).lnk");

        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new UserException("Windows can't make shortcuts right now.");
        object shell = Activator.CreateInstance(shellType);
        try
        {
            dynamic sc = ((dynamic)shell).CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.Arguments = args;
            sc.WorkingDirectory = Path.GetDirectoryName(exe);
            sc.IconLocation = ico + ",0";
            sc.Description = $"Start {s.Config.Name} with Ferrite Hosting";
            sc.Save();
            Marshal.FinalReleaseComObject(sc);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
        SettingsStore.Update(x => x.QuickFiles[s.Config.Id] = lnk);
        return lnk;
    }

    public static void RemoveShortcut(string id)
    {
        if (SettingsStore.Current.QuickFiles.TryGetValue(id, out var path))
        {
            Util.TryDelete(path);
            SettingsStore.Update(x => x.QuickFiles.Remove(id));
        }
        Util.TryDelete(Path.Combine(Paths.Data, "shortcuts", id + ".ico"));
    }

    /// <summary>A deleted server takes its desktop button and shortcut with it.</summary>
    public static void Forget(string id)
    {
        try { RemoveShortcut(id); } catch { }
        try { if (QuickButtons.IsOn(id)) QuickButtons.Set(id, false, null); } catch { }
    }

    /// <summary>An .ico (256, 48, 32 and 16 px, PNG inside) of the server's picture on a colored tile, with a play badge.</summary>
    static byte[] MakeIco(ServerInstance s)
    {
        int[] sizes = { 256, 48, 32, 16 };
        using var pic = ServerIcon(s);
        var color = ParseColor(s.Config.Color);
        var pngs = sizes.Select(size =>
        {
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float pad = size * 0.04f, r = size * 0.22f;
                var tile = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
                using (var path = RoundRect(tile, r))
                {
                    using var bg = new LinearGradientBrush(tile, QuickButtonForm.Mix(color, Color.White, 0.18f), QuickButtonForm.Mix(color, Color.Black, 0.45f), 90f);
                    g.FillPath(bg, path);
                    using var edge = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1, size / 64f));
                    g.DrawPath(edge, path);
                }
                if (pic != null)
                {
                    float isz = size * (size <= 16 ? 0.86f : 0.66f), off = (size - isz) / 2 - (size <= 16 ? 0 : size * 0.02f);
                    g.InterpolationMode = pic.Width <= 64 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    if (pic.Width <= 64) g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(pic, new RectangleF(off, off, isz, isz), new RectangleF(0, 0, pic.Width, pic.Height), GraphicsUnit.Pixel);
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                }
                if (size >= 32)
                {
                    float br = size * 0.19f, bx = size - br - pad * 1.2f, by = size - br - pad * 1.2f;
                    using (var b = new LinearGradientBrush(new RectangleF(bx - br, by - br, 2 * br, 2 * br), Color.FromArgb(120, 230, 110), Color.FromArgb(40, 150, 60), 90f))
                        g.FillEllipse(b, bx - br, by - br, 2 * br, 2 * br);
                    using (var p = new Pen(Color.White, Math.Max(1.5f, size / 40f))) g.DrawEllipse(p, bx - br, by - br, 2 * br, 2 * br);
                    float t = br * 0.5f;
                    g.FillPolygon(Brushes.White, new[] { new PointF(bx - t * 0.6f, by - t), new PointF(bx - t * 0.6f, by + t), new PointF(bx + t, by) });
                }
            }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }).ToList();

        using var o = new MemoryStream();
        using var w = new BinaryWriter(o);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        return o.ToArray();
    }

    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>For WM_COPYDATA from a second copy of the app ("start:id").</summary>
    public static string JsString(string s) => JsonSerializer.Serialize(s);
}
