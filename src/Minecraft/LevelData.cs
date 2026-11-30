using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McHost.Nbt;

namespace McHost;

/// <summary>World info (level.dat) and game rules - live through commands or in level.dat when stopped.</summary>
public static class LevelData
{
    // Game rules renamed to registry ids in 1.21.11 / 26.x (keepInventory -> keep_inventory)
    static readonly (string id, string type)[] Modern =
    {
        ("advance_time","bool"),("advance_weather","bool"),("allow_entering_nether_using_portals","bool"),("block_drops","bool"),
        ("block_explosion_drop_decay","bool"),("command_block_output","bool"),("command_blocks_work","bool"),("drowning_damage","bool"),
        ("elytra_movement_check","bool"),("ender_pearls_vanish_on_death","bool"),("entity_drops","bool"),("fall_damage","bool"),
        ("fire_damage","bool"),("fire_spread_radius_around_player","int"),("forgive_dead_players","bool"),("freeze_damage","bool"),
        ("global_sound_events","bool"),("immediate_respawn","bool"),("keep_inventory","bool"),("lava_source_conversion","bool"),
        ("limited_crafting","bool"),("locator_bar","bool"),("log_admin_commands","bool"),("max_block_modifications","int"),
        ("max_command_forks","int"),("max_command_sequence_length","int"),("max_entity_cramming","int"),("max_minecart_speed","int"),
        ("max_snow_accumulation_height","int"),("mob_drops","bool"),("mob_explosion_drop_decay","bool"),("mob_griefing","bool"),
        ("natural_health_regeneration","bool"),("player_movement_check","bool"),("players_nether_portal_creative_delay","int"),
        ("players_nether_portal_default_delay","int"),("players_sleeping_percentage","int"),("projectiles_can_break_blocks","bool"),
        ("pvp","bool"),("raids","bool"),("random_tick_speed","int"),("reduced_debug_info","bool"),("respawn_radius","int"),
        ("send_command_feedback","bool"),("show_advancement_messages","bool"),("show_death_messages","bool"),("spawn_mobs","bool"),
        ("spawn_monsters","bool"),("spawn_patrols","bool"),("spawn_phantoms","bool"),("spawn_wandering_traders","bool"),
        ("spawn_wardens","bool"),("spawner_blocks_work","bool"),("spectators_generate_chunks","bool"),("spread_vines","bool"),
        ("tnt_explodes","bool"),("tnt_explosion_drop_decay","bool"),("universal_anger","bool"),("water_source_conversion","bool"),
    };

    static readonly (string id, string type)[] Legacy =
    {
        ("announceAdvancements","bool"),("blockExplosionDropDecay","bool"),("commandBlockOutput","bool"),("commandModificationBlockLimit","int"),
        ("disableElytraMovementCheck","bool"),("disablePlayerMovementCheck","bool"),("disableRaids","bool"),("doDaylightCycle","bool"),
        ("doEntityDrops","bool"),("doFireTick","bool"),("doImmediateRespawn","bool"),("doInsomnia","bool"),("doLimitedCrafting","bool"),
        ("doMobLoot","bool"),("doMobSpawning","bool"),("doPatrolSpawning","bool"),("doTileDrops","bool"),("doTraderSpawning","bool"),
        ("doVinesSpread","bool"),("doWardenSpawning","bool"),("doWeatherCycle","bool"),("drowningDamage","bool"),
        ("enderPearlsVanishOnDeath","bool"),("fallDamage","bool"),("fireDamage","bool"),("forgiveDeadPlayers","bool"),("freezeDamage","bool"),
        ("globalSoundEvents","bool"),("keepInventory","bool"),("lavaSourceConversion","bool"),("logAdminCommands","bool"),
        ("maxCommandChainLength","int"),("maxCommandForkCount","int"),("maxEntityCramming","int"),("mobExplosionDropDecay","bool"),
        ("mobGriefing","bool"),("naturalRegeneration","bool"),("playersNetherPortalCreativeDelay","int"),("playersNetherPortalDefaultDelay","int"),
        ("playersSleepingPercentage","int"),("projectilesCanBreakBlocks","bool"),("randomTickSpeed","int"),("reducedDebugInfo","bool"),
        ("sendCommandFeedback","bool"),("showDeathMessages","bool"),("snowAccumulationHeight","int"),("spawnChunkRadius","int"),
        ("spawnRadius","int"),("spectatorsGenerateChunks","bool"),("tntExplodes","bool"),("tntExplosionDropDecay","bool"),
        ("universalAnger","bool"),("waterSourceConversion","bool"),("allowFireTicksAwayFromPlayer","bool"),("minecartMaxSpeed","int"),
        ("locatorBar","bool"),("allowEnteringNetherUsingPortals","bool"),("spawnMonsters","bool"),("spawnerBlocksEnabled","bool"),
        ("commandBlocksEnabled","bool"),("pvp","bool"),
    };

    static string LevelDat(ServerInstance s) => Path.Combine(s.WorldPath, "level.dat");

    static CompoundTag ReadData(ServerInstance s, out CompoundTag root)
    {
        root = null;
        string f = LevelDat(s);
        if (!File.Exists(f)) return null;
        root = NbtIO.ReadFile(f);
        return root.Compound("Data");
    }

    public static (int x, int y, int z, string dimension)? GetSpawn(ServerInstance s)
    {
        try
        {
            var d = ReadData(s, out _);
            if (d == null) return null;
            if (d.Has("SpawnX")) return (d.Int("SpawnX"), d.Int("SpawnY"), d.Int("SpawnZ"), "minecraft:overworld");
            var sp = d.Compound("spawn");
            if (sp?["pos"] is IntArrayTag p && p.V.Length >= 3) return (p.V[0], p.V[1], p.V[2], sp.Str("dimension") ?? "minecraft:overworld");
        }
        catch { }
        return null;
    }

    /// <summary>26.x keeps world state in separate files: world/data/minecraft/&lt;name&gt;.dat (root.data).</summary>
    static string DataFile(ServerInstance s, string name) => Path.Combine(s.WorldPath, "data", "minecraft", name + ".dat");

    static CompoundTag ReadDataFile(ServerInstance s, string name, out CompoundTag root)
    {
        root = null;
        string f = DataFile(s, name);
        if (!File.Exists(f)) return null;
        try { root = NbtIO.ReadFile(f); return root.Compound("data"); }
        catch { return null; }
    }

    public static object WorldInfo(ServerInstance s)
    {
        var d = ReadData(s, out _);
        if (d == null) return new { exists = false };
        long seed = 0;
        var wgs = d.Compound("WorldGenSettings");
        if (wgs?["seed"] is LongTag lt) seed = lt.V;
        else if (d["RandomSeed"] is LongTag rs) seed = rs.V;
        else if (ReadDataFile(s, "world_gen_settings", out _)?["seed"] is LongTag ns) seed = ns.V;

        long dayTime = (long)(d.Num("DayTime") ?? -1);
        if (dayTime < 0) dayTime = (long)(ReadDataFile(s, "world_clocks", out _)?.Compound("minecraft:overworld")?.Num("total_ticks") ?? 0);
        bool raining = d.Int("raining") == 1, thundering = d.Int("thundering") == 1;
        if (!d.Has("raining") && ReadDataFile(s, "weather", out _) is CompoundTag w)
        {
            raining = w.Int("raining") == 1;
            thundering = w.Int("thundering") == 1;
        }
        bool hardcore = d.Int("hardcore") == 1 || d.Compound("difficulty_settings")?.Int("hardcore") == 1;
        var spawn = GetSpawn(s);
        return new
        {
            exists = true,
            name = d.Str("LevelName"),
            version = d.Compound("Version")?.Str("Name"),
            seed = seed.ToString(CultureInfo.InvariantCulture),
            dayTime,
            time = (long)(d.Num("Time") ?? 0),
            raining,
            thundering,
            hardcore,
            spawn = spawn == null ? null : new { spawn.Value.x, spawn.Value.y, spawn.Value.z },
            lastPlayed = d["LastPlayed"] is LongTag lp ? DateTimeOffset.FromUnixTimeMilliseconds(lp.V).LocalDateTime : (DateTime?)null,
        };
    }

    static bool UseModern(ServerInstance s, CompoundTag data)
    {
        if (data?.Compound("game_rules") != null) return true;
        if (data?.Compound("GameRules") != null) return false;
        return Util.McAtLeast(s.Config.McVersion, "1.21.11");
    }

    static readonly Regex QueryRe = new(@"currently set to:?\s*(\S+)", RegexOptions.Compiled);

    public static async Task<object> GetRulesAsync(ServerInstance s)
    {
        if (s.IsRunning && s.RconReady)
        {
            // probe which naming the server uses
            string probe = Util.StripMcColors(await s.RunCommandAsync("gamerule keep_inventory", echo: false) ?? "");
            bool modern = QueryRe.IsMatch(probe);
            var list = modern ? Modern : Legacy;
            var rules = new List<object>();
            foreach (var (id, type) in list)
            {
                string r = Util.StripMcColors(await s.RunCommandAsync("gamerule " + id, echo: false) ?? "");
                var m = QueryRe.Match(r);
                if (!m.Success) continue;
                rules.Add(new { id, type, value = m.Groups[1].Value.TrimEnd('.') });
            }
            return new { source = "live", modern, rules };
        }
        var data = ReadData(s, out _);
        var grFile = ReadDataFile(s, "game_rules", out _);          // 26.x
        bool mod = grFile != null || UseModern(s, data);
        var catalog = mod ? Modern : Legacy;
        var gr = grFile ?? data?.Compound(mod ? "game_rules" : "GameRules");
        if (gr == null)
            return new { source = data == null ? "none" : "file", modern = mod, rules = catalog.Select(c => new { c.id, c.type, value = (string)null }).ToList() };
        var res = new List<object>();
        foreach (var kv in gr.Entries)
        {
            string id = kv.Key.StartsWith("minecraft:") ? kv.Key[10..] : kv.Key;
            var known = catalog.FirstOrDefault(c => c.id == id);
            string type = known.id != null ? known.type
                : kv.Value is ByteTag || kv.Value is StringTag { V: "true" or "false" } ? "bool" : "int";
            string val = kv.Value switch
            {
                StringTag st => st.V,
                Tag t when t.Number is double n => type == "bool" ? (n != 0 ? "true" : "false") : ((long)n).ToString(CultureInfo.InvariantCulture),
                _ => kv.Value.ToString(),
            };
            res.Add(new { id, type, value = val });
        }
        return new { source = "file", modern = mod, rules = res };
    }

    public static async Task<string> SetRuleAsync(ServerInstance s, string id, string value)
    {
        if (!Regex.IsMatch(id ?? "", @"^[A-Za-z_:]{2,64}$")) throw new UserException("Invalid game rule.");
        if (!Regex.IsMatch(value ?? "", @"^(true|false|-?\d{1,9})$")) throw new UserException("Invalid value.");
        if (s.IsRunning)
            return await s.RunCommandAsync($"gamerule {id} {value}");
        bool isBoolValue = value is "true" or "false";
        var grFile = ReadDataFile(s, "game_rules", out var grRoot);   // 26.x
        if (grFile != null)
        {
            string ruleKey = grFile.Keys.FirstOrDefault(k => k == id || k == "minecraft:" + id) ?? "minecraft:" + id;
            grFile[ruleKey] = isBoolValue ? new ByteTag((sbyte)(value == "true" ? 1 : 0)) : new IntTag(int.Parse(value, CultureInfo.InvariantCulture));
            NbtIO.WriteFile(DataFile(s, "game_rules"), grRoot);
            return "Saved";
        }
        var data = ReadData(s, out var root) ?? throw new UserException("Start the server once to create the world first.");
        bool modern = UseModern(s, data);
        string key = modern ? "game_rules" : "GameRules";
        var gr = data.Compound(key);
        if (gr == null) { gr = new CompoundTag(); data[key] = gr; }
        string existingKey = gr.Keys.FirstOrDefault(k => k == id || k == "minecraft:" + id) ?? (modern ? "minecraft:" + id : id);
        var old = gr[existingKey];
        Tag nv;
        if (old is StringTag || (old == null && !modern)) nv = new StringTag(value);
        else if (isBoolValue) nv = new ByteTag((sbyte)(value == "true" ? 1 : 0));
        else nv = new IntTag(int.Parse(value, CultureInfo.InvariantCulture));
        gr[existingKey] = nv;
        string f = LevelDat(s);
        File.Copy(f, f + "_old", true);
        NbtIO.WriteFile(f, root);
        return "Saved";
    }

    /// <summary>World folders that belong to a server (Bukkit-style servers keep the nether/end separately).</summary>
    public static List<string> WorldFolders(ServerInstance s)
    {
        var list = new List<string>();
        string main = s.LevelName;
        foreach (var name in new[] { main, main + "_nether", main + "_the_end" })
        {
            var p = Path.Combine(s.Folder, name);
            if (Directory.Exists(p)) list.Add(p);
        }
        return list;
    }

    public static object Worlds(ServerInstance s)
    {
        var info = WorldInfo(s);
        var folders = WorldFolders(s).Select(f => new { name = Path.GetFileName(f), size = Util.DirSize(f) }).ToList();
        var others = Directory.Exists(s.Folder)
            ? Directory.GetDirectories(s.Folder)
                .Where(d => File.Exists(Path.Combine(d, "level.dat")) && !folders.Any(f => f.name == Path.GetFileName(d)))
                .Select(d => Path.GetFileName(d)).ToList()
            : new List<string>();
        return new { levelName = s.LevelName, info, folders, otherWorlds = others };
    }
}
