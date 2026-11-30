namespace McHost;

/// <summary>Per-server settings, saved as mcsh-server.json inside the server folder.</summary>
public sealed class ServerConfig
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string McVersion { get; set; }
    public string LoaderVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string Icon { get; set; } = "grass";
    public string Color { get; set; } = "#5ec44a";
    public int MemoryMb { get; set; } = 2048;
    public string JavaPath { get; set; }
    public int JavaVersion { get; set; }
    public string JvmArgs { get; set; } = "";
    public bool OptimizedFlags { get; set; } = true;
    public LaunchInfo Launch { get; set; } = new();
    public bool AutoRestart { get; set; } = true;
    public bool AutoStart { get; set; }
    public int RconPort { get; set; }
    public string RconPassword { get; set; }
    public string NetworkMode { get; set; } = "local";   // local | upnp | playit
    /// <summary>Router port friends use when it differs from the server port (some providers block 25565).</summary>
    public int UpnpExternalPort { get; set; }
    /// <summary>More ports opened on the router with the game port, for plugins friends reach directly
    /// (a resource pack download, voice chat...). Same number outside and inside.</summary>
    public List<ForwardedPort> UpnpExtraPorts { get; set; } = new();
    public string PlayitTunnelId { get; set; }
    public string PlayitAddress { get; set; }
    public DateTime? LastStarted { get; set; }
    public string InstallState { get; set; } = "ready";  // installing | ready | failed
    public string InstallError { get; set; }
    public int AutoBackupHours { get; set; }
    public int KeepBackups { get; set; } = 5;
    public DateTime? LastBackup { get; set; }
}

/// <summary>A port opened on the router for a plugin (same number outside and inside).</summary>
public sealed class ForwardedPort
{
    public int Port { get; set; }
    public string Protocol { get; set; } = "TCP";   // TCP | UDP
    public bool Same(ForwardedPort o) => o != null && o.Port == Port && string.Equals(o.Protocol, Protocol, StringComparison.OrdinalIgnoreCase);
}

public sealed class CreateServerRequest
{
    public string Name { get; set; }
    public string Type { get; set; }
    public string McVersion { get; set; }
    public string LoaderVersion { get; set; }
    public int MemoryMb { get; set; } = 2048;
    public int Port { get; set; }
    public string Gamemode { get; set; } = "survival";
    public string Difficulty { get; set; } = "easy";
    public string Seed { get; set; } = "";
    public string LevelType { get; set; } = "normal";
    public string Motd { get; set; }
    public int MaxPlayers { get; set; } = 20;
    public bool OnlineMode { get; set; } = true;
    public bool Pvp { get; set; } = true;
    public bool Hardcore { get; set; }
    public bool Whitelist { get; set; }
    public bool CommandBlocks { get; set; } = true;
    public bool AcceptEula { get; set; }
    public string Icon { get; set; } = "grass";
    public string Color { get; set; } = "#5ec44a";
    public string NetworkMode { get; set; } = "local";
    public bool StartAfter { get; set; }
}
