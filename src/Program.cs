using System.Security.Cryptography;
using System.Text;

namespace McHost;

static class Program
{
    public const string WindowTitle = "Ferrite Hosting";

    /// <summary>Is the running app an older build than this one (e.g. right after an update)?</summary>
    static bool RunningIsOlder(IntPtr window)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(window, out int pid);
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            string running = p.MainModule?.FileName, mine = Environment.ProcessPath;
            if (running == null || mine == null || string.Equals(Path.GetFullPath(running), Path.GetFullPath(mine), StringComparison.OrdinalIgnoreCase)) return false;
            return File.GetLastWriteTimeUtc(mine) > File.GetLastWriteTimeUtc(running);
        }
        catch { return false; }
    }

    [STAThread]
    static int Main(string[] args)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var o = AppOptions.Parse(args);
        App.Options = o;
        Paths.Init(o);
        Log.Init(Paths.Logs);
        if (o.Buttons) return QuickButtonHost.Run();
        if (o.BuildBundle || o.Headless || o.Dev)
        {
            NativeMethods.AttachConsole(-1);
            Log.ToConsole = true;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Warn("Unobserved task: " + e.Exception.GetBaseException().Message); e.SetObserved(); };
        Log.Info($"Ferrite Hosting starting. Root: {Paths.Root}");

        App.InitCore();
        if (o.BuildBundle) return BundleBuilder.RunAsync(o).GetAwaiter().GetResult();

        string mutexName = "MinecraftServerHosting_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Paths.Root.ToLowerInvariant())))[..12];
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first && o.StartServer == null && o.OpenServer == null && !o.Tray && NativeMethods.FindMainWindow(WindowTitle) is var old && old != IntPtr.Zero && RunningIsOlder(old))
        {
            // this is a newer version: the running one closes (servers keep running) and this one takes over
            NativeMethods.SendText(old, "update");
            try { first = mutex.WaitOne(TimeSpan.FromSeconds(20)); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            var h = NativeMethods.FindMainWindow(WindowTitle);
            if (h != IntPtr.Zero && NativeMethods.GetWindowThreadProcessId(h, out int pid) != 0) NativeMethods.AllowSetForegroundWindow(pid);
            if (h != IntPtr.Zero && o.StartServer != null) NativeMethods.SendText(h, "start:" + o.StartServer);
            else if (h != IntPtr.Zero && o.OpenServer != null) NativeMethods.SendText(h, "open:" + o.OpenServer);
            else if (h != IntPtr.Zero && !o.Tray)
            {
                NativeMethods.PostMessage(h, NativeMethods.ShowMeMessage, IntPtr.Zero, IntPtr.Zero);
                if (NativeMethods.IsIconic(h)) NativeMethods.ShowWindow(h, 9);
                NativeMethods.SetForegroundWindow(h);
            }
            return 0;
        }

        try
        {
            App.StartAsync().GetAwaiter().GetResult();
            if (o.StartServer != null) QuickStart.Launch(o.StartServer, openApp: false);   // the window opens on its page
            QuickButtonHost.AppStarted();
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            MessageBox.Show("Ferrite Hosting could not start:\n\n" + ex.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        if (o.Headless)
        {
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; App.Quit.Cancel(); };
            Log.Info($"Headless mode. Open {App.Web.BaseUrl}/?t={App.Web.Token}");
            try { Task.Delay(Timeout.Infinite, App.Quit.Token).Wait(); } catch { }
            QuickButtonHost.AppStopped();
            App.ShutdownAsync(App.QuitMode).GetAwaiter().GetResult();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        QuickButtonHost.AppStopped();
        try { App.ShutdownAsync(App.QuitMode).GetAwaiter().GetResult(); } catch (Exception ex) { Log.Error("Shutdown", ex); }
        return 0;
    }
}
