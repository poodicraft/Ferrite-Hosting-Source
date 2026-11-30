using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McHost;

/// <summary>
/// Draws inventory icons the way Minecraft draws them in its own GUI, straight from the game's files:
/// flat items as their layered, tinted sprite; blocks as their real 3D model (every element, rotation and UV)
/// through the game's GUI camera and lighting; chests, shulker boxes, heads, banners, shields, pots and the conduit
/// from their entity models. The result is a transparent PNG of Size x Size pixels.
/// Not thread-safe: callers serialize calls per instance.
/// </summary>
public sealed class IconRenderer
{
    public const int Size = 96;
    public const string Version = "1";      // bump when drawing changes, so cached icons are redrawn
    const int SS = 3, N = Size * SS;           // 3x3 samples per output pixel (smooth edges, crisp texels)

    readonly string dir;
    readonly Dictionary<string, Tex> textures = new();
    readonly Dictionary<string, JsonObject> files = new();

    public IconRenderer(string assetsDir) { dir = assetsDir; }

    sealed class Tex { public int W, H; public uint[] Px; }

    sealed class Model
    {
        public readonly Dictionary<string, string> Textures = new();
        public JsonArray Elements;
        public JsonObject Gui;
        public bool Generated, BuiltinEntity;
    }

    struct Quad
    {
        public Vector3 P0, P1, P3;             // view space: x right, y up, z toward the viewer; the icon spans -0.5..0.5
        public Vector2 T0, T1, T3;             // texel coordinates
        public Tex Tex;
        public Vector3 Tint;
        public bool Flip;                      // the transform mirrors the geometry
    }

    sealed class Scene { public readonly List<Quad> Quads = new(); }

    // ------------------------------------------------------------------ entry point

    public byte[] Render(string itemId)
    {
        string name = Strip(itemId).ToLowerInvariant();
        var sc = new Scene();
        foreach (var n in new[] { name, Alias(name) }.Where(x => x != null).Distinct())
        {
            if (ReadJson("items/" + n + ".json")?["model"] is JsonObject def) Node(sc, def, Matrix4x4.Identity, 0);
            else if (ReadJson("models/item/" + n + ".json") != null) Legacy(sc, n);
            else if (ReadJson("models/block/" + n + ".json") != null) ModelNode(sc, "block/" + n, Matrix4x4.Identity, i => One);
            if (sc.Quads.Count > 0) break;
        }
        return sc.Quads.Count == 0 ? null : Rasterize(sc);
    }

    /// <summary>Blocks that have no item of their own (wall torches, crops, potted plants...) borrow the matching item's picture.</summary>
    public static string Alias(string n)
    {
        if (n.StartsWith("potted_")) return n[7..];
        if (n.Contains("_wall_")) return n.Replace("_wall_", "_");
        if (n.StartsWith("wall_")) return n[5..];
        if (n.EndsWith("candle_cake")) return "cake";
        if (n.EndsWith("_cauldron")) return "cauldron";
        if (n.StartsWith("attached_")) n = n[9..];
        return n switch
        {
            "carrots" => "carrot", "potatoes" => "potato", "beetroots" => "beetroot", "cocoa" => "cocoa_beans",
            "sweet_berry_bush" => "sweet_berries", "redstone_wire" => "redstone", "tripwire" => "string",
            "bamboo_sapling" => "bamboo", "pumpkin_stem" => "pumpkin_seeds", "melon_stem" => "melon_seeds",
            "kelp_plant" => "kelp", "cave_vines" or "cave_vines_plant" => "glow_berries", "twisting_vines_plant" => "twisting_vines",
            "weeping_vines_plant" => "weeping_vines", "big_dripleaf_stem" => "big_dripleaf", "tall_seagrass" => "seagrass",
            "water" or "bubble_column" => "water_bucket", "lava" => "lava_bucket", "powder_snow" => "powder_snow_bucket",
            "fire" or "soul_fire" => "flint_and_steel", "piston_head" or "moving_piston" => "piston", "nether_portal" => "obsidian",
            "end_portal" or "end_gateway" => "end_portal_frame", "frosted_ice" => "ice", "torchflower_crop" => "torchflower_seeds",
            "pitcher_crop" => "pitcher_pod", "grass" => "short_grass", "short_grass" => "grass",
            _ => null,
        };
    }

    // ------------------------------------------------------------------ item definitions (items/*.json, 1.21.4+)

    void Node(Scene sc, JsonObject n, Matrix4x4 xf, int depth)
    {
        if (n == null || depth > 12) return;
        xf = Transformation(n["transformation"]) * xf;
        switch (Strip(S(n, "type")))
        {
            case "model":
                var tints = n["tints"] as JsonArray;
                ModelNode(sc, S(n, "model"), xf, i => tints != null && i >= 0 && i < tints.Count ? TintColor(tints[i]) : One);
                break;
            case "composite":
                if (n["models"] is JsonArray ms) foreach (var m in ms) Node(sc, m as JsonObject, xf, depth + 1);
                break;
            case "condition":
                Node(sc, (n["on_false"] ?? n["on_true"]) as JsonObject, xf, depth + 1);
                break;
            case "select":
                JsonNode pick = null;
                if (Strip(S(n, "property")) == "display_context" && n["cases"] is JsonArray cs)
                    foreach (var c in cs)
                        if (Strings(c?["when"]).Contains("gui")) { pick = c["model"]; break; }
                pick ??= n["fallback"] ?? (n["cases"] as JsonArray)?.FirstOrDefault()?["model"];
                Node(sc, pick as JsonObject, xf, depth + 1);
                break;
            case "range_dispatch":
                Node(sc, (n["fallback"] ?? (n["entries"] as JsonArray)?.FirstOrDefault()?["model"]) as JsonObject, xf, depth + 1);
                break;
            case "special":
                Special(sc, n, xf);
                break;
        }
    }

    void ModelNode(Scene sc, string reference, Matrix4x4 xf, Func<int, Vector3> tint)
    {
        if (reference == null) return;
        var m = Resolve(reference);
        var view = xf * Display(m.Gui);
        if (m.Elements != null) Elements(sc, m, view, tint);
        else if (m.Generated && Composite(m, tint) is Tex sprite) Sprite(sc, sprite, view);
    }

    // ------------------------------------------------------------------ versions before 1.21.4 (no items/ folder)

    void Legacy(Scene sc, string name)
    {
        var m = Resolve("item/" + name);
        if (m.BuiltinEntity && name.EndsWith("_bed") && Texture("entity/bed/" + name[..^4]) is Tex bed)
        {
            LegacyBed(sc, bed, Display(m.Gui));
            return;
        }
        if (m.BuiltinEntity && LegacySpecial(name) is JsonObject def)
        {
            Node(sc, def, Matrix4x4.Identity, 0);
            if (sc.Quads.Count > 0) return;
        }
        ModelNode(sc, "item/" + name, Matrix4x4.Identity, i => LegacyTint(name, i));
        if (sc.Quads.Count == 0 && Ref(m, "#particle") is string p && Texture(p) is Tex t) Sprite(sc, t, Display(null));
    }

    /// <summary>Beds before 26.x: two entity-model pieces (head and foot), laid flat the way the game's BedRenderer does it.</summary>
    static void LegacyBed(Scene sc, Tex t, Matrix4x4 view)
    {
        const float pi = MathF.PI;
        for (int foot = 0; foot < 2; foot++)
        {
            var piece = Matrix4x4.CreateScale(1f / 16) * Matrix4x4.CreateTranslation(-0.5f, -0.5f, -0.5f) * Matrix4x4.CreateRotationZ(pi)
                * Matrix4x4.CreateTranslation(0.5f, 0.5f, 0.5f) * Matrix4x4.CreateRotationX(pi / 2) * Matrix4x4.CreateTranslation(0, 0.5625f, -foot) * view;
            if (foot == 0)
            {
                Box(sc, t, 64, 64, piece, 0, 0, 0, 0, 0, 16, 16, 6);
                Box(sc, t, 64, 64, Pose(0, 0, 0, pi / 2, 0, pi / 2) * piece, 50, 6, 0, 6, 0, 3, 3, 3);
                Box(sc, t, 64, 64, Pose(0, 0, 0, pi / 2, 0, pi) * piece, 50, 18, -16, 6, 0, 3, 3, 3);
            }
            else
            {
                Box(sc, t, 64, 64, piece, 0, 22, 0, 0, 0, 16, 16, 6);
                Box(sc, t, 64, 64, Pose(0, 0, 0, pi / 2) * piece, 50, 0, 0, 6, -16, 3, 3, 3);
                Box(sc, t, 64, 64, Pose(0, 0, 0, pi / 2, 0, pi * 1.5f) * piece, 50, 12, -16, 6, -16, 3, 3, 3);
            }
        }
    }

    /// <summary>The 26.x definitions of the entity-model items, for versions that drew them with builtin/entity.</summary>
    static JsonObject LegacySpecial(string n)
    {
        const string xFlip = "\"left_rotation\":[1,0,0,0],\"right_rotation\":[0,0,0,1]";
        string Sp(string model, string gui, string tr) =>
            "{\"type\":\"special\",\"model\":" + model + ",\"gui\":" + gui + (tr == null ? "" : ",\"transformation\":" + tr) + "}";
        const string chestGui = "{\"rotation\":[30,45,0],\"translation\":[0,0,0],\"scale\":[0.625,0.625,0.625]}";
        const string skullGui = "{\"rotation\":[30,45,0],\"translation\":[0,3,0],\"scale\":[1,1,1]}";
        const string headTr = "{" + xFlip + ",\"scale\":[1,1,1],\"translation\":[0.5,0,0.5]}";
        string json = null;
        if (n is "chest" or "trapped_chest" or "ender_chest")
            json = Sp("{\"type\":\"chest\",\"texture\":\"" + (n == "chest" ? "normal" : n == "trapped_chest" ? "trapped" : "ender") + "\"}", chestGui, null);
        else if (n == "shulker_box" || n.EndsWith("_shulker_box"))
            json = Sp("{\"type\":\"shulker_box\",\"texture\":\"" + (n == "shulker_box" ? "shulker" : "shulker_" + n[..^12]) + "\"}", chestGui,
                "{" + xFlip + ",\"scale\":[0.9995,0.9995,0.9995],\"translation\":[0.5,1.4995,0.5]}");
        else if (n is "skeleton_skull" or "wither_skeleton_skull" or "zombie_head" or "creeper_head" or "piglin_head" or "player_head")
            json = Sp("{\"type\":\"head\",\"kind\":\"" + (n == "player_head" ? "player" : n[..n.LastIndexOf('_')]) + "\"}", skullGui, headTr);
        else if (n == "dragon_head")
            json = Sp("{\"type\":\"head\",\"kind\":\"dragon\"}", "{\"rotation\":[30,45,0],\"translation\":[-2,2,0],\"scale\":[0.6,0.6,0.6]}", headTr);
        else if (n.EndsWith("_banner"))
            json = Sp("{\"type\":\"banner\",\"color\":\"" + n[..^7] + "\"}", "{\"rotation\":[30,20,0],\"translation\":[0,-3.25,0],\"scale\":[0.5325,0.5325,0.5325]}",
                "{\"left_rotation\":[0,0,0,1],\"right_rotation\":[0,0,0,1],\"scale\":[0.6666667,-0.6666667,-0.6666667],\"translation\":[0.5,0,0.5]}");
        else if (n == "shield")
            json = Sp("{\"type\":\"shield\"}", "{\"rotation\":[15,-25,-5],\"translation\":[2,3,0],\"scale\":[0.65,0.65,0.65]}",
                "{\"left_rotation\":[0,0,0,1],\"right_rotation\":[0,0,0,1],\"scale\":[1,-1,-1],\"translation\":[0,0,0]}");
        else if (n == "conduit")
            json = Sp("{\"type\":\"conduit\"}", "{\"rotation\":[30,45,0],\"translation\":[0,0,0],\"scale\":[1,1,1]}",
                "{\"left_rotation\":[0,0,0,1],\"right_rotation\":[0,0,0,1],\"scale\":[1,1,1],\"translation\":[0.5,0.5,0.5]}");
        else if (n == "decorated_pot")
            json = Sp("{\"type\":\"decorated_pot\"}", "{\"rotation\":[30,45,0],\"translation\":[0,0,0],\"scale\":[0.6,0.6,0.6]}", null);
        return json == null ? null : JsonNode.Parse(json) as JsonObject;
    }

    /// <summary>Colors the game hard-coded for items before 1.21.4 moved them into the item definitions.</summary>
    static Vector3 LegacyTint(string n, int i)
    {
        if (i < 0) return One;
        int c = -1;
        if (n.StartsWith("leather_") || n == "wolf_armor") c = i == 0 ? 0xA06540 : -1;
        else if (n is "potion" or "splash_potion" or "lingering_potion" or "tipped_arrow") c = i == 0 ? 0x385DC6 : -1;
        else if (n == "firework_star") c = i == 1 ? 0x8A8A8A : -1;
        else if (n == "filled_map") c = i == 1 ? 0x46402E : -1;
        else if (n.EndsWith("_leaves") && !n.Contains("cherry") && !n.Contains("azalea") && !n.Contains("pale_oak"))
            c = n.StartsWith("spruce") ? 0x619961 : n.StartsWith("birch") ? 0x80A755 : n.StartsWith("mangrove") ? 0x92C648 : 0x48B518;
        else if (n is "grass_block" or "grass" or "short_grass" or "tall_grass" or "fern" or "large_fern") c = 0x7CBD6B;
        else if (n == "vine") c = 0x48B518;
        else if (n == "lily_pad") c = 0x71C35C;
        return c < 0 ? One : Rgb(c);
    }

    // ------------------------------------------------------------------ block models

    Model Resolve(string reference)
    {
        var m = new Model();
        string cur = Strip(reference);
        for (int guard = 0; cur != null && guard < 32; guard++)
        {
            if (cur.StartsWith("builtin/"))
            {
                if (m.Elements == null) { m.Generated = cur == "builtin/generated"; m.BuiltinEntity = cur == "builtin/entity"; }
                break;
            }
            var j = ReadJson("models/" + cur + ".json");
            if (j == null) break;
            if (j["textures"] is JsonObject t)
                foreach (var kv in t)
                    if (!m.Textures.ContainsKey(kv.Key) && (kv.Value is JsonValue ? kv.Value.ToString() : S(kv.Value, "sprite")) is string v)
                        m.Textures[kv.Key] = v;   // 26.x also allows {"sprite": ..., "force_translucent": ...}
            if (m.Elements == null && j["elements"] is JsonArray els) m.Elements = els;
            if (m.Gui == null && j["display"]?["gui"] is JsonObject g) m.Gui = g;
            cur = S(j, "parent") is string p ? Strip(p) : null;
        }
        return m;
    }

    static string Ref(Model m, string key)
    {
        if (key != null && !key.StartsWith("#") && m.Textures.ContainsKey(key)) key = "#" + key;   // newer models may drop the '#'
        for (int g = 0; g < 16 && key != null; g++)
        {
            if (!key.StartsWith("#")) return Strip(key);
            if (!m.Textures.TryGetValue(key[1..], out key)) return null;
        }
        return null;
    }

    void Elements(Scene sc, Model m, Matrix4x4 view, Func<int, Vector3> tint)
    {
        var px = Matrix4x4.CreateScale(1f / 16) * view;
        foreach (var en in m.Elements)
        {
            if (en is not JsonObject e || e["faces"] is not JsonObject faces) continue;
            Vector3 a = V3(e["from"], 0), b = V3(e["to"], 16);
            var full = ElementRotation(e["rotation"] as JsonObject) * px;
            foreach (var (dirName, fn) in faces)
            {
                if (fn is not JsonObject f || Texture(Ref(m, S(f, "texture"))) is not Tex tex) continue;
                string d = dirName switch { "bottom" => "down", "top" => "up", _ => dirName };
                var c = Corners(d, a, b);
                var uv = F4(f["uv"]) ?? DefaultUv(d, a, b);
                if (c == null || uv == null) continue;
                int rot = ((I(f["rotation"], 0) / 90) % 4 + 4) % 4;
                Vector2[] corner = { new(uv[0], uv[1]), new(uv[0], uv[3]), new(uv[2], uv[3]), new(uv[2], uv[1]) };
                Vector2 T(int i) { var q = corner[(i + rot) % 4]; return new(q.X / 16f * tex.W, q.Y / 16f * tex.H); }
                Add(sc, tex, full, c[0], c[1], c[3], T(0), T(1), T(3), tint(I(f["tintindex"], -1)));
            }
        }
    }

    /// <summary>A face's corners in the game's vertex order (counter-clockwise seen from outside, first = texture's top-left).</summary>
    static Vector3[] Corners(string d, Vector3 a, Vector3 b) => d switch
    {
        "down" => new[] { new Vector3(a.X, a.Y, b.Z), new(a.X, a.Y, a.Z), new(b.X, a.Y, a.Z), new(b.X, a.Y, b.Z) },
        "up" => new[] { new Vector3(a.X, b.Y, a.Z), new(a.X, b.Y, b.Z), new(b.X, b.Y, b.Z), new(b.X, b.Y, a.Z) },
        "north" => new[] { new Vector3(b.X, b.Y, a.Z), new(b.X, a.Y, a.Z), new(a.X, a.Y, a.Z), new(a.X, b.Y, a.Z) },
        "south" => new[] { new Vector3(a.X, b.Y, b.Z), new(a.X, a.Y, b.Z), new(b.X, a.Y, b.Z), new(b.X, b.Y, b.Z) },
        "west" => new[] { new Vector3(a.X, b.Y, a.Z), new(a.X, a.Y, a.Z), new(a.X, a.Y, b.Z), new(a.X, b.Y, b.Z) },
        "east" => new[] { new Vector3(b.X, b.Y, b.Z), new(b.X, a.Y, b.Z), new(b.X, a.Y, a.Z), new(b.X, b.Y, a.Z) },
        _ => null,
    };

    static float[] DefaultUv(string d, Vector3 a, Vector3 b) => d switch
    {
        "down" => new[] { a.X, 16 - b.Z, b.X, 16 - a.Z },
        "up" => new[] { a.X, a.Z, b.X, b.Z },
        "north" => new[] { 16 - b.X, 16 - b.Y, 16 - a.X, 16 - a.Y },
        "south" => new[] { a.X, 16 - b.Y, b.X, 16 - a.Y },
        "west" => new[] { a.Z, 16 - b.Y, b.Z, 16 - a.Y },
        "east" => new[] { 16 - b.Z, 16 - b.Y, 16 - a.Z, 16 - a.Y },
        _ => null,
    };

    static Matrix4x4 ElementRotation(JsonObject r)
    {
        if (r == null) return Matrix4x4.Identity;
        var o = V3(r["origin"], 8);
        Matrix4x4 rot;
        var scale = Vector3.One;
        if (r["axis"] != null)
        {
            float ang = Rad(F(r["angle"], 0));
            string axis = S(r, "axis");
            rot = axis == "x" ? Matrix4x4.CreateRotationX(ang) : axis == "y" ? Matrix4x4.CreateRotationY(ang) : Matrix4x4.CreateRotationZ(ang);
            if (r["rescale"] is JsonValue rv && rv.TryGetValue(out bool rescale) && rescale && MathF.Abs(MathF.Cos(ang)) > 0.01f)
            {
                float k = 1f / MathF.Abs(MathF.Cos(ang));
                scale = axis == "x" ? new(1, k, k) : axis == "y" ? new(k, 1, k) : new(k, k, 1);
            }
        }
        else rot = Matrix4x4.CreateRotationZ(Rad(F(r["z"], 0))) * Matrix4x4.CreateRotationY(Rad(F(r["y"], 0))) * Matrix4x4.CreateRotationX(Rad(F(r["x"], 0)));
        return Matrix4x4.CreateTranslation(-o) * rot * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(o);
    }

    /// <summary>The model's "gui" display transform, plus the centering every item gets (row-vector order).</summary>
    static Matrix4x4 Display(JsonObject gui)
    {
        Vector3 r = V3(gui?["rotation"], 0), t = V3(gui?["translation"], 0) / 16f, s = V3(gui?["scale"], 1);
        return Matrix4x4.CreateTranslation(-0.5f, -0.5f, -0.5f) * Matrix4x4.CreateScale(s)
             * Matrix4x4.CreateRotationZ(Rad(r.Z)) * Matrix4x4.CreateRotationY(Rad(r.Y)) * Matrix4x4.CreateRotationX(Rad(r.X))
             * Matrix4x4.CreateTranslation(t);
    }

    /// <summary>An item definition's "transformation": translation * left_rotation * scale * right_rotation, in block units.</summary>
    static Matrix4x4 Transformation(JsonNode t)
    {
        if (t is JsonArray arr && arr.Count == 16)
        {
            var f = arr.Select(x => F(x, 0)).ToArray();     // row-major, column vectors -> transpose for row vectors
            return new Matrix4x4(f[0], f[4], f[8], f[12], f[1], f[5], f[9], f[13], f[2], f[6], f[10], f[14], f[3], f[7], f[11], f[15]);
        }
        if (t is not JsonObject o) return Matrix4x4.Identity;
        return Rotation(o["right_rotation"]) * Matrix4x4.CreateScale(V3(o["scale"], 1)) * Rotation(o["left_rotation"]) * Matrix4x4.CreateTranslation(V3(o["translation"], 0));
    }

    static Matrix4x4 Rotation(JsonNode q)
    {
        if (q is JsonArray a && a.Count == 4) return Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion(F(a[0], 0), F(a[1], 0), F(a[2], 0), F(a[3], 1))));
        if (q is JsonObject o && o["axis"] != null) return Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(V3(o["axis"], 0)), F(o["angle"], 0));
        return Matrix4x4.Identity;
    }

    // ------------------------------------------------------------------ flat items

    /// <summary>Stacks an item's layer0..n sprites (each with its tint) into one picture.</summary>
    Tex Composite(Model m, Func<int, Vector3> tint)
    {
        var layers = new List<(Tex t, Vector3 c)>();
        for (int i = 0; i < 8; i++)
        {
            if (Ref(m, "#layer" + i) is not string r) break;
            if (Texture(r) is Tex t) layers.Add((t, tint(i)));
        }
        if (layers.Count == 0) return null;
        int w = layers.Max(l => l.t.W), h = layers.Max(l => l.t.H);
        var acc = new float[w * h * 4];
        foreach (var (t, c) in layers)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint p = t.Px[(y * t.H / h) * t.W + x * t.W / w];
                    float a = (p >> 24) / 255f;
                    if (a <= 0) continue;
                    int k = (y * w + x) * 4;
                    acc[k] = ((p >> 16) & 255) / 255f * c.X * a + acc[k] * (1 - a);
                    acc[k + 1] = ((p >> 8) & 255) / 255f * c.Y * a + acc[k + 1] * (1 - a);
                    acc[k + 2] = (p & 255) / 255f * c.Z * a + acc[k + 2] * (1 - a);
                    acc[k + 3] = a + acc[k + 3] * (1 - a);
                }
        var px = new uint[w * h];
        for (int i = 0; i < px.Length; i++)
        {
            float a = acc[i * 4 + 3];
            if (a <= 0) continue;
            px[i] = ((uint)Math.Round(a * 255) << 24) | (B(acc[i * 4] / a) << 16) | (B(acc[i * 4 + 1] / a) << 8) | B(acc[i * 4 + 2] / a);
        }
        return new Tex { W = w, H = h, Px = px };
    }

    /// <summary>A sprite fills the whole 16x16 slot, facing the viewer (the game extrudes it, but only its front shows here).</summary>
    static void Sprite(Scene sc, Tex t, Matrix4x4 view)
    {
        var m = Matrix4x4.CreateScale(1f / 16) * view;
        Add(sc, t, m, new(0, 16, 8.5f), new(0, 0, 8.5f), new(16, 16, 8.5f), new(0, 0), new(0, t.H), new(t.W, 0), One);
    }

    // ------------------------------------------------------------------ entity-model items

    void Special(Scene sc, JsonObject n, Matrix4x4 xf)
    {
        var sm = n["model"] as JsonObject;
        var baseModel = Resolve(S(n, "base") ?? "item/air");
        var view = xf * Display(n["gui"] as JsonObject ?? baseModel.Gui);
        int before = sc.Quads.Count;
        switch (Strip(S(sm, "type")))
        {
            case "chest": Chest(sc, view, Strip(S(sm, "texture") ?? "normal")); break;
            case "shulker_box": Shulker(sc, view, Strip(S(sm, "texture") ?? "shulker")); break;
            case "head": Head(sc, view, S(sm, "kind") ?? "skeleton"); break;
            case "player_head": Head(sc, view, "player"); break;
            case "banner": Banner(sc, view, S(sm, "color") ?? "white"); break;
            case "shield": Shield(sc, view); break;
            case "conduit": Box(sc, Texture("entity/conduit/base"), 32, 16, Px(view), 0, 0, -3, -3, -3, 6, 6, 6); break;
            case "decorated_pot": Pot(sc, view); break;
            case "copper_golem_statue": Golem(sc, xf, S(sm, "texture")); break;
        }
        if (sc.Quads.Count == before && Ref(baseModel, "#particle") is string p && Texture(p) is Tex t) Sprite(sc, t, Display(null));
    }

    static Matrix4x4 Px(Matrix4x4 view) => Matrix4x4.CreateScale(1f / 16) * view;

    /// <summary>A model part's pose: rotate (x, then y, then z) and move, in pixels.</summary>
    static Matrix4x4 Pose(float x, float y, float z, float xr = 0, float yr = 0, float zr = 0) =>
        Matrix4x4.CreateRotationX(xr) * Matrix4x4.CreateRotationY(yr) * Matrix4x4.CreateRotationZ(zr) * Matrix4x4.CreateTranslation(x, y, z);

    void Chest(Scene sc, Matrix4x4 view, string texture)
    {
        var t = Texture("entity/chest/" + texture) ?? Texture("entity/chest/normal");
        var m = Px(view);
        var lid = Pose(0, 9, 1) * m;
        Box(sc, t, 64, 64, m, 0, 19, 1, 0, 1, 14, 10, 14);
        Box(sc, t, 64, 64, lid, 0, 0, 1, 0, 0, 14, 5, 14);
        Box(sc, t, 64, 64, lid, 0, 0, 7, -2, 14, 2, 4, 1);
    }

    void Shulker(Scene sc, Matrix4x4 view, string texture)
    {
        var t = Texture("entity/shulker/" + texture) ?? Texture("entity/shulker/shulker");
        var m = Pose(0, 24, 0) * Px(view);
        Box(sc, t, 64, 64, m, 0, 28, -8, -8, -8, 16, 8, 16);
        Box(sc, t, 64, 64, m, 0, 0, -8, -16, -8, 16, 12, 16);
    }

    void Head(Scene sc, Matrix4x4 view, string kind)
    {
        var m = Px(view);
        if (kind == "dragon")
        {
            var t = Texture("entity/enderdragon/dragon");
            var head = Pose(0, -7.99f, 0) * m;
            Box(sc, t, 256, 256, head, 176, 44, -6, -1, -24, 12, 5, 16);
            Box(sc, t, 256, 256, head, 112, 30, -8, -8, -10, 16, 16, 16);
            Box(sc, t, 256, 256, head, 0, 0, -5, -12, -4, 2, 4, 6, mirror: true);
            Box(sc, t, 256, 256, head, 112, 0, -5, -3, -22, 2, 2, 4, mirror: true);
            Box(sc, t, 256, 256, head, 0, 0, 3, -12, -4, 2, 4, 6);
            Box(sc, t, 256, 256, head, 112, 0, 3, -3, -22, 2, 2, 4);
            Box(sc, t, 256, 256, Pose(0, 4, -8, 0.2f) * head, 176, 65, -6, 0, -16, 12, 4, 16);
            return;
        }
        if (kind == "piglin")
        {
            var t = Texture("entity/piglin/piglin");
            Box(sc, t, 64, 64, m, 0, 0, -5, -8, -4, 10, 8, 8);
            Box(sc, t, 64, 64, m, 31, 1, -2, -4, -5, 4, 4, 1);
            Box(sc, t, 64, 64, m, 2, 4, 2, -2, -5, 1, 2, 1);
            Box(sc, t, 64, 64, m, 2, 0, -3, -2, -5, 1, 2, 1);
            Box(sc, t, 64, 64, Pose(4.5f, -6, 0, 0, 0, -MathF.PI / 6) * m, 51, 6, 0, 0, -2, 1, 5, 4);
            Box(sc, t, 64, 64, Pose(-4.5f, -6, 0, 0, 0, MathF.PI / 6) * m, 39, 6, -1, 0, -2, 1, 5, 4);
            return;
        }
        var tex = kind switch
        {
            "skeleton" => Texture("entity/skeleton/skeleton"),
            "wither_skeleton" => Texture("entity/skeleton/wither_skeleton"),
            "zombie" => Texture("entity/zombie/zombie"),
            "creeper" => Texture("entity/creeper/creeper"),
            _ => Texture("entity/player/wide/steve") ?? Texture("entity/steve"),
        };
        if (tex == null) return;
        float th = 64f * tex.H / tex.W;   // mob heads use a 64x32 sheet, humanoid ones 64x64
        Box(sc, tex, 64, th, m, 0, 0, -4, -8, -4, 8, 8, 8);
        if (kind is "zombie" or "player") Box(sc, tex, 64, th, m, 32, 0, -4, -8, -4, 8, 8, 8, grow: 0.25f);
    }

    static readonly Dictionary<string, int> DyeColors = new()
    {
        ["white"] = 0xF9FFFE, ["orange"] = 0xF9801D, ["magenta"] = 0xC74EBD, ["light_blue"] = 0x3AB3DA, ["yellow"] = 0xFED83D,
        ["lime"] = 0x80C71F, ["pink"] = 0xF38BAA, ["gray"] = 0x474F52, ["light_gray"] = 0x9D9D97, ["cyan"] = 0x169C9C,
        ["purple"] = 0x8932B8, ["blue"] = 0x3C44AA, ["brown"] = 0x835432, ["green"] = 0x5E7C16, ["red"] = 0xB02E26, ["black"] = 0x1D1D21,
    };

    void Banner(Scene sc, Matrix4x4 view, string color)
    {
        var wood = Texture("entity/banner/banner_base") ?? Texture("entity/banner_base");
        var cloth = Texture("entity/banner/base");
        var m = Px(view);
        Box(sc, wood, 64, 64, m, 44, 0, -1, -42, -1, 2, 42, 2);
        Box(sc, wood, 64, 64, m, 0, 42, -10, -44, -1, 20, 2, 2);
        var flag = Pose(0, -44, 0) * m;
        Box(sc, wood, 64, 64, flag, 0, 0, -10, 0, -2, 20, 40, 1);
        Box(sc, cloth, 64, 64, flag, 0, 0, -10, 0, -2, 20, 40, 1, tint: Rgb(DyeColors.GetValueOrDefault(Strip(color), 0xF9FFFE)));
    }

    void Shield(Scene sc, Matrix4x4 view)
    {
        var t = Texture("entity/shield/shield_base_nopattern") ?? Texture("entity/shield_base_nopattern");
        var m = Px(view);
        Box(sc, t, 64, 64, m, 0, 0, -6, -11, -2, 12, 22, 1);
        Box(sc, t, 64, 64, m, 26, 0, -1, -3, -1, 2, 6, 6);
    }

    void Pot(Scene sc, Matrix4x4 view)
    {
        var b = Texture("entity/decorated_pot/decorated_pot_base");
        var side = Texture("entity/decorated_pot/decorated_pot_side");
        var m = Px(view);
        var neck = Pose(0, 37, 16, MathF.PI) * m;
        Box(sc, b, 32, 32, neck, 0, 0, 4, 17, 4, 8, 3, 8, grow: -0.1f);
        Box(sc, b, 32, 32, neck, 0, 5, 5, 20, 5, 6, 1, 6, grow: 0.2f);
        Box(sc, b, 32, 32, Pose(1, 16, 1) * m, -14, 13, 0, 0, 0, 14, 0, 14);
        Box(sc, b, 32, 32, Pose(1, 0, 1) * m, -14, 13, 0, 0, 0, 14, 0, 14);
        const float pi = MathF.PI;
        foreach (var pose in new[] { Pose(15, 16, 1, 0, 0, pi), Pose(1, 16, 1, 0, -pi / 2, pi), Pose(15, 16, 15, 0, pi / 2, pi), Pose(1, 16, 15, pi) })
            Box(sc, side, 16, 16, pose * m, 1, 0, 0, 0, 0, 14, 16, 0, northOnly: true);
    }

    /// <summary>A standing copper golem, put together from the boxes laid out on its texture (entity space: y down, face toward -z).</summary>
    void Golem(Scene sc, Matrix4x4 xf, string texture)
    {
        texture = Strip(texture);
        if (texture.StartsWith("textures/")) texture = texture[9..];
        if (texture.EndsWith(".png")) texture = texture[..^4];
        var t = Texture(texture) ?? Texture("entity/copper_golem/copper_golem");
        var gui = JsonNode.Parse("{\"rotation\":[30,45,0],\"translation\":[0,-2.5,0],\"scale\":[0.55,0.55,0.55]}") as JsonObject;
        var m = Matrix4x4.CreateScale(1f / 16) * xf * Display(gui);   // the item definition already turns entity space upright
        Box(sc, t, 64, 64, m, 0, 27, -4, 19, -2, 4, 5, 4);
        Box(sc, t, 64, 64, m, 16, 27, 0, 19, -2, 4, 5, 4);
        Box(sc, t, 64, 64, m, 0, 15, -4, 13, -3, 8, 6, 6);
        Box(sc, t, 64, 64, m, 36, 16, -7, 13, -2, 3, 10, 4);
        Box(sc, t, 64, 64, m, 50, 16, 4, 13, -2, 3, 10, 4);
        Box(sc, t, 64, 64, m, 0, 0, -4, 8, -5, 8, 5, 10);
        Box(sc, t, 64, 64, m, 56, 0, -1, 10, -7, 2, 3, 2);
        Box(sc, t, 64, 64, m, 37, 8, -1, 4, -1, 2, 4, 2);
        Box(sc, t, 64, 64, m, 37, 0, -2, 0, -2, 4, 4, 4);
    }

    /// <summary>One cuboid of an entity model, unwrapped on its texture exactly like the game's ModelPart.Cube.</summary>
    static void Box(Scene sc, Tex tex, float texW, float texH, Matrix4x4 m, float u, float v, float x, float y, float z,
        float dx, float dy, float dz, float grow = 0, bool mirror = false, bool northOnly = false, Vector3? tint = null)
    {
        if (tex == null) return;
        float x0 = x - grow, y0 = y - grow, z0 = z - grow, x1 = x + dx + grow, y1 = y + dy + grow, z1 = z + dz + grow;
        if (mirror) (x0, x1) = (x1, x0);
        Vector3 v0 = new(x0, y0, z0), v1 = new(x1, y0, z0), v2 = new(x1, y1, z0), v3 = new(x0, y1, z0);
        Vector3 v4 = new(x0, y0, z1), v5 = new(x1, y0, z1), v6 = new(x1, y1, z1), v7 = new(x0, y1, z1);
        float f4 = u, f5 = u + dz, f6 = u + dz + dx, f7 = u + dz + dx + dx, f8 = u + dz + dx + dz, f9 = u + dz + dx + dz + dx;
        float f10 = v, f11 = v + dz, f12 = v + dz + dy;
        float sx = tex.W / texW, sy = tex.H / texH;
        var tc = tint ?? One;
        void Poly(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u1, float v1_, float u2, float v2_)
        {
            Vector3[] p = { a, b, c, d };
            Vector2[] uv = { new(u2 * sx, v1_ * sy), new(u1 * sx, v1_ * sy), new(u1 * sx, v2_ * sy), new(u2 * sx, v2_ * sy) };
            if (mirror) { Array.Reverse(p); Array.Reverse(uv); }
            Add(sc, tex, m, p[0], p[1], p[3], uv[0], uv[1], uv[3], tc);
        }
        if (!northOnly)
        {
            Poly(v5, v4, v0, v1, f5, f10, f6, f11);   // down
            Poly(v2, v3, v7, v6, f6, f11, f7, f10);   // up
            Poly(v0, v4, v7, v3, f4, f11, f5, f12);   // west
        }
        Poly(v1, v0, v3, v2, f5, f11, f6, f12);       // north
        if (!northOnly)
        {
            Poly(v5, v1, v2, v6, f6, f11, f8, f12);   // east
            Poly(v4, v5, v6, v7, f8, f11, f9, f12);   // south
        }
    }

    static void Add(Scene sc, Tex tex, Matrix4x4 m, Vector3 p0, Vector3 p1, Vector3 p3, Vector2 t0, Vector2 t1, Vector2 t3, Vector3 tint)
    {
        float det = m.M11 * (m.M22 * m.M33 - m.M23 * m.M32) - m.M12 * (m.M21 * m.M33 - m.M23 * m.M31) + m.M13 * (m.M21 * m.M32 - m.M22 * m.M31);
        sc.Quads.Add(new Quad
        {
            P0 = Vector3.Transform(p0, m), P1 = Vector3.Transform(p1, m), P3 = Vector3.Transform(p3, m),
            T0 = t0, T1 = t1, T3 = t3, Tex = tex, Tint = tint, Flip = det < 0,
        });
    }

    // ------------------------------------------------------------------ tints

    Vector3 TintColor(JsonNode t)
    {
        string type = Strip(S(t, "type"));
        JsonNode v = type == "constant" ? t["value"] : t["default"];
        if (type is "grass" or "foliage" or "dry_foliage")
        {
            float temp = Math.Clamp(F(t["temperature"], 0.5f), 0, 1), rain = Math.Clamp(F(t["downfall"], 1), 0, 1) * temp;
            var map = Texture("colormap/" + (type == "grass" ? "grass" : type));
            if (map != null && map.W == 256 && map.H == 256) return Rgb((int)(map.Px[(int)((1 - rain) * 255) * 256 + (int)((1 - temp) * 255)] & 0xFFFFFF));
            return Rgb(type == "grass" ? 0x7CBD6B : 0x48B518);
        }
        if (v is JsonArray rgb && rgb.Count >= 3) return new(F(rgb[0], 1), F(rgb[1], 1), F(rgb[2], 1));
        return v is JsonValue jv && jv.TryGetValue(out double argb) ? Rgb((int)((long)argb & 0xFFFFFF)) : One;
    }

    static readonly Vector3 One = Vector3.One;
    static Vector3 Rgb(int c) => new(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);

    // ------------------------------------------------------------------ rasterizer

    // The game's GUI lights for 3D items (Lighting.setupFor3DItems): the top shows at full brightness, the left side ~80%, the right ~60%.
    static readonly Vector3 L0 = Vector3.Normalize(new(-0.2225f, 0.1715f, 0.9597f));
    static readonly Vector3 L1 = Vector3.Normalize(new(-0.2150f, 0.9718f, 0.0966f));

    byte[] Rasterize(Scene sc)
    {
        var col = new float[N * N * 4];
        var zb = new float[N * N];
        Array.Fill(zb, float.NegativeInfinity);
        var draws = new List<(Quad q, Vector2 s0, Vector2 e1, Vector2 e3, float det, float light, float depth)>();
        foreach (var q in sc.Quads)
        {
            var n = Vector3.Cross(q.P1 - q.P0, q.P3 - q.P0);
            if (q.Flip) n = -n;
            float len = n.Length();
            if (len < 1e-9f) continue;
            n /= len;
            if (n.Z <= 1e-4f) continue;                     // back face
            Vector2 Scr(Vector3 p) => new((0.5f + p.X) * N, (0.5f - p.Y) * N);
            var s0 = Scr(q.P0);
            Vector2 e1 = Scr(q.P1) - s0, e3 = Scr(q.P3) - s0;
            float det = e1.X * e3.Y - e1.Y * e3.X;
            if (MathF.Abs(det) < 1e-3f) continue;
            float light = MathF.Min(1f, 0.4f + 0.6f * (MathF.Max(0, Vector3.Dot(n, L0)) + MathF.Max(0, Vector3.Dot(n, L1))));
            draws.Add((q, s0, e1, e3, det, light, (q.P0.Z + q.P1.Z + q.P3.Z + (q.P1.Z + q.P3.Z - q.P0.Z)) / 4));
        }
        foreach (var d in draws) Draw(d.q, d.s0, d.e1, d.e3, d.det, d.light, true, col, zb);
        foreach (var d in draws.OrderBy(d => d.depth)) Draw(d.q, d.s0, d.e1, d.e3, d.det, d.light, false, col, zb);

        var rgba = new byte[Size * Size * 4];
        bool any = false;
        for (int oy = 0; oy < Size; oy++)
            for (int ox = 0; ox < Size; ox++)
            {
                float r = 0, g = 0, b = 0, a = 0;
                for (int sy = 0; sy < SS; sy++)
                    for (int sx = 0; sx < SS; sx++)
                    {
                        int i = ((oy * SS + sy) * N + ox * SS + sx) * 4;
                        r += col[i]; g += col[i + 1]; b += col[i + 2]; a += col[i + 3];
                    }
                if (a <= 0.001f) continue;
                any = true;
                int k = (oy * Size + ox) * 4;
                rgba[k] = (byte)B(r / a); rgba[k + 1] = (byte)B(g / a); rgba[k + 2] = (byte)B(b / a);
                rgba[k + 3] = (byte)Math.Round(a / (SS * SS) * 255);
            }
        return any ? Png(rgba, Size, Size) : null;
    }

    static void Draw(Quad q, Vector2 s0, Vector2 e1, Vector2 e3, float det, float light, bool opaquePass, float[] col, float[] zb)
    {
        const float E = 0.002f;
        float minX = Math.Min(Math.Min(s0.X, s0.X + e1.X), Math.Min(s0.X + e3.X, s0.X + e1.X + e3.X));
        float maxX = Math.Max(Math.Max(s0.X, s0.X + e1.X), Math.Max(s0.X + e3.X, s0.X + e1.X + e3.X));
        float minY = Math.Min(Math.Min(s0.Y, s0.Y + e1.Y), Math.Min(s0.Y + e3.Y, s0.Y + e1.Y + e3.Y));
        float maxY = Math.Max(Math.Max(s0.Y, s0.Y + e1.Y), Math.Max(s0.Y + e3.Y, s0.Y + e1.Y + e3.Y));
        int x0 = Math.Max(0, (int)MathF.Floor(minX)), x1 = Math.Min(N - 1, (int)MathF.Ceiling(maxX));
        int y0 = Math.Max(0, (int)MathF.Floor(minY)), y1 = Math.Min(N - 1, (int)MathF.Ceiling(maxY));
        float dz1 = q.P1.Z - q.P0.Z, dz3 = q.P3.Z - q.P0.Z;
        Vector2 dt1 = q.T1 - q.T0, dt3 = q.T3 - q.T0;
        var tex = q.Tex;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f - s0.X, py = y + 0.5f - s0.Y;
                float a = (px * e3.Y - py * e3.X) / det, b = (e1.X * py - e1.Y * px) / det;
                if (a < -E || a > 1 + E || b < -E || b > 1 + E) continue;
                int i = y * N + x;
                float z = q.P0.Z + a * dz1 + b * dz3;
                if (z < zb[i] - 1e-5f) continue;
                var t = q.T0 + a * dt1 + b * dt3;
                int tx = Math.Clamp((int)MathF.Floor(t.X), 0, tex.W - 1), ty = Math.Clamp((int)MathF.Floor(t.Y), 0, tex.H - 1);
                uint c = tex.Px[ty * tex.W + tx];
                uint alpha = c >> 24;
                if (alpha == 0 || (alpha >= 230) != opaquePass) continue;
                float r = ((c >> 16) & 255) / 255f * q.Tint.X * light, g = ((c >> 8) & 255) / 255f * q.Tint.Y * light, bl = (c & 255) / 255f * q.Tint.Z * light;
                int k = i * 4;
                if (opaquePass)
                {
                    col[k] = r; col[k + 1] = g; col[k + 2] = bl; col[k + 3] = 1; zb[i] = z;
                }
                else
                {
                    float af = alpha / 255f;
                    col[k] = r * af + col[k] * (1 - af); col[k + 1] = g * af + col[k + 1] * (1 - af);
                    col[k + 2] = bl * af + col[k + 2] * (1 - af); col[k + 3] = af + col[k + 3] * (1 - af);
                }
            }
    }

    // ------------------------------------------------------------------ files

    JsonObject ReadJson(string rel)
    {
        if (files.TryGetValue(rel, out var cached)) return cached;
        JsonObject o = null;
        string f = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(f))
        {
            try { o = JsonNode.Parse(File.ReadAllText(f), null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject; }
            catch { }
        }
        return files[rel] = o;
    }

    Tex Texture(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        path = Strip(path);
        if (textures.TryGetValue(path, out var cached)) return cached;
        Tex t = null;
        string f = Path.Combine(dir, "textures", path.Replace('/', Path.DirectorySeparatorChar) + ".png");
        if (!path.Contains("..") && File.Exists(f))
        {
            try
            {
                using var bmp = new Bitmap(f);
                int w = bmp.Width, h = bmp.Height;
                if ((path.StartsWith("block/") || path.StartsWith("item/")) && h > w && h % w == 0) h = w;   // animated strip: first frame
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var raw = new int[w * h];
                for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, raw, y * w, w);
                bmp.UnlockBits(data);
                t = new Tex { W = w, H = h, Px = MemoryMarshal.Cast<int, uint>(raw).ToArray() };
            }
            catch { }
        }
        return textures[path] = t;
    }

    // ------------------------------------------------------------------ PNG writer (RGBA, adaptive filters)

    static byte[] Png(byte[] rgba, int w, int h)
    {
        int stride = w * 4;
        var raw = new byte[h * (stride + 1)];
        var best = new byte[stride];
        var cand = new byte[stride];
        for (int y = 0; y < h; y++)
        {
            long bestScore = long.MaxValue;
            int bestFilter = 0;
            for (int f = 0; f < 5; f++)
            {
                long score = 0;
                for (int i = 0; i < stride; i++)
                {
                    int cur = rgba[y * stride + i];
                    int left = i >= 4 ? rgba[y * stride + i - 4] : 0;
                    int up = y > 0 ? rgba[(y - 1) * stride + i] : 0;
                    int ul = y > 0 && i >= 4 ? rgba[(y - 1) * stride + i - 4] : 0;
                    int pred = f switch { 1 => left, 2 => up, 3 => (left + up) >> 1, 4 => Paeth(left, up, ul), _ => 0 };
                    byte val = (byte)(cur - pred);
                    cand[i] = val;
                    score += val < 128 ? val : 256 - val;
                }
                if (score < bestScore) { bestScore = score; bestFilter = f; Array.Copy(cand, best, stride); }
            }
            raw[y * (stride + 1)] = (byte)bestFilter;
            Array.Copy(best, 0, raw, y * (stride + 1) + 1, stride);
        }
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk(ms, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.SmallestSize, true)) zs.Write(raw);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static void Chunk(Stream s, string type, byte[] data)
    {
        var head = new byte[8];
        BE(head, 0, data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head);
        s.Write(data);
        uint crc = 0xFFFFFFFF;
        for (int i = 4; i < 8; i++) crc = CrcTable[(crc ^ head[i]) & 255] ^ (crc >> 8);
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        var tail = new byte[4];
        BE(tail, 0, (int)~crc);
        s.Write(tail);
    }

    // ------------------------------------------------------------------ small JSON helpers

    static string Strip(string r) => (r ?? "").Replace("minecraft:", "");
    static uint B(float v) => (uint)Math.Clamp((int)Math.Round(v * 255), 0, 255);
    static float Rad(float deg) => deg * MathF.PI / 180f;
    static string S(JsonNode n, string key) => n is JsonObject o && o[key] is JsonValue v && v.TryGetValue(out string s) ? s : null;

    static float F(JsonNode n, float def)
    {
        if (n is not JsonValue v) return def;
        if (v.TryGetValue(out double d)) return (float)d;
        if (v.TryGetValue(out int i)) return i;
        return def;
    }

    static int I(JsonNode n, int def) => n is JsonValue v && v.TryGetValue(out double d) ? (int)d : def;

    static Vector3 V3(JsonNode n, float def) =>
        n is JsonArray a && a.Count >= 3 ? new(F(a[0], def), F(a[1], def), F(a[2], def)) : new(def, def, def);

    static float[] F4(JsonNode n) => n is JsonArray a && a.Count >= 4 ? new[] { F(a[0], 0), F(a[1], 0), F(a[2], 0), F(a[3], 0) } : null;

    static IEnumerable<string> Strings(JsonNode n) =>
        n is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue(out string s) ? s : null).Where(s => s != null)
        : n is JsonValue v1 && v1.TryGetValue(out string one) ? new[] { one } : Array.Empty<string>();
}
