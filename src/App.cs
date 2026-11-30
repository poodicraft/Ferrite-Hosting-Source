using System.Runtime.InteropServices;

namespace McHost;

/// <summary>Holds the app-wide services.</summary>
public static class App
{
    public static AppOptions Options { get; set; } = new();
    public static readonly EventHub Events = new();
    public static readonly BundleStore Bundle = new();
    public static readonly JavaManager Java = new();
    public static readonly VersionService Versions = new();
    public static readonly Installer Installer = new();
    public static readonly ServerManager Servers = new();
    public static readonly NetworkService Network = new();
    public static readonly PlayitService Playit = new();
    public static readonly DnsService Dns = new();
    public static readonly AssetService Assets = new();
    public static readonly RemoteService Remote = new();
    public static WebHost Web { get; private set; }
    public static MainForm Window { get; set; }
    public static readonly CancellationTokenSource Quit = new();
    /// <summary>How the app is closing: "stop" (stop servers) or "background" (leave them running).</summary>
    public static string QuitMode { get; set; } = "stop";

    public static void InitCore()
    {
        SettingsStore.Load();
        Bundle.Load();
    }

    public static async Task StartAsync()
    {
        Servers.LoadAll();
        Web = new WebHost();
        await Web.StartAsync();
        Playit.Init();
        Dns.Start();
        Network.StartRefresher();
        BackupService.StartScheduler();
        Servers.AutoStartAll();
        Remote.Start();
        IconPack.Start(appStart: true);   // item pictures: drawn once from Mojang's game files, in the background
        if (SettingsStore.Current.StartWithWindows) { try { Startup.Set(true); } catch { } } // keep the entry pointing at this exe
        Log.Info($"Ready on {Web.BaseUrl}");
    }

    /// <summary>Closes the app. mode: "stop" stops servers first, "background" leaves them running.</summary>
    public static async Task ShutdownAsync(string mode)
    {
        Log.Info("Shutting down, mode=" + mode);
        try { Remote.Shutdown(); } catch { }
        if (mode == "background")
        {
            foreach (var s in Servers.All) s.DetachForExit();
        }
        else
        {
            App.Events.Broadcast("shutdown", new { stopping = Servers.All.Count(s => s.IsRunning) });
            await Servers.StopAllAsync();
            Playit.StopAgent();
        }
        try { if (Web != null) await Web.StopAsync(); } catch { }
    }
}

static class NativeMethods
{
    [DllImport("kernel32.dll")] public static extern bool AttachConsole(int dwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    public static readonly uint ShowMeMessage = RegisterWindowMessage("MinecraftServerHosting.ShowMe");
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int dwProcessId);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int processId);
    [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, ref COPYDATASTRUCT lParam);
    public const int WM_COPYDATA = 0x004A;
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    static string WindowFile => Path.Combine(Paths.Data, "window.hwnd");

    public static void SaveMainWindow(IntPtr h) { try { File.WriteAllText(WindowFile, h.ToInt64().ToString()); } catch { } }

    /// <summary>The running app's window for this app folder (falls back to the window title).</summary>
    public static IntPtr FindMainWindow(string title)
    {
        try
        {
            if (File.Exists(WindowFile) && long.TryParse(File.ReadAllText(WindowFile), out long v) && IsWindow((IntPtr)v)) return (IntPtr)v;
        }
        catch { }
        return FindWindow(null, title);
    }

    /// <summary>Gives a text to the running app window (WM_COPYDATA), e.g. "start:serverId".</summary>
    public static void SendText(IntPtr hWnd, string text)
    {
        var ptr = Marshal.StringToHGlobalUni(text);
        try
        {
            var cds = new COPYDATASTRUCT { cbData = (text.Length + 1) * 2, lpData = ptr };
            SendMessage(hWnd, WM_COPYDATA, IntPtr.Zero, ref cds);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }
}
