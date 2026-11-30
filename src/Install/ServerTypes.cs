namespace McHost;

public sealed record ServerType(string Id, string Name, string Kind, string Addons, string Tagline, string Description, string Color, bool Advanced = false);

public static class ServerTypes
{
    public static readonly ServerType[] All =
    {
        new("vanilla", "Vanilla", "vanilla", "datapacks", "Pure Minecraft",
            "The official server from Mojang. No plugins or mods - just Minecraft the way it was made. Supports datapacks.", "#5ec44a"),
        new("paper", "Paper", "plugins", "plugins", "Fast + plugins",
            "The most popular server software. Much faster than Vanilla and runs Bukkit, Spigot and Paper plugins.", "#e9eef7"),
        new("purpur", "Purpur", "plugins", "plugins", "Paper with extras",
            "Built on top of Paper with hundreds of extra gameplay options. Runs every Paper/Spigot plugin.", "#b57cff"),
        new("fabric", "Fabric", "mods", "mods", "Light & quick mods",
            "A lightweight mod loader. Great for performance mods and gets new Minecraft versions fast.", "#d9c9a3"),
        new("forge", "Forge", "mods", "mods", "Classic modpacks",
            "The classic mod loader. Most older and many big modpacks use Forge.", "#7f9cc9"),
        new("neoforge", "NeoForge", "mods", "mods", "Modern modpacks",
            "The modern successor of Forge used by most new modpacks.", "#f0913c"),
        new("folia", "Folia", "plugins", "plugins", "Paper for huge servers",
            "Experimental multi-threaded Paper for very big servers. Most plugins are NOT compatible.", "#7fd36b", true),
    };

    public static ServerType Get(string id) => All.FirstOrDefault(t => t.Id == id);

    public static string AddonsFolder(string type) => Get(type)?.Addons switch
    {
        "plugins" => "plugins",
        "mods" => "mods",
        _ => null,
    };
}
