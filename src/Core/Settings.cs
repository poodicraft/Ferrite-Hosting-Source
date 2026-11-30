namespace McHost;

public sealed class AppSettings
{
    public string ServersFolder { get; set; }
    /// <summary>Server folders that live outside ServersFolder (imported or left behind after changing the folder).</summary>
    public List<string> ExtraServers { get; set; } = new();
    public string Theme { get; set; } = "night";
    public bool Sounds { get; set; } = true;
    public bool Animations { get; set; } = true;
    /// <summary>What to do when the window closes: ask | stop | background | tray (hide to the tray, keep everything running).</summary>
    public string OnClose { get; set; } = "ask";
    public int PreferredPort { get; set; } = 27080;
    public PlayitSettings Playit { get; set; } = new();
    public DnsSettings Dns { get; set; } = new();
    public RemoteSettings Remote { get; set; } = new();
    /// <summary>Start hidden in the tray when Windows starts (so the phone can reach this PC).</summary>
    public bool StartWithWindows { get; set; }
    public bool WelcomeDone { get; set; }
    /// <summary>Desktop buttons that start a server with one click.</summary>
    public List<QuickButtonSettings> QuickButtons { get; set; } = new();
    /// <summary>Desktop shortcut files the app made: server id -> .lnk path.</summary>
    public Dictionary<string, string> QuickFiles { get; set; } = new();
    public int[] WindowBounds { get; set; }   // x, y, w, h
    public bool WindowMaximized { get; set; }
}

public sealed class QuickButtonSettings
{
    public string ServerId { get; set; }
    public int[] Pos { get; set; }              // x, y on the screen
    public bool OnTop { get; set; }
}

public sealed class PlayitSettings
{
    public string AgentId { get; set; }
    public string AccountStatus { get; set; }
}

public sealed class DnsSettings
{
    public string Provider { get; set; } = "duckdns";   // duckdns | desec
    public string Domain { get; set; }                  // duckdns: "myname"  desec: "myname.dedyn.io"
    public string Token { get; set; }
    public bool Enabled { get; set; }
    public string ServerId { get; set; }                // which server the name points to
    public string LastIp { get; set; }
    public string LastTarget { get; set; }
    public DateTime? LastUpdate { get; set; }
    public string LastResult { get; set; }
    public bool LastOk { get; set; }
}

public static class SettingsStore
{
    static readonly object Gate = new();
    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        var s = Json.ReadFile<AppSettings>(Paths.SettingsFile) ?? new AppSettings();
        if (string.IsNullOrWhiteSpace(s.ServersFolder)) s.ServersFolder = Paths.DefaultServers;
        s.ExtraServers ??= new();
        s.Playit ??= new();
        s.Dns ??= new();
        s.Remote ??= new();
        s.Remote.Phones ??= new();
        s.QuickButtons ??= new();
        s.QuickFiles ??= new();
        Current = s;
        try { Directory.CreateDirectory(s.ServersFolder); } catch (Exception ex) { Log.Warn("Servers folder: " + ex.Message); }
        Save();
    }

    public static void Save()
    {
        lock (Gate)
        {
            try { Json.WriteFile(Paths.SettingsFile, Current); }
            catch (Exception ex) { Log.Error("Saving settings failed", ex); }
        }
    }

    public static void Update(Action<AppSettings> change)
    {
        lock (Gate) change(Current);
        Save();
    }
}
