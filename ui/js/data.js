// Static data used by the UI: setting descriptions, game rules, effects, commands.

export const PROP_GROUPS = [
  { id: "general", name: "General", em: "oak_sign" },
  { id: "gameplay", name: "Gameplay", em: "iron_sword" },
  { id: "world", name: "World", em: "grass_block" },
  { id: "players", name: "Players & Safety", em: "iron_chestplate" },
  { id: "network", name: "Network", em: "repeater" },
  { id: "performance", name: "Performance", em: "redstone" },
  { id: "resource", name: "Resource pack", em: "painting" },
  { id: "advanced", name: "Advanced", em: "command_block" },
];

// type: bool | int | text | enum | motd
export const PROPS = {
  "motd": { g: "general", t: "motd", n: "Server message (MOTD)", d: "The text shown under your server's name in the multiplayer list. Use § codes or the color buttons." },
  "max-players": { g: "general", t: "int", min: 1, max: 1000, n: "Max players", d: "How many players can be online at the same time." },
  "server-port": { g: "general", t: "int", min: 1, max: 65535, n: "Port", d: "The port players connect to. 25565 is the default (no need to type it). Each server running at the same time needs its own port." },
  "difficulty": { g: "gameplay", t: "enum", o: ["peaceful", "easy", "normal", "hard"], n: "Difficulty", d: "Peaceful has no hostile mobs. Hard makes mobs much stronger and hunger can kill you." },
  "gamemode": { g: "gameplay", t: "enum", o: ["survival", "creative", "adventure", "spectator"], n: "Default game mode", d: "The game mode new players get when they join for the first time." },
  "force-gamemode": { g: "gameplay", t: "bool", n: "Force game mode", d: "Puts every player back into the default game mode each time they join." },
  "hardcore": { g: "gameplay", t: "bool", n: "Hardcore", d: "One life only! When a player dies they become a spectator. Difficulty is locked on Hard." },
  "pvp": { g: "gameplay", t: "bool", n: "PvP", d: "Allow players to hurt each other." },
  "allow-flight": { g: "gameplay", t: "bool", n: "Allow flight", d: "Don't kick players that fly in survival (needed for some mods/plugins like jetpacks)." },
  "spawn-monsters": { g: "gameplay", t: "bool", n: "Spawn monsters", d: "Zombies, skeletons, creepers and other hostile mobs." },
  "spawn-animals": { g: "gameplay", t: "bool", n: "Spawn animals", d: "Cows, pigs, sheep and other animals." },
  "spawn-npcs": { g: "gameplay", t: "bool", n: "Spawn villagers", d: "Villagers in villages." },
  "enable-command-block": { g: "gameplay", t: "bool", n: "Command blocks", d: "Let command blocks run commands." },
  "level-name": { g: "world", t: "text", n: "World folder name", d: "The folder the world is saved in. Change it to start a brand new world while keeping the old one." },
  "level-seed": { g: "world", t: "text", n: "World seed", d: "Same seed = same world. Leave empty for a random world. Only used when a new world is created." },
  "level-type": { g: "world", t: "enum", o: ["minecraft:normal", "minecraft:flat", "minecraft:large_biomes", "minecraft:amplified", "minecraft:single_biome_surface"], n: "World type", d: "Normal, Superflat, Large Biomes or Amplified (huge mountains). Only used for new worlds." },
  "generator-settings": { g: "world", t: "text", n: "Generator settings", d: "Advanced JSON settings for custom/flat worlds." },
  "generate-structures": { g: "world", t: "bool", n: "Generate structures", d: "Villages, temples, strongholds and other structures." },
  "allow-nether": { g: "world", t: "bool", n: "Allow the Nether", d: "Let players travel to the Nether through portals." },
  "spawn-protection": { g: "world", t: "int", min: 0, max: 1000, n: "Spawn protection radius", d: "Blocks around spawn that only operators can break. 0 turns it off." },
  "max-world-size": { g: "world", t: "int", min: 1, max: 29999984, n: "World border radius", d: "The maximum size of the world in blocks from the center." },
  "view-distance": { g: "performance", t: "int", min: 3, max: 32, n: "View distance", d: "How many chunks are sent to players. Lower = better performance, higher = see further." },
  "simulation-distance": { g: "performance", t: "int", min: 3, max: 32, n: "Simulation distance", d: "How far around players mobs move and crops grow. Lower helps performance a lot." },
  "entity-broadcast-range-percentage": { g: "performance", t: "int", min: 10, max: 1000, n: "Entity render range %", d: "How far away players can see other entities." },
  "max-tick-time": { g: "performance", t: "int", min: -1, max: 600000, n: "Watchdog time (ms)", d: "If one tick takes longer than this the server stops itself. -1 turns the watchdog off (useful for big modpacks)." },
  "network-compression-threshold": { g: "performance", t: "int", min: -1, max: 65535, n: "Network compression", d: "Packets bigger than this many bytes get compressed. -1 turns compression off." },
  "sync-chunk-writes": { g: "performance", t: "bool", n: "Safe chunk saving", d: "Saves chunks right away (safer, a bit slower)." },
  "pause-when-empty-seconds": { g: "performance", t: "int", min: -1, max: 86400, n: "Pause when empty (seconds)", d: "The world freezes when nobody is online for this long. Set 0 or -1 to keep it running." },
  "region-file-compression": { g: "performance", t: "enum", o: ["deflate", "lz4", "none"], n: "World file compression", d: "lz4 is faster, deflate is smaller." },
  "max-chained-neighbor-updates": { g: "performance", t: "int", min: -1, max: 10000000, n: "Max chained block updates", d: "Limit for huge redstone chain reactions." },
  "online-mode": { g: "players", t: "bool", n: "Online mode (real accounts)", d: "Checks that every player owns Minecraft. Turn off only for offline/LAN play - anyone could join with any name." },
  "white-list": { g: "players", t: "bool", n: "Whitelist", d: "Only players on the whitelist can join (manage it in the Players tab)." },
  "enforce-whitelist": { g: "players", t: "bool", n: "Enforce whitelist", d: "Kick online players that are not on the whitelist when it is reloaded." },
  "op-permission-level": { g: "players", t: "int", min: 1, max: 4, n: "Operator level", d: "1 = bypass spawn protection, 2 = cheats & command blocks, 3 = kick/ban, 4 = everything." },
  "function-permission-level": { g: "players", t: "int", min: 1, max: 4, n: "Function permission level", d: "Permission level of datapack functions." },
  "player-idle-timeout": { g: "players", t: "int", min: 0, max: 100000, n: "AFK kick (minutes)", d: "Kick players that do nothing for this many minutes. 0 = never." },
  "enforce-secure-profile": { g: "players", t: "bool", n: "Require chat signing", d: "Only allow players with Mojang-signed chat. Turning this off helps some cracked/modded clients join." },
  "prevent-proxy-connections": { g: "players", t: "bool", n: "Block VPN/proxy joins", d: "Refuse players whose IP doesn't match the one Mojang saw." },
  "hide-online-players": { g: "players", t: "bool", n: "Hide player list", d: "Don't show who is online in the multiplayer server list." },
  "log-ips": { g: "players", t: "bool", n: "Log player IPs", d: "Write player IP addresses into the server log." },
  "broadcast-console-to-ops": { g: "players", t: "bool", n: "Show console commands to ops", d: "Operators see commands run from the console in their chat." },
  "enable-status": { g: "network", t: "bool", n: "Show as online", d: "Let the server appear in the multiplayer list with its MOTD and player count." },
  "server-ip": { g: "network", t: "text", n: "Bind to IP", d: "Leave EMPTY unless you know you need it. Wrong values stop anyone from joining." },
  "rate-limit": { g: "network", t: "int", min: 0, max: 100000, n: "Packet rate limit", d: "Kick players that send too many packets per second. 0 = off." },
  "enable-query": { g: "network", t: "bool", n: "Query protocol", d: "Lets server-list websites read info about your server." },
  "query.port": { g: "network", t: "int", min: 1, max: 65535, n: "Query port", d: "Port for the query protocol." },
  "accepts-transfers": { g: "network", t: "bool", n: "Accept transfers", d: "Allow players to be transferred here from other servers." },
  "resource-pack": { g: "resource", t: "text", n: "Resource pack URL", d: "A direct download link to a resource pack zip that players get when joining." },
  "resource-pack-sha1": { g: "resource", t: "text", n: "Resource pack SHA-1", d: "Optional checksum of the pack (so players re-download when it changes)." },
  "resource-pack-prompt": { g: "resource", t: "text", n: "Resource pack message", d: "Custom text shown when asking players to download the pack." },
  "require-resource-pack": { g: "resource", t: "bool", n: "Require resource pack", d: "Kick players that decline the resource pack." },
  "resource-pack-id": { g: "resource", t: "text", n: "Resource pack ID", d: "UUID of the pack (optional)." },
  "initial-enabled-packs": { g: "advanced", t: "text", n: "Enabled datapacks (new world)", d: "Datapacks enabled when a new world is created." },
  "initial-disabled-packs": { g: "advanced", t: "text", n: "Disabled datapacks (new world)", d: "Datapacks disabled when a new world is created." },
  "enable-jmx-monitoring": { g: "advanced", t: "bool", n: "JMX monitoring", d: "Expose performance data for Java monitoring tools." },
  "text-filtering-config": { g: "advanced", t: "text", n: "Text filtering config", d: "Chat filter service configuration." },
  "bug-report-link": { g: "advanced", t: "text", n: "Bug report link", d: "Link shown to players in the pause menu." },
  "management-server-enabled": { g: "advanced", t: "bool", n: "Management API", d: "Minecraft's built-in remote management protocol (1.21.9+)." },
  "broadcast-rcon-to-ops": { g: "advanced", t: "bool", n: "Show RCON commands to ops", d: "Keep this OFF - the app uses RCON in the background for player info." },
  "debug": { g: "advanced", t: "bool", n: "Debug mode", d: "Extra debug logging." },
};
export const HIDDEN_PROPS = new Set(["enable-rcon", "rcon.port", "rcon.password", "management-server-secret"]);

export const MOTD_COLORS = [
  ["0", "#000000", "Black"], ["1", "#0000AA", "Dark blue"], ["2", "#00AA00", "Dark green"], ["3", "#00AAAA", "Dark aqua"],
  ["4", "#AA0000", "Dark red"], ["5", "#AA00AA", "Purple"], ["6", "#FFAA00", "Gold"], ["7", "#AAAAAA", "Gray"],
  ["8", "#555555", "Dark gray"], ["9", "#5555FF", "Blue"], ["a", "#55FF55", "Green"], ["b", "#55FFFF", "Aqua"],
  ["c", "#FF5555", "Red"], ["d", "#FF55FF", "Pink"], ["e", "#FFFF55", "Yellow"], ["f", "#FFFFFF", "White"],
];

// Game rules: modern ids (1.21.11+/26.x) plus the legacy camelCase names.
const R = (n, d, em, c) => ({ n, d, em, c });
export const RULES = {
  keep_inventory: R("Keep inventory", "Players keep their items and XP when they die.", "bundle", "player"),
  advance_time: R("Day/night cycle", "Time moves forward. Off = the time of day stays the same.", "clock_00", "world"),
  advance_weather: R("Weather changes", "Rain and thunderstorms come and go.", "water_bucket", "world"),
  mob_griefing: R("Mob griefing", "Creepers blow up blocks, endermen pick blocks up, etc.", "creeper_spawn_egg", "mobs"),
  spawn_mobs: R("Mob spawning", "Mobs spawn naturally.", "cow_spawn_egg", "mobs"),
  spawn_monsters: R("Monster spawning", "Hostile monsters spawn naturally.", "zombie_spawn_egg", "mobs"),
  spawn_phantoms: R("Phantoms", "Phantoms appear when players don't sleep.", "phantom_membrane", "mobs"),
  spawn_patrols: R("Pillager patrols", "Pillager patrols spawn.", "crossbow_standby", "mobs"),
  spawn_wandering_traders: R("Wandering traders", "Wandering traders visit.", "wandering_trader_spawn_egg", "mobs"),
  spawn_wardens: R("Wardens", "Wardens can spawn from sculk shriekers.", "echo_shard", "mobs"),
  spawner_blocks_work: R("Mob spawners work", "Monster spawner blocks spawn mobs.", "spawner", "mobs"),
  raids: R("Raids", "Villages can be raided by pillagers.", "ominous_bottle", "mobs"),
  universal_anger: R("Universal anger", "Angry neutral mobs attack every nearby player.", "zombified_piglin_spawn_egg", "mobs"),
  forgive_dead_players: R("Forgive dead players", "Angry neutral mobs calm down when their target dies.", "poppy", "mobs"),
  mob_drops: R("Mob loot", "Mobs drop items when killed.", "rotten_flesh", "drops"),
  block_drops: R("Block drops", "Broken blocks drop items.", "cobblestone", "drops"),
  entity_drops: R("Entity drops", "Minecarts, boats, item frames drop items when broken.", "oak_boat", "drops"),
  natural_health_regeneration: R("Natural regeneration", "Players heal when their hunger bar is full.", "heart", "player"),
  immediate_respawn: R("Instant respawn", "Skip the death screen.", "totem_of_undying", "player"),
  fall_damage: R("Fall damage", "Players get hurt when falling.", "feather", "player"),
  fire_damage: R("Fire damage", "Players get hurt by fire and lava.", "fire_charge", "player"),
  drowning_damage: R("Drowning damage", "Players get hurt when out of air.", "turtle_helmet", "player"),
  freeze_damage: R("Freeze damage", "Players get hurt in powder snow.", "powder_snow_bucket", "player"),
  pvp: R("PvP", "Players can hurt each other.", "iron_sword", "player"),
  ender_pearls_vanish_on_death: R("Pearls vanish on death", "Thrown ender pearls disappear when the player dies.", "ender_pearl", "player"),
  players_sleeping_percentage: R("Players needed to sleep (%)", "How many players must sleep to skip the night.", "clock_32", "player"),
  respawn_radius: R("Spawn radius", "How far from the world spawn new players appear.", "compass_00", "player"),
  show_death_messages: R("Death messages", "Show a chat message when a player dies.", "bone", "chat"),
  show_advancement_messages: R("Advancement messages", "Announce advancements in chat.", "knowledge_book", "chat"),
  send_command_feedback: R("Command feedback", "Show command results in chat.", "paper", "chat"),
  command_block_output: R("Command block output", "Command blocks announce what they do.", "command_block", "chat"),
  log_admin_commands: R("Log admin commands", "Write operator commands to the server log.", "writable_book", "chat"),
  reduced_debug_info: R("Reduced debug screen", "Hide coordinates in the F3 screen.", "spyglass", "misc"),
  locator_bar: R("Locator bar", "Show where other players are on the XP bar.", "compass_00", "misc"),
  fire_spread_radius_around_player: R("Fire spread radius", "How far from players fire can spread. 0 = fire never spreads.", "flint_and_steel", "world"),
  random_tick_speed: R("Random tick speed", "How fast crops grow, leaves decay, etc. Default 3.", "wheat_seeds", "world"),
  spread_vines: R("Vines spread", "Vines grow on their own.", "vine", "world"),
  lava_source_conversion: R("Lava source conversion", "Lava between two sources becomes a new source.", "lava_bucket", "world"),
  water_source_conversion: R("Water source conversion", "Water between two sources becomes a new source.", "water_bucket", "world"),
  tnt_explodes: R("TNT explodes", "TNT can explode.", "tnt", "world"),
  block_explosion_drop_decay: R("Block explosion drop decay", "Some blocks don't drop from block-caused explosions.", "gunpowder", "drops"),
  mob_explosion_drop_decay: R("Mob explosion drop decay", "Some blocks don't drop from mob explosions.", "gunpowder", "drops"),
  tnt_explosion_drop_decay: R("TNT drop decay", "Some blocks don't drop from TNT explosions.", "gunpowder", "drops"),
  projectiles_can_break_blocks: R("Projectiles break blocks", "Arrows and other projectiles can break things like pots.", "arrow", "world"),
  allow_entering_nether_using_portals: R("Nether portals work", "Players can enter the Nether through portals.", "obsidian", "world"),
  global_sound_events: R("Global sounds", "Boss and other global sounds are heard everywhere.", "goat_horn", "misc"),
  limited_crafting: R("Limited crafting", "Players can only craft recipes they unlocked.", "crafting_table", "player"),
  elytra_movement_check: R("Elytra speed check", "Kick players flying too fast with elytra (anti-cheat).", "elytra", "misc"),
  player_movement_check: R("Movement check", "Kick players moving too fast (anti-cheat).", "iron_boots", "misc"),
  spectators_generate_chunks: R("Spectators load chunks", "Spectators generate new terrain.", "ender_eye", "misc"),
  max_entity_cramming: R("Max entity cramming", "Mobs squeezed together take damage above this number.", "sheep_spawn_egg", "mobs"),
  max_command_sequence_length: R("Max command chain", "Command chain limit.", "chain_command_block", "misc"),
  max_command_forks: R("Max command forks", "Command context limit.", "repeating_command_block", "misc"),
  max_block_modifications: R("Max block changes per command", "Limit for /fill and /clone.", "bricks", "misc"),
  max_minecart_speed: R("Max minecart speed", "Experimental minecart speed.", "minecart", "misc"),
  max_snow_accumulation_height: R("Snow layers", "How high snow can pile up when snowing.", "snowball", "world"),
  players_nether_portal_default_delay: R("Portal delay (survival)", "Ticks a player must stand in a portal.", "crying_obsidian", "player"),
  players_nether_portal_creative_delay: R("Portal delay (creative)", "Ticks a creative player must stand in a portal.", "crying_obsidian", "player"),
  command_blocks_work: R("Command blocks work", "Command blocks can run.", "command_block", "misc"),
};
const LEGACY = {
  keepInventory: "keep_inventory", doDaylightCycle: "advance_time", doWeatherCycle: "advance_weather", mobGriefing: "mob_griefing",
  doMobSpawning: "spawn_mobs", doInsomnia: "spawn_phantoms", doPatrolSpawning: "spawn_patrols", doTraderSpawning: "spawn_wandering_traders",
  doWardenSpawning: "spawn_wardens", universalAnger: "universal_anger", forgiveDeadPlayers: "forgive_dead_players", doMobLoot: "mob_drops",
  doTileDrops: "block_drops", doEntityDrops: "entity_drops", naturalRegeneration: "natural_health_regeneration", doImmediateRespawn: "immediate_respawn",
  fallDamage: "fall_damage", fireDamage: "fire_damage", drowningDamage: "drowning_damage", freezeDamage: "freeze_damage",
  enderPearlsVanishOnDeath: "ender_pearls_vanish_on_death", playersSleepingPercentage: "players_sleeping_percentage", spawnRadius: "respawn_radius",
  showDeathMessages: "show_death_messages", announceAdvancements: "show_advancement_messages", sendCommandFeedback: "send_command_feedback",
  commandBlockOutput: "command_block_output", logAdminCommands: "log_admin_commands", reducedDebugInfo: "reduced_debug_info", locatorBar: "locator_bar",
  randomTickSpeed: "random_tick_speed", doVinesSpread: "spread_vines", lavaSourceConversion: "lava_source_conversion", waterSourceConversion: "water_source_conversion",
  tntExplodes: "tnt_explodes", blockExplosionDropDecay: "block_explosion_drop_decay", mobExplosionDropDecay: "mob_explosion_drop_decay",
  tntExplosionDropDecay: "tnt_explosion_drop_decay", projectilesCanBreakBlocks: "projectiles_can_break_blocks", allowEnteringNetherUsingPortals: "allow_entering_nether_using_portals",
  globalSoundEvents: "global_sound_events", doLimitedCrafting: "limited_crafting", spectatorsGenerateChunks: "spectators_generate_chunks",
  maxEntityCramming: "max_entity_cramming", maxCommandChainLength: "max_command_sequence_length", maxCommandForkCount: "max_command_forks",
  commandModificationBlockLimit: "max_block_modifications", minecartMaxSpeed: "max_minecart_speed", snowAccumulationHeight: "max_snow_accumulation_height",
  playersNetherPortalDefaultDelay: "players_nether_portal_default_delay", playersNetherPortalCreativeDelay: "players_nether_portal_creative_delay",
  spawnMonsters: "spawn_monsters", spawnerBlocksEnabled: "spawner_blocks_work", commandBlocksEnabled: "command_blocks_work", pvp: "pvp",
};
const LEGACY_EXTRA = {
  doFireTick: R("Fire spreads", "Fire spreads and burns blocks.", "flint_and_steel", "world"),
  allowFireTicksAwayFromPlayer: R("Fire ticks away from players", "Fire keeps burning far from players.", "fire_charge", "world"),
  disableRaids: R("Disable raids", "Turn raids off.", "barrier", "mobs"),
  disableElytraMovementCheck: R("Disable elytra check", "Don't kick fast elytra flyers.", "elytra", "misc"),
  disablePlayerMovementCheck: R("Disable movement check", "Don't kick fast-moving players.", "iron_boots", "misc"),
  spawnChunkRadius: R("Spawn chunk radius", "Chunks kept loaded around spawn.", "map", "world"),
};
export function ruleInfo(id) {
  return RULES[id] || RULES[LEGACY[id]] || LEGACY_EXTRA[id] || { n: id.replace(/_/g, " ").replace(/([a-z])([A-Z])/g, "$1 $2").replace(/^./, c => c.toUpperCase()), d: "", em: "comparator", c: "misc" };
}
export const RULE_CATS = [
  { id: "player", name: "Players" }, { id: "mobs", name: "Mobs" }, { id: "world", name: "World" },
  { id: "drops", name: "Drops" }, { id: "chat", name: "Chat" }, { id: "misc", name: "Other" },
];

export const EFFECTS = [
  ["speed", "Speed", "effect_speed"], ["slowness", "Slowness", "effect_slowness"], ["haste", "Haste", "effect_haste"], ["mining_fatigue", "Mining Fatigue", "effect_mining_fatigue"],
  ["strength", "Strength", "effect_strength"], ["instant_health", "Instant Health", "effect_instant_health"], ["instant_damage", "Instant Damage", "effect_instant_damage"], ["jump_boost", "Jump Boost", "effect_jump_boost"],
  ["nausea", "Nausea", "effect_nausea"], ["regeneration", "Regeneration", "effect_regeneration"], ["resistance", "Resistance", "effect_resistance"], ["fire_resistance", "Fire Resistance", "effect_fire_resistance"],
  ["water_breathing", "Water Breathing", "effect_water_breathing"], ["invisibility", "Invisibility", "effect_invisibility"], ["blindness", "Blindness", "effect_blindness"], ["night_vision", "Night Vision", "effect_night_vision"],
  ["hunger", "Hunger", "effect_hunger"], ["weakness", "Weakness", "effect_weakness"], ["poison", "Poison", "effect_poison"], ["wither", "Wither", "effect_wither"],
  ["health_boost", "Health Boost", "effect_health_boost"], ["absorption", "Absorption", "effect_absorption"], ["saturation", "Saturation", "effect_saturation"], ["glowing", "Glowing", "effect_glowing"],
  ["levitation", "Levitation", "effect_levitation"], ["luck", "Luck", "effect_luck"], ["slow_falling", "Slow Falling", "effect_slow_falling"], ["conduit_power", "Conduit Power", "effect_conduit_power"],
  ["dolphins_grace", "Dolphin's Grace", "effect_dolphins_grace"], ["bad_omen", "Bad Omen", "effect_bad_omen"], ["hero_of_the_village", "Hero of the Village", "effect_hero_of_the_village"], ["darkness", "Darkness", "effect_darkness"],
  ["wind_charged", "Wind Charged", "effect_wind_charged"], ["weaving", "Weaving", "effect_weaving"], ["oozing", "Oozing", "effect_oozing"], ["infested", "Infested", "effect_infested"],
];
export function effectInfo(id) {
  const k = (id || "").replace(/^minecraft:/, "");
  const e = EFFECTS.find(x => x[0] === k);
  return e ? { id: k, name: e[1], em: e[2] } : { id: k, name: k.replace(/_/g, " "), em: "brewing_stand" };
}

export const QUICK_CMDS = [
  { c: "time set day", l: "Day", i: "clock_00" }, { c: "time set night", l: "Night", i: "clock_32" }, { c: "weather clear", l: "Clear", i: "sunflower" },
  { c: "weather thunder", l: "Storm", i: "trident" }, { c: "save-all", l: "Save", i: "map" }, { c: "list", l: "List", i: "name_tag" },
  { c: "kill @e[type=item]", l: "Clear items", i: "lava_bucket" }, { c: "difficulty peaceful", l: "Peaceful", i: "poppy" },
];

export const COMMANDS = [
  ["help", "List commands"], ["list", "Who is online"], ["say ", "Broadcast a message"], ["tell ", "Private message"],
  ["give ", "Give an item"], ["tp ", "Teleport"], ["gamemode ", "Change game mode"], ["time set ", "Set the time"],
  ["weather ", "Change weather"], ["difficulty ", "Set difficulty"], ["gamerule ", "Change a game rule"], ["op ", "Make operator"],
  ["deop ", "Remove operator"], ["kick ", "Kick a player"], ["ban ", "Ban a player"], ["pardon ", "Unban a player"],
  ["whitelist add ", "Add to whitelist"], ["whitelist remove ", "Remove from whitelist"], ["whitelist on", "Turn on whitelist"], ["whitelist off", "Turn off whitelist"],
  ["effect give ", "Give an effect"], ["xp add ", "Give experience"], ["kill ", "Kill entities"], ["clear ", "Clear inventory"],
  ["summon ", "Spawn an entity"], ["setworldspawn", "Set world spawn"], ["spawnpoint ", "Set a player's spawn"], ["seed", "Show the world seed"],
  ["save-all", "Save the world"], ["stop", "Stop the server"], ["worldborder set ", "Set the world border"], ["locate structure ", "Find a structure"],
  ["enchant ", "Enchant held item"], ["fill ", "Fill an area"], ["setblock ", "Place a block"], ["tick query", "Server tick speed"],
  ["tps", "TPS (Paper)"], ["plugins", "Installed plugins (Paper)"], ["reload confirm", "Reload datapacks/plugins"],
];

export const STAT_LABELS = {
  "minecraft:play_time": "Time played", "minecraft:deaths": "Deaths", "minecraft:mob_kills": "Mob kills", "minecraft:player_kills": "Player kills",
  "minecraft:jump": "Jumps", "minecraft:damage_dealt": "Damage dealt", "minecraft:damage_taken": "Damage taken",
};

export const SPLASHES = [
  "Now with 100% more blocks!", "Creeper-proof!", "Also try Minecraft!", "Made with love!", "Host like a pro!", "Ssssserver!",
  "Diamonds!", "Lag? Never heard of it.", "Punch trees!", "Pixels are friends!", "Hello, crafter!", "Don't dig straight down!",
];
