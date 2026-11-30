using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McHost.Nbt;

namespace McHost;

/// <summary>Reads and changes player data: live through RCON commands, or straight in the save files when the server is off.</summary>
public static class PlayerService
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ files & lists

    public static string PlayerDataDir(ServerInstance s)
    {
        string world = s.WorldPath;
        string modern = Path.Combine(world, "players", "data");      // 26.x+
        if (Directory.Exists(modern)) return modern;
        string legacy = Path.Combine(world, "playerdata");
        if (Directory.Exists(legacy)) return legacy;
        return Util.McAtLeast(s.Config.McVersion, "26.1") ? modern : legacy;
    }

    static string StatsDir(ServerInstance s)
    {
        string modern = Path.Combine(s.WorldPath, "players", "stats");
        return Directory.Exists(modern) ? modern : Path.Combine(s.WorldPath, "stats");
    }

    static string AdvDir(ServerInstance s)
    {
        string modern = Path.Combine(s.WorldPath, "players", "advancements");
        return Directory.Exists(modern) ? modern : Path.Combine(s.WorldPath, "advancements");
    }

    static Dictionary<string, string> ReadNameCache(ServerInstance s)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // uuid -> name
        foreach (var file in new[] { "usercache.json", "ops.json", "whitelist.json", "banned-players.json" })
        {
            try
            {
                var p = Path.Combine(s.Folder, file);
                if (!File.Exists(p)) continue;
                foreach (var e in Json.Parse(File.ReadAllText(p)).AsArray())
                {
                    var uuid = e?.Str("uuid");
                    var name = e?.Str("name");
                    if (uuid != null && name != null && !d.ContainsKey(uuid)) d[uuid] = name;
                }
            }
            catch { }
        }
        foreach (var kv in s.KnownUuids) d[kv.Value] = kv.Key;
        return d;
    }

    static HashSet<string> ReadUuidSet(ServerInstance s, string file)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var p = Path.Combine(s.Folder, file);
            if (File.Exists(p))
                foreach (var e in Json.Parse(File.ReadAllText(p)).AsArray())
                {
                    if (e?.Str("uuid") is string u) set.Add(u);
                    if (e?.Str("name") is string n) set.Add("name:" + n);
                }
        }
        catch { }
        return set;
    }

    static bool InSet(HashSet<string> set, string uuid, string name) =>
        (uuid != null && set.Contains(uuid)) || (name != null && set.Contains("name:" + name));

    public static object List(ServerInstance s)
    {
        var names = ReadNameCache(s);
        var ops = ReadUuidSet(s, "ops.json");
        var wl = ReadUuidSet(s, "whitelist.json");
        var banned = ReadUuidSet(s, "banned-players.json");
        var result = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        string dir = PlayerDataDir(s);
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir, "*.dat"))
            {
                string uuid = Path.GetFileNameWithoutExtension(f);
                if (!Guid.TryParse(uuid, out _)) continue;
                names.TryGetValue(uuid, out var name);
                result[uuid] = new JsonObject
                {
                    ["uuid"] = uuid,
                    ["name"] = name ?? uuid[..8],
                    ["lastSeen"] = File.GetLastWriteTime(f),
                    ["online"] = false,
                };
            }
        }
        foreach (var op in s.Online.Values)
        {
            string uuid = op.Uuid ?? names.FirstOrDefault(kv => kv.Value.Equals(op.Name, StringComparison.OrdinalIgnoreCase)).Key;
            string key = uuid ?? "name:" + op.Name;
            if (!result.TryGetValue(key, out var o))
            {
                o = new JsonObject { ["uuid"] = uuid, ["name"] = op.Name };
                result[key] = o;
            }
            o["name"] = op.Name;
            o["online"] = true;
            o["since"] = op.Since;
            o["lastSeen"] = DateTime.Now;
        }
        foreach (var o in result.Values)
        {
            string uuid = o.Str("uuid"), name = o.Str("name");
            o["op"] = InSet(ops, uuid, name);
            o["whitelisted"] = InSet(wl, uuid, name);
            o["banned"] = InSet(banned, uuid, name);
        }
        var list = result.Values
            .OrderByDescending(o => o["online"]?.GetValue<bool>() == true)
            .ThenByDescending(o => o["lastSeen"]?.GetValue<DateTime>())
            .ToList();
        return new { players = list, rcon = s.RconReady, running = s.IsRunning, dataDir = dir };
    }

    // ------------------------------------------------------------------ details

    public static async Task<JsonObject> DetailsAsync(ServerInstance s, string uuid, string name)
    {
        var names = ReadNameCache(s);
        if (uuid != null && name == null) names.TryGetValue(uuid, out name);
        if (name != null && uuid == null)
        {
            uuid = s.Online.TryGetValue(name, out var op) ? op.Uuid : null;
            uuid ??= names.FirstOrDefault(kv => kv.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
        }
        bool online = name != null && s.Online.ContainsKey(name);
        CompoundTag nbt = null;
        string source = "none";
        string liveError = null;
        if (online && s.RconReady)
        {
            try
            {
                var res = await s.RunCommandAsync($"data get entity {name}", echo: false);
                int idx = res?.IndexOf("entity data: ", StringComparison.Ordinal) ?? -1;
                if (idx >= 0)
                {
                    nbt = Snbt.Parse(res[(idx + 13)..]) as CompoundTag;
                    source = "live";
                }
                else liveError = res;
            }
            catch (Exception ex) { liveError = ex.Message; }
        }
        string file = uuid != null ? Path.Combine(PlayerDataDir(s), uuid + ".dat") : null;
        if (nbt == null && file != null && File.Exists(file))
        {
            nbt = NbtIO.ReadFile(file);
            source = "file";
        }
        var o = new JsonObject
        {
            ["uuid"] = uuid,
            ["name"] = name ?? uuid,
            ["online"] = online,
            ["source"] = source,
            ["liveError"] = liveError,
            ["editable"] = !s.IsRunning && file != null && File.Exists(file),
            ["canCommand"] = online && s.IsRunning,
            ["mcVersion"] = s.Config.McVersion,
        };
        var ops = ReadUuidSet(s, "ops.json");
        o["op"] = InSet(ops, uuid, name);
        o["whitelisted"] = InSet(ReadUuidSet(s, "whitelist.json"), uuid, name);
        o["banned"] = InSet(ReadUuidSet(s, "banned-players.json"), uuid, name);
        if (nbt != null) Describe(nbt, o);
        if (uuid != null)
        {
            o["stats"] = ReadStats(s, uuid);
            o["advancements"] = ReadAdvancements(s, uuid);
        }
        if (file != null && File.Exists(file)) o["lastSaved"] = File.GetLastWriteTime(file);
        return o;
    }

    static void Describe(CompoundTag n, JsonObject o)
    {
        o["health"] = Round(n.Float("Health", 20));
        o["maxHealth"] = MaxHealth(n);
        o["absorption"] = Round(n.Float("AbsorptionAmount", 0));
        o["food"] = n.Int("foodLevel", 20);
        o["saturation"] = Round(n.Float("foodSaturationLevel", 5));
        o["xpLevel"] = n.Int("XpLevel", 0);
        o["xpProgress"] = Round(n.Float("XpP", 0));
        o["xpTotal"] = n.Int("XpTotal", 0);
        o["score"] = n.Int("Score", 0);
        o["air"] = n.Int("Air", 300);
        o["fire"] = n.Int("Fire", -20);
        o["onGround"] = n.Int("OnGround", 1) == 1;
        o["gamemode"] = n.Int("playerGameType", 0);
        o["selectedSlot"] = n.Int("SelectedItemSlot", 0);
        o["dataVersion"] = n.Int("DataVersion", 0);
        var pos = n.List("Pos");
        if (pos != null && pos.Count >= 3) o["pos"] = new JsonArray(Round(pos[0].Number ?? 0, 2), Round(pos[1].Number ?? 0, 2), Round(pos[2].Number ?? 0, 2));
        var rot = n.List("Rotation");
        if (rot != null && rot.Count >= 2) o["rotation"] = new JsonArray(Round(rot[0].Number ?? 0, 1), Round(rot[1].Number ?? 0, 1));
        o["dimension"] = n["Dimension"] switch
        {
            StringTag st => st.V,
            Tag t when t.Number is double d => d switch { -1 => "minecraft:the_nether", 1 => "minecraft:the_end", _ => "minecraft:overworld" },
            _ => "minecraft:overworld",
        };
        var ab = n.Compound("abilities");
        if (ab != null)
            o["abilities"] = new JsonObject
            {
                ["flying"] = ab.Int("flying") == 1,
                ["mayfly"] = ab.Int("mayfly") == 1,
                ["invulnerable"] = ab.Int("invulnerable") == 1,
                ["instabuild"] = ab.Int("instabuild") == 1,
                ["walkSpeed"] = Round(ab.Float("walkSpeed", 0.1f), 3),
                ["flySpeed"] = Round(ab.Float("flySpeed", 0.05f), 3),
            };

        // inventory
        var inv = new JsonArray();
        var equipment = new JsonObject();
        foreach (var it in (n.List("Inventory")?.Items ?? new List<Tag>()).OfType<CompoundTag>())
        {
            int slot = it.Int("Slot", -1);
            var item = DescribeItem(it);
            switch (slot)
            {
                case 100: equipment["feet"] = item; break;
                case 101: equipment["legs"] = item; break;
                case 102: equipment["chest"] = item; break;
                case 103: equipment["head"] = item; break;
                case -106: equipment["offhand"] = item; break;
                default: item["slot"] = slot; inv.Add(item); break;
            }
        }
        var eq = n.Compound("equipment");
        if (eq != null)
            foreach (var kv in eq.Entries)
                if (kv.Value is CompoundTag ct) equipment[kv.Key] = DescribeItem(ct);
        o["inventory"] = inv;
        o["equipment"] = equipment;
        var ender = new JsonArray();
        foreach (var it in (n.List("EnderItems")?.Items ?? new List<Tag>()).OfType<CompoundTag>())
        {
            var item = DescribeItem(it);
            item["slot"] = it.Int("Slot", 0);
            ender.Add(item);
        }
        o["enderChest"] = ender;

        // effects
        var effects = new JsonArray();
        var modern = n.List("active_effects");
        if (modern != null)
        {
            foreach (var e in modern.Items.OfType<CompoundTag>())
                effects.Add(new JsonObject
                {
                    ["id"] = e.Str("id"),
                    ["amplifier"] = e.Int("amplifier") + 1,
                    ["duration"] = e.Int("duration"),
                    ["ambient"] = e.Int("ambient") == 1,
                });
        }
        else
        {
            foreach (var e in (n.List("ActiveEffects")?.Items ?? new List<Tag>()).OfType<CompoundTag>())
                effects.Add(new JsonObject
                {
                    ["id"] = e.Str("Id") ?? LegacyEffect(e.Int("Id")),
                    ["amplifier"] = e.Int("Amplifier") + 1,
                    ["duration"] = e.Int("Duration"),
                    ["ambient"] = e.Int("Ambient") == 1,
                });
        }
        o["effects"] = effects;

        // spawn point
        var respawn = n.Compound("respawn");
        if (respawn != null)
        {
            var p = respawn["pos"];
            int[] xyz = p is IntArrayTag ia ? ia.V : (p as ListTag)?.Items.Select(x => (int)(x.Number ?? 0)).ToArray();
            if (xyz?.Length >= 3) o["spawn"] = new JsonObject { ["x"] = xyz[0], ["y"] = xyz[1], ["z"] = xyz[2], ["dimension"] = respawn.Str("dimension") ?? "minecraft:overworld" };
        }
        else if (n.Has("SpawnX"))
        {
            o["spawn"] = new JsonObject { ["x"] = n.Int("SpawnX"), ["y"] = n.Int("SpawnY"), ["z"] = n.Int("SpawnZ"), ["dimension"] = n.Str("SpawnDimension") ?? "minecraft:overworld" };
        }
        var death = n.Compound("LastDeathLocation");
        if (death?["pos"] is IntArrayTag dp && dp.V.Length >= 3)
            o["lastDeath"] = new JsonObject { ["x"] = dp.V[0], ["y"] = dp.V[1], ["z"] = dp.V[2], ["dimension"] = death.Str("dimension") };
    }

    static double MaxHealth(CompoundTag n)
    {
        var list = n.List("attributes") ?? n.List("Attributes");
        if (list != null)
        {
            foreach (var a in list.Items.OfType<CompoundTag>())
            {
                string id = a.Str("id") ?? a.Str("Name") ?? "";
                if (id.EndsWith("max_health")) return Round((float)(a.Num("base") ?? a.Num("Base") ?? 20));
            }
        }
        return 20;
    }

    static string LegacyEffect(int id) => id switch
    {
        1 => "minecraft:speed", 2 => "minecraft:slowness", 3 => "minecraft:haste", 4 => "minecraft:mining_fatigue", 5 => "minecraft:strength",
        6 => "minecraft:instant_health", 7 => "minecraft:instant_damage", 8 => "minecraft:jump_boost", 9 => "minecraft:nausea", 10 => "minecraft:regeneration",
        11 => "minecraft:resistance", 12 => "minecraft:fire_resistance", 13 => "minecraft:water_breathing", 14 => "minecraft:invisibility", 15 => "minecraft:blindness",
        16 => "minecraft:night_vision", 17 => "minecraft:hunger", 18 => "minecraft:weakness", 19 => "minecraft:poison", 20 => "minecraft:wither",
        21 => "minecraft:health_boost", 22 => "minecraft:absorption", 23 => "minecraft:saturation", 24 => "minecraft:glowing", 25 => "minecraft:levitation",
        26 => "minecraft:luck", 27 => "minecraft:unluck", 28 => "minecraft:slow_falling", 29 => "minecraft:conduit_power", 30 => "minecraft:dolphins_grace",
        31 => "minecraft:bad_omen", 32 => "minecraft:hero_of_the_village", 33 => "minecraft:darkness", _ => "effect_" + id,
    };

    public static JsonObject DescribeItem(CompoundTag it)
    {
        var o = new JsonObject
        {
            ["id"] = it.Str("id") ?? "minecraft:air",
            ["count"] = (int)(it.Num("count") ?? it.Num("Count") ?? 1),
        };
        var comps = it.Compound("components");
        var tag = it.Compound("tag");
        string name = null;
        var enchants = new JsonArray();
        int? damage = null;
        if (comps != null)
        {
            name = TextOf(comps["minecraft:custom_name"]) ?? TextOf(comps["minecraft:item_name"]);
            damage = comps.Num("minecraft:damage") is double d ? (int)d : null;
            foreach (var key in new[] { "minecraft:enchantments", "minecraft:stored_enchantments" })
            {
                var ench = comps.Compound(key);
                var levels = ench?.Compound("levels") ?? ench;
                if (levels == null) continue;
                foreach (var kv in levels.Entries)
                    if (kv.Value.Number is double lv) enchants.Add(new JsonObject { ["id"] = kv.Key, ["level"] = (int)lv });
            }
            if (comps.Has("minecraft:container") || comps.Has("minecraft:bundle_contents")) o["hasContents"] = true;
            o["components"] = comps.ToString().Length < 4000 ? comps.ToString() : null;
        }
        if (tag != null)
        {
            name ??= TextOf(tag.Compound("display")?["Name"]);
            damage ??= tag.Num("Damage") is double d2 ? (int)d2 : null;
            foreach (var key in new[] { "Enchantments", "StoredEnchantments", "ench" })
            {
                foreach (var e in (tag.List(key)?.Items ?? new List<Tag>()).OfType<CompoundTag>())
                    enchants.Add(new JsonObject { ["id"] = e.Str("id") ?? e["id"]?.ToString(), ["level"] = e.Int("lvl", 1) });
            }
            o["tag"] = tag.ToString().Length < 4000 ? tag.ToString() : null;
        }
        if (name != null) o["customName"] = name;
        if (enchants.Count > 0) o["enchantments"] = enchants;
        if (damage != null) o["damage"] = damage;
        return o;
    }

    /// <summary>Gets plain text from a text component stored as JSON string or as NBT.</summary>
    static string TextOf(Tag t)
    {
        switch (t)
        {
            case null: return null;
            case StringTag st:
                string v = st.V;
                if (v.StartsWith("{") || v.StartsWith("[") || v.StartsWith("\""))
                {
                    try { return FlattenJsonText(Json.Parse(v)); } catch { }
                }
                return v;
            case CompoundTag c:
                return (c.Str("text") ?? c.Str("translate") ?? "") + string.Concat((c.List("extra")?.Items ?? new List<Tag>()).Select(TextOf));
            case ListTag l:
                return string.Concat(l.Items.Select(TextOf));
        }
        return null;
    }

    static string FlattenJsonText(JsonNode n)
    {
        if (n == null) return "";
        if (n is JsonValue) return n.ToString();
        if (n is JsonArray a) return string.Concat(a.Select(FlattenJsonText));
        var text = n.Str("text") ?? n.Str("translate") ?? "";
        if (n["extra"] is JsonArray ex) text += string.Concat(ex.Select(FlattenJsonText));
        return text;
    }

    static double Round(double v, int digits = 1) => Math.Round(v, digits);

    // ------------------------------------------------------------------ stats

    public static JsonObject ReadStats(ServerInstance s, string uuid)
    {
        var file = Path.Combine(StatsDir(s), uuid + ".json");
        if (!File.Exists(file)) return null;
        try
        {
            var root = Json.Parse(File.ReadAllText(file));
            var stats = root["stats"] as JsonObject;
            var res = new JsonObject { ["updated"] = File.GetLastWriteTime(file) };
            if (stats == null)
            {
                // very old flat format "stat.walkOneCm": 123
                var flat = new JsonObject();
                foreach (var kv in root.AsObject()) if (kv.Value is JsonValue) flat[kv.Key] = kv.Value.DeepClone();
                res["legacy"] = flat;
                return res;
            }
            var custom = stats["minecraft:custom"] as JsonObject ?? new JsonObject();
            long C(params string[] keys) => keys.Sum(k => (long)(custom[k]?.GetValue<double>() ?? 0));
            long Sum(string cat) => (stats[cat] as JsonObject)?.Sum(kv => (long)(kv.Value?.GetValue<double>() ?? 0)) ?? 0;
            res["summary"] = new JsonObject
            {
                ["playTime"] = C("minecraft:play_time", "minecraft:play_one_minute"),
                ["deaths"] = C("minecraft:deaths"),
                ["mobKills"] = C("minecraft:mob_kills"),
                ["playerKills"] = C("minecraft:player_kills"),
                ["damageDealt"] = C("minecraft:damage_dealt"),
                ["damageTaken"] = C("minecraft:damage_taken"),
                ["jumps"] = C("minecraft:jump"),
                ["distanceCm"] = custom.Where(kv => kv.Key.EndsWith("_one_cm")).Sum(kv => (long)(kv.Value?.GetValue<double>() ?? 0)),
                ["walkCm"] = C("minecraft:walk_one_cm", "minecraft:sprint_one_cm", "minecraft:crouch_one_cm"),
                ["swimCm"] = C("minecraft:swim_one_cm", "minecraft:walk_under_water_one_cm", "minecraft:walk_on_water_one_cm"),
                ["flyCm"] = C("minecraft:fly_one_cm", "minecraft:aviate_one_cm"),
                ["blocksMined"] = Sum("minecraft:mined"),
                ["itemsCrafted"] = Sum("minecraft:crafted"),
                ["itemsUsed"] = Sum("minecraft:used"),
                ["itemsBroken"] = Sum("minecraft:broken"),
                ["itemsPickedUp"] = Sum("minecraft:picked_up"),
                ["timeSinceDeath"] = C("minecraft:time_since_death"),
                ["sleptInBed"] = C("minecraft:sleep_in_bed"),
                ["fishCaught"] = C("minecraft:fish_caught"),
                ["animalsBred"] = C("minecraft:animals_bred"),
                ["villagerTrades"] = C("minecraft:traded_with_villager"),
                ["enchanted"] = C("minecraft:enchant_item"),
                ["chestsOpened"] = C("minecraft:open_chest"),
                ["leaveGame"] = C("minecraft:leave_game"),
                ["raidsWon"] = C("minecraft:raid_win"),
                ["bellRings"] = C("minecraft:bell_ring"),
                ["cakeSlices"] = C("minecraft:eat_cake_slice"),
            };
            var cats = new JsonObject();
            foreach (var kv in stats)
            {
                if (kv.Value is not JsonObject cat) continue;
                var arr = new JsonArray();
                foreach (var e in cat.OrderByDescending(e => e.Value?.GetValue<double>() ?? 0))
                    arr.Add(new JsonArray(e.Key, (long)(e.Value?.GetValue<double>() ?? 0)));
                cats[kv.Key] = arr;
            }
            res["categories"] = cats;
            return res;
        }
        catch (Exception ex)
        {
            return new JsonObject { ["error"] = ex.Message };
        }
    }

    static JsonObject ReadAdvancements(ServerInstance s, string uuid)
    {
        var file = Path.Combine(AdvDir(s), uuid + ".json");
        if (!File.Exists(file)) return null;
        try
        {
            var root = Json.Parse(File.ReadAllText(file)).AsObject();
            int done = 0, total = 0;
            var recent = new List<(string id, DateTime when)>();
            foreach (var kv in root)
            {
                if (kv.Key == "DataVersion" || kv.Key.Contains(":recipes/")) continue;
                total++;
                if (kv.Value?["done"]?.GetValue<bool>() == true)
                {
                    done++;
                    DateTime last = DateTime.MinValue;
                    if (kv.Value["criteria"] is JsonObject crit)
                        foreach (var c in crit)
                            if (DateTime.TryParse(c.Value?.ToString()?.Replace(" +", "+"), Inv, DateTimeStyles.AssumeLocal, out var t) && t > last) last = t;
                    recent.Add((kv.Key, last));
                }
            }
            return new JsonObject
            {
                ["done"] = done,
                ["inProgress"] = total - done,
                ["recent"] = new JsonArray(recent.OrderByDescending(r => r.when).Take(12).Select(r => (JsonNode)new JsonObject { ["id"] = r.id, ["when"] = r.when == DateTime.MinValue ? null : r.when }).ToArray()),
            };
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ live actions (server running)

    static readonly Regex SafeName = new(@"^[A-Za-z0-9_.]{1,20}$", RegexOptions.Compiled);
    static readonly Regex SafeId = new(@"^[a-z0-9_.\-:/]{1,100}$", RegexOptions.Compiled);

    public static async Task<string> ActionAsync(ServerInstance s, string name, JsonObject a)
    {
        if (name == null || !SafeName.IsMatch(name)) throw new UserException("Invalid player name.");
        string action = a.Str("action") ?? "";
        string P(string k) => a[k]?.ToString();
        double D(string k, double def = 0) => double.TryParse(P(k), NumberStyles.Float, Inv, out var v) ? v : def;
        int I(string k, int def = 0) => int.TryParse(P(k), out var v) ? v : (int)D(k, def);
        string Id(string k)
        {
            string id = (P(k) ?? "").Trim().ToLowerInvariant();
            if (!id.Contains(':')) id = "minecraft:" + id;
            if (!SafeId.IsMatch(id)) throw new UserException("Invalid id: " + id);
            return id;
        }
        string F(double v) => v.ToString("0.###", Inv);
        bool legacyAttr = !Util.McAtLeast(s.Config.McVersion, "1.21.2");
        string maxHealthAttr = legacyAttr ? "minecraft:generic.max_health" : "minecraft:max_health";
        if (!s.IsRunning) throw new UserException("Start the server to do this (or edit the saved data while it is stopped).");

        async Task<string> Run(params string[] cmds)
        {
            string last = null;
            foreach (var c in cmds) last = await s.RunCommandAsync(c);
            return last;
        }

        switch (action)
        {
            case "heal": return await Run($"effect give {name} minecraft:instant_health 1 10 true", $"effect give {name} minecraft:regeneration 3 4 true");
            case "feed": return await Run($"effect give {name} minecraft:saturation 1 20 true");
            case "starve": return await Run($"effect give {name} minecraft:hunger 4 120 true");
            case "kill": return await Run($"kill {name}");
            case "setHealth":
            {
                double target = Math.Clamp(D("value", 20), 0.5, 1024);
                // Temporarily cap max health to the target, heal to it, then restore - lands exactly on the value.
                string baseRes = await s.RunCommandAsync($"attribute {name} {maxHealthAttr} base get", echo: false) ?? "";
                var m = Regex.Match(baseRes, @"is\s+(-?[\d.]+)");
                double baseMax = m.Success ? double.Parse(m.Groups[1].Value, Inv) : 20;
                await Run($"attribute {name} {maxHealthAttr} base set {F(target)}");
                await Task.Delay(120);
                await Run($"effect give {name} minecraft:instant_health 1 10 true");
                await Task.Delay(120);
                return await Run($"attribute {name} {maxHealthAttr} base set {F(baseMax)}");
            }
            case "setMaxHealth": return await Run($"attribute {name} {maxHealthAttr} base set {F(Math.Clamp(D("value", 20), 1, 1024))}");
            case "setXpLevel": return await Run($"xp set {name} {Math.Max(0, I("value"))} levels", $"xp set {name} 0 points");
            case "addXp": return await Run($"xp add {name} {I("value")} {(P("unit") == "points" ? "points" : "levels")}");
            case "gamemode":
            {
                string gm = P("value") switch { "1" or "creative" => "creative", "2" or "adventure" => "adventure", "3" or "spectator" => "spectator", _ => "survival" };
                return await Run($"gamemode {gm} {name}");
            }
            case "tp":
            {
                string dim = P("dimension");
                string tp = $"tp {name} {F(D("x"))} {F(D("y"))} {F(D("z"))}";
                if (!string.IsNullOrEmpty(dim)) return await Run($"execute in {Id("dimension")} run {tp}");
                return await Run(tp);
            }
            case "tpTo":
            {
                string target = P("target");
                if (target == null || !SafeName.IsMatch(target)) throw new UserException("Pick a player to teleport to.");
                return await Run($"tp {name} {target}");
            }
            case "tpHere":
            {
                string target = P("target");
                if (target == null || !SafeName.IsMatch(target)) throw new UserException("Pick a player.");
                return await Run($"tp {target} {name}");
            }
            case "tpSpawn":
            {
                var sp = LevelData.GetSpawn(s) ?? throw new UserException("Could not find the world spawn yet.");
                return await Run($"execute in {sp.dimension} run tp {name} {sp.x} {sp.y + 1} {sp.z}");
            }
            case "give":
            {
                int count = Math.Clamp(I("count", 1), 1, 6400);
                return await Run($"give {name} {Id("item")} {count}");
            }
            case "clear": return await Run($"clear {name}");
            case "clearItem": return await Run($"clear {name} {Id("item")}");
            case "setSlot":
            {
                string slot = SlotName(P("slot"));
                string item = P("item") is { Length: > 0 } ? Id("item") : "minecraft:air";
                int count = Math.Clamp(I("count", 1), 1, 99);
                string cmd = Util.McAtLeast(s.Config.McVersion, "1.17")
                    ? $"item replace entity {name} {slot} with {item} {count}"
                    : $"replaceitem entity {name} {slot} {item} {count}";
                return await Run(cmd);
            }
            case "effect":
            {
                int secs = Math.Clamp(I("seconds", 30), 1, 1000000);
                int amp = Math.Clamp(I("level", 1) - 1, 0, 255);
                return await Run($"effect give {name} {Id("effect")} {secs} {amp} {(a["hide"]?.GetValue<bool>() == true ? "true" : "false")}");
            }
            case "clearEffects": return await Run($"effect clear {name}");
            case "kick": return await Run($"kick {name} {Clean(P("reason") ?? "Kicked by an admin")}");
            case "ban": return await Run($"ban {name} {Clean(P("reason") ?? "Banned by an admin")}");
            case "pardon": return await Run($"pardon {name}");
            case "op": return await Run($"op {name}");
            case "deop": return await Run($"deop {name}");
            case "whitelistAdd": return await Run($"whitelist add {name}");
            case "whitelistRemove": return await Run($"whitelist remove {name}");
            case "message": return await Run($"tell {name} {Clean(P("text") ?? "")}");
            case "smite": return await Run($"execute at {name} run summon minecraft:lightning_bolt ~ ~ ~");
            case "launch": return await Run($"effect give {name} minecraft:levitation 1 40 true", $"effect give {name} minecraft:slow_falling 12 0 true");
            case "glow": return await Run($"effect give {name} minecraft:glowing 30 0 true");
            case "speed": return await Run($"effect give {name} minecraft:speed 60 2 true");
            case "fly": return await Run($"effect give {name} minecraft:jump_boost 30 5 true", $"effect give {name} minecraft:slow_falling 30 0 true");
            case "fireworks": return await Run($"execute at {name} run summon minecraft:firework_rocket ~ ~1 ~");
            case "cake": return await Run($"give {name} minecraft:cake 1");
            case "starterKit":
                return await Run($"give {name} minecraft:stone_sword 1", $"give {name} minecraft:stone_pickaxe 1", $"give {name} minecraft:stone_axe 1",
                    $"give {name} minecraft:bread 16", $"give {name} minecraft:torch 32", $"give {name} minecraft:oak_log 16");
            case "save": return await Run("save-all");
            default: throw new UserException("Unknown action: " + action);
        }
    }

    static string Clean(string s) => Regex.Replace(s ?? "", @"[\r\n]", " ").Trim();

    /// <summary>UI slot ids -> command slot names.</summary>
    static string SlotName(string slot)
    {
        return slot switch
        {
            "head" => "armor.head",
            "chest" => "armor.chest",
            "legs" => "armor.legs",
            "feet" => "armor.feet",
            "offhand" => "weapon.offhand",
            _ when slot != null && slot.StartsWith("ender.") && int.TryParse(slot[6..], out var e) => $"enderchest.{e}",
            _ when int.TryParse(slot, out var n) && n >= 0 && n < 36 => $"container.{n}",
            _ => throw new UserException("Unknown slot."),
        };
    }

    // ------------------------------------------------------------------ offline editing (server stopped)

    public static object EditOffline(ServerInstance s, string uuid, JsonObject changes)
    {
        if (s.IsRunning) throw new UserException("Stop the server before editing saved player data (or use the live controls).");
        if (uuid == null || !Guid.TryParse(uuid, out _)) throw new UserException("Unknown player.");
        string file = Path.Combine(PlayerDataDir(s), uuid + ".dat");
        if (!File.Exists(file)) throw new UserException("This player has no saved data yet.");
        var n = NbtIO.ReadFile(file);
        string backup = file + ".mcsh-backup";
        if (!File.Exists(backup)) File.Copy(file, backup);

        double? Num(string k) => changes[k] is JsonNode v && double.TryParse(v.ToString(), NumberStyles.Float, Inv, out var d) ? d : null;

        if (Num("health") is double h) n["Health"] = new FloatTag((float)Math.Clamp(h, 0, 1024));
        if (Num("food") is double f) n["foodLevel"] = new IntTag((int)Math.Clamp(f, 0, 20));
        if (Num("saturation") is double sat) n["foodSaturationLevel"] = new FloatTag((float)Math.Clamp(sat, 0, 20));
        if (Num("xpLevel") is double lvl)
        {
            int L = (int)Math.Clamp(lvl, 0, 1000000);
            float prog = (float)Math.Clamp(Num("xpProgress") ?? n.Float("XpP", 0), 0, 0.999);
            n["XpLevel"] = new IntTag(L);
            n["XpP"] = new FloatTag(prog);
            n["XpTotal"] = new IntTag((int)Math.Min(int.MaxValue, TotalXp(L) + prog * XpToNext(L)));
        }
        if (changes["pos"] is JsonArray pos && pos.Count == 3)
        {
            var l = new ListTag(TagType.Double);
            foreach (var v in pos) l.Add(new DoubleTag(double.Parse(v.ToString(), Inv)));
            n["Pos"] = l;
            n["Motion"] = new ListTag(TagType.Double) { Items = { new DoubleTag(0), new DoubleTag(0), new DoubleTag(0) } };
            n["FallDistance"] = n["FallDistance"] is DoubleTag ? new DoubleTag(0) : new FloatTag(0);
        }
        if (changes.Str("dimension") is string dim && dim.Length > 0)
        {
            if (n["Dimension"] is StringTag) n["Dimension"] = new StringTag(dim);
            else n["Dimension"] = new IntTag(dim.EndsWith("nether") ? -1 : dim.EndsWith("end") ? 1 : 0);
        }
        if (Num("gamemode") is double gm)
        {
            int g = (int)gm;
            n["playerGameType"] = new IntTag(g);
            var ab = n.Compound("abilities");
            if (ab != null)
            {
                bool creative = g == 1, spectator = g == 3;
                ab["mayfly"] = new ByteTag((sbyte)(creative || spectator ? 1 : 0));
                ab["instabuild"] = new ByteTag((sbyte)(creative ? 1 : 0));
                ab["invulnerable"] = new ByteTag((sbyte)(creative || spectator ? 1 : 0));
                if (!creative && !spectator) ab["flying"] = new ByteTag(0);
                if (spectator) ab["flying"] = new ByteTag(1);
            }
        }
        if (changes["clearInventory"]?.GetValue<bool>() == true)
        {
            n["Inventory"] = new ListTag(TagType.Compound);
            if (n.Compound("equipment") != null) n["equipment"] = new CompoundTag();
        }
        if (changes["clearEnderChest"]?.GetValue<bool>() == true) n["EnderItems"] = new ListTag(TagType.Compound);
        if (changes["clearEffects"]?.GetValue<bool>() == true) { n.Remove("active_effects"); n.Remove("ActiveEffects"); }
        if (changes["removeSlot"] is JsonNode rs) RemoveSlot(n, rs.ToString());
        if (changes["setCount"] is JsonObject sc) SetCount(n, sc.Str("slot"), (int)(double.Parse(sc["count"].ToString(), Inv)));
        if (changes["heal"]?.GetValue<bool>() == true) { n["Health"] = new FloatTag((float)MaxHealth(n)); n["foodLevel"] = new IntTag(20); n["foodSaturationLevel"] = new FloatTag(5); n["Fire"] = new ShortTag(-20); }

        NbtIO.WriteFile(file, n);
        return new { ok = true };
    }

    static void RemoveSlot(CompoundTag n, string slot)
    {
        if (slot.StartsWith("ender."))
        {
            int e = int.Parse(slot[6..]);
            n.List("EnderItems")?.Items.RemoveAll(t => t is CompoundTag c && c.Int("Slot") == e);
            return;
        }
        int? legacy = slot switch { "feet" => 100, "legs" => 101, "chest" => 102, "head" => 103, "offhand" => -106, _ => int.TryParse(slot, out var x) ? x : null };
        n.List("Inventory")?.Items.RemoveAll(t => t is CompoundTag c && c.Int("Slot", -999) == legacy);
        n.Compound("equipment")?.Remove(slot);
    }

    static void SetCount(CompoundTag n, string slot, int count)
    {
        count = Math.Clamp(count, 1, 99);
        IEnumerable<CompoundTag> items;
        int? legacy = slot switch { "feet" => 100, "legs" => 101, "chest" => 102, "head" => 103, "offhand" => -106, _ => int.TryParse(slot, out var x) ? x : null };
        if (slot.StartsWith("ender.")) { legacy = int.Parse(slot[6..]); items = n.List("EnderItems")?.Items.OfType<CompoundTag>() ?? Enumerable.Empty<CompoundTag>(); }
        else items = n.List("Inventory")?.Items.OfType<CompoundTag>() ?? Enumerable.Empty<CompoundTag>();
        var it = items.FirstOrDefault(c => c.Int("Slot", -999) == legacy) ?? n.Compound("equipment")?.Compound(slot);
        if (it == null) return;
        if (it.Has("count")) it["count"] = new IntTag(count);
        else it["Count"] = new ByteTag((sbyte)count);
    }

    static double TotalXp(int L) => L <= 16 ? L * L + 6 * L : L <= 31 ? 2.5 * L * L - 40.5 * L + 360 : 4.5 * L * L - 162.5 * L + 2220;
    static double XpToNext(int L) => L <= 15 ? 2 * L + 7 : L <= 30 ? 5 * L - 38 : 9 * L - 158;
}
