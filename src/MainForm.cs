using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace McHost;

/// <summary>The app window: a WebView2 showing the local UI, with a themed title bar.</summary>
public sealed class MainForm : Form
{
    readonly WebView2 web;
    readonly NotifyIcon tray;
    bool closeAllowed;
    bool exiting;
    bool exitRequested;
    bool startHidden = App.Options.Tray;
    bool trayTipShown;
    (string id, bool launch)? pendingServer = App.Options.StartServer != null ? (App.Options.StartServer, true)
        : App.Options.OpenServer != null ? (App.Options.OpenServer, false) : null;
    public static CoreWebView2Environment Env { get; private set; }

    public MainForm()
    {
        App.Window = this;
        Text = Program.WindowTitle;
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
            if (s != null) Icon = new Icon(s);
        }
        catch { }
        BackColor = Color.FromArgb(14, 16, 34);
        MinimumSize = new Size(1000, 660);
        StartPosition = FormStartPosition.Manual;
        var b = SettingsStore.Current.WindowBounds;
        var screen = Screen.PrimaryScreen!.WorkingArea;
        if (b is { Length: 4 } && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(b[0], b[1], b[2], b[3]))))
            Bounds = new Rectangle(b[0], b[1], Math.Max(b[2], 1000), Math.Max(b[3], 660));
        else
        {
            var w = Math.Min(1440, (int)(screen.Width * 0.85));
            var h = Math.Min(920, (int)(screen.Height * 0.88));
            Bounds = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 2, w, h);
        }
        if (SettingsStore.Current.WindowMaximized) WindowState = FormWindowState.Maximized;

        web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(14, 16, 34) };
        Controls.Add(web);
        Load += async (_, _) => await InitWebAsync();
        FormClosing += OnFormClosing;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Ferrite Hosting", null, (_, _) => ShowFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { exitRequested = true; ShowFromTray(); Close(); });
        tray = new NotifyIcon { Icon = Icon, Text = Program.WindowTitle, Visible = true, ContextMenuStrip = menu };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        FormClosed += (_, _) => { tray.Visible = false; tray.Dispose(); };
    }

    /// <summary>With --tray (Start with Windows) the window starts hidden; the servers and the phone remote still run.</summary>
    protected override void SetVisibleCore(bool value)
    {
        if (value && startHidden)
        {
            startHidden = false;
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
            return;
        }
        base.SetVisibleCore(value);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)NativeMethods.ShowMeMessage && NativeMethods.ShowMeMessage != 0) { ShowFromTray(); return; }
        if (m.Msg == NativeMethods.WM_COPYDATA)
        {
            try
            {
                var cds = Marshal.PtrToStructure<NativeMethods.COPYDATASTRUCT>(m.LParam);
                string text = Marshal.PtrToStringUni(cds.lpData) ?? "";
                if (text.StartsWith("start:")) QuickStart.Launch(text[6..], openApp: true);
                else if (text.StartsWith("open:")) ShowServer(text[5..], launch: false);
                else if (text == "update") { Log.Info("A newer version was opened: handing over to it"); BeginExit("background"); }
                m.Result = (IntPtr)1;
            }
            catch (Exception ex) { Log.Warn("Quick start message: " + ex.Message); }
            return;
        }
        base.WndProc(ref m);
    }

    public void ShowFromTray()
    {
        try
        {
            if (InvokeRequired) { BeginInvoke(ShowFromTray); return; }
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }
        catch (Exception ex) { Log.Warn("Show window: " + ex.Message); }
    }

    /// <summary>Brings the window up on a server's page; "launch" also shows the fun launch screen (desktop shortcut).</summary>
    public void ShowServer(string id, bool launch)
    {
        if (InvokeRequired) { BeginInvoke(() => ShowServer(id, launch)); return; }
        ShowFromTray();
        if (web.CoreWebView2 == null) { pendingServer = (id, launch); return; }
        string fn = launch ? "__quickLaunch" : "__openServer";
        try { _ = web.CoreWebView2.ExecuteScriptAsync($"window.{fn} && window.{fn}({QuickStart.JsString(id)})"); } catch { }
    }

    public void HideToTray()
    {
        if (InvokeRequired) { BeginInvoke(HideToTray); return; }
        Hide();
        if (!trayTipShown)
        {
            trayTipShown = true;
            tray.ShowBalloonTip(5000, "Still running", "Ferrite Hosting keeps running here, so your phone can still control your servers.", ToolTipIcon.Info);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBar(SettingsStore.Current.Theme);
        NativeMethods.SaveMainWindow(Handle);
    }

    /// <summary>Colors the Windows title bar to match the app theme (Windows 11).</summary>
    public void ApplyTitleBar(string theme)
    {
        if (!IsHandleCreated) return;
        var (dark, caption, text) = theme switch
        {
            "day" => (false, 0xF6EAD7, 0x2B1D0E),
            "nether" => (true, 0x10101E, 0xF0E6FF),
            "end" => (true, 0x220E17, 0xF0E6FF),
            _ => (true, 0x220F0E, 0xF0E6FF),
        };
        try
        {
            int d = dark ? 1 : 0;
            NativeMethods.DwmSetWindowAttribute(Handle, 20, ref d, 4);
            int c = caption;
            NativeMethods.DwmSetWindowAttribute(Handle, 35, ref c, 4);
            int t = text;
            NativeMethods.DwmSetWindowAttribute(Handle, 36, ref t, 4);
        }
        catch { }
    }

    async Task InitWebAsync()
    {
        try
        {
            Directory.CreateDirectory(Paths.WebView);
            Env ??= await CoreWebView2Environment.CreateAsync(null, Paths.WebView);
            await web.EnsureCoreWebView2Async(Env);
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException || ex.GetType().Name.Contains("WebView2"))
        {
            var r = MessageBox.Show(this,
                "This app needs the Microsoft Edge WebView2 Runtime (it is normally built into Windows 11).\n\nOpen the download page now?",
                Program.WindowTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes) Util.OpenUrl("https://developer.microsoft.com/microsoft-edge/webview2/");
            closeAllowed = true;
            Close();
            return;
        }
        var cw = web.CoreWebView2;
        cw.Settings.AreDevToolsEnabled = App.Options.Dev;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.AreBrowserAcceleratorKeysEnabled = App.Options.Dev;
        cw.Settings.IsZoomControlEnabled = true;
        cw.Settings.IsGeneralAutofillEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        cw.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Uri.StartsWith("http")) try { Util.OpenUrl(e.Uri); } catch { }
        };
        cw.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(App.Web.BaseUrl) && !e.Uri.StartsWith("about:") && !e.Uri.StartsWith("data:"))
            {
                e.Cancel = true;
                if (e.Uri.StartsWith("http")) try { Util.OpenUrl(e.Uri); } catch { }
            }
        };
        cw.ContextMenuRequested += (_, e) =>
        {
            var target = e.ContextMenuTarget;
            if (App.Options.Dev) return;
            if (!target.IsEditable && !target.HasSelection) { e.Handled = true; return; }
            var keep = new HashSet<string> { "cut", "copy", "paste", "selectAll", "undo", "redo", "pasteAndMatchStyle" };
            for (int i = e.MenuItems.Count - 1; i >= 0; i--)
                if (!keep.Contains(e.MenuItems[i].Name) && e.MenuItems[i].Kind != CoreWebView2ContextMenuItemKind.Separator) e.MenuItems.RemoveAt(i);
        };
        string open = pendingServer is { } ps ? $"&{(ps.launch ? "qs" : "open")}={Uri.EscapeDataString(ps.id)}" : "";
        pendingServer = null;
        cw.Navigate($"{App.Web.BaseUrl}/?t={App.Web.Token}{open}");
    }

    void SaveBounds()
    {
        try
        {
            SettingsStore.Update(s =>
            {
                s.WindowMaximized = WindowState == FormWindowState.Maximized;
                var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                s.WindowBounds = new[] { r.X, r.Y, r.Width, r.Height };
            });
        }
        catch { }
    }

    void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (closeAllowed) { SaveBounds(); return; }
        e.Cancel = true;
        if (exiting) return;
        string mode = SettingsStore.Current.OnClose;
        if (mode == "tray" && !exitRequested && e.CloseReason == CloseReason.UserClosing) { HideToTray(); return; }
        exitRequested = false;
        var running = App.Servers.All.Where(s => s.IsRunning).Select(s => s.Config.Name).ToList();
        if (running.Count == 0) { BeginExit("stop"); return; }
        if (mode == "tray") mode = "ask";
        if (mode is "stop" or "background") { BeginExit(mode); return; }
        if (App.Events.ClientCount > 0)
        {
            App.Events.Broadcast("closeRequest", new { running });
            return;
        }
        var r = MessageBox.Show(this,
            $"{running.Count} server(s) are still running.\n\nYes = stop them safely and exit\nNo = keep them running in the background and exit",
            Program.WindowTitle, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) BeginExit("stop");
        else if (r == DialogResult.No) BeginExit("background");
    }

    /// <summary>Exits the app. "stop" saves and stops every server first.</summary>
    public void BeginExit(string mode)
    {
        if (InvokeRequired) { BeginInvoke(() => BeginExit(mode)); return; }
        if (exiting) return;
        exiting = true;
        App.QuitMode = mode;
        if (mode == "stop" && App.Servers.All.Any(s => s.IsRunning))
        {
            App.Events.Broadcast("shutdown", new { stopping = App.Servers.All.Count(s => s.IsRunning) });
            Task.Run(async () =>
            {
                try { await App.Servers.StopAllAsync(); } catch (Exception ex) { Log.Error("Stopping servers", ex); }
                BeginInvoke(() => { closeAllowed = true; Close(); });
            });
            return;
        }
        closeAllowed = true;
        Close();
    }

    public void CancelExit() => exiting = false;

    public void BringToFront2()
    {
        if (InvokeRequired) { BeginInvoke(BringToFront2); return; }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    /// <summary>Shows a web page (like the playit.gg approval page) in a small window inside the app.</summary>
    public void OpenPopup(string url, string title)
    {
        if (InvokeRequired) { BeginInvoke(() => OpenPopup(url, title)); return; }
        var f = new PopupForm(url, title) { Owner = this };
        f.Show(this);
    }
}

/// <summary>A small in-app browser window (used for the one-time playit.gg approval).</summary>
public sealed class PopupForm : Form
{
    public static readonly List<PopupForm> Open = new();

    public PopupForm(string url, string title)
    {
        Text = title ?? "playit.gg";
        Icon = App.Window?.Icon;
        Size = new Size(980, 760);
        StartPosition = FormStartPosition.CenterParent;
        var web = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(web);
        Load += async (_, _) =>
        {
            try
            {
                await web.EnsureCoreWebView2Async(MainForm.Env);
                web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; web.CoreWebView2.Navigate(e.Uri); };
                web.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                Log.Warn("Popup failed: " + ex.Message);
                try { Util.OpenUrl(url); } catch { }
                Close();
            }
        };
        Open.Add(this);
        FormClosed += (_, _) => Open.Remove(this);
    }

    public static void CloseAll()
    {
        if (App.Window == null) return;
        App.Window.BeginInvoke(() => { foreach (var f in Open.ToList()) f.Close(); });
    }
}

/// <summary>Native folder/file pickers usable from API threads.</summary>
public static class Dialogs
{
    static T OnUi<T>(Func<IWin32Window, T> f)
    {
        if (App.Window != null && App.Window.IsHandleCreated)
            return (T)App.Window.Invoke(() => f(App.Window));
        T result = default;
        var t = new Thread(() => { result = f(null); });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        return result;
    }

    public static string PickFolder(string title, string initial)
    {
        return OnUi(owner =>
        {
            using var d = new FolderBrowserDialog
            {
                Description = title,
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                InitialDirectory = Directory.Exists(initial) ? initial : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            return d.ShowDialog(owner) == DialogResult.OK ? d.SelectedPath : null;
        });
    }

    public static string PickFile(string title, string filter)
    {
        return OnUi(owner =>
        {
            using var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
            return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
        });
    }
}
