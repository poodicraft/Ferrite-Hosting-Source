using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace McHost;

/// <summary>
/// Reads and changes add-on settings files for the featured add-on pages: YAML (most plugins), HOCON .conf (BlueMap,
/// LuckPerms on mod loaders), .properties (Simple Voice Chat) and JSON (spark). A change keeps the file's comments and
/// layout - only the changed values are rewritten - and a change that would break the file is refused.
/// </summary>
public static class AddonConfig
{
    public sealed class Edit
    {
        public string[] Path;
        public JsonNode Value;
        public bool Remove;
    }

    static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly Regex IntRx = new(@"^[-+]?\d+$"), FloatRx = new(@"^[-+]?(\d+\.\d*|\.\d+|\d+)([eE][-+]?\d+)?$");

    // ------------------------------------------------------------------ API

    static string Full(ServerInstance s, string rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) throw new UserException("No file was given.");
        return Util.SafeJoin(s.Folder, rel);
    }

    static string Short(Exception ex) => ex.Message.Length > 220 ? ex.Message[..220] + "..." : ex.Message;

    public static object ReadFile(ServerInstance s, string rel)
    {
        string path = Full(s, rel);
        if (!File.Exists(path)) return new { exists = false, values = new JsonObject() };
        try { return new { exists = true, values = Parse(path, File.ReadAllText(path)) }; }
        catch (Exception ex) { return new { exists = true, values = new JsonObject(), error = "This file has a mistake in it: " + Short(ex) }; }
    }

    /// <summary>Every settings file in a folder (warps, claims, map settings...).</summary>
    public static object ReadDir(ServerInstance s, string rel, string ext)
    {
        string dir = Full(s, rel);
        var files = new List<object>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => string.IsNullOrEmpty(ext) || f.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(1000))
            {
                try { files.Add(new { name = Path.GetFileName(f), values = Parse(f, File.ReadAllText(f)) }); }
                catch (Exception ex) { files.Add(new { name = Path.GetFileName(f), values = new JsonObject(), error = Short(ex) }); }
            }
        return new { exists = Directory.Exists(dir), files };
    }

    public static object Apply(ServerInstance s, string rel, JsonArray edits, bool create)
    {
        string path = Full(s, rel);
        bool exists = File.Exists(path);
        if (!exists && !create) throw new UserException("This add-on hasn't made its settings file yet. Start the server once, then try again.");
        var list = new List<Edit>();
        foreach (var e in edits ?? new JsonArray())
        {
            if (e is not JsonObject o) continue;
            string[] p = o["path"] is JsonArray a ? a.Select(x => x?.ToString() ?? "").ToArray() : o.Str("path")?.Split('.');
            if (p == null || p.Length == 0 || p.Any(x => x.Length == 0)) throw new UserException("A setting without a name can't be changed.");
            list.Add(new Edit { Path = p, Value = o["value"]?.DeepClone(), Remove = o["remove"]?.GetValueKind() == JsonValueKind.True });
        }
        string text = exists ? File.ReadAllText(path) : "";
        string result = Change(path, text, list);
        if (result != text) Util.WriteAllTextAtomic(path, result);
        return new { values = Parse(path, result) };
    }

    static string Kind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".yml" or ".yaml" => "yaml",
        ".conf" or ".hocon" => "hocon",
        ".properties" => "props",
        ".json" => "json",
        _ => throw new UserException("This kind of file can't be changed here."),
    };

    public static JsonNode Parse(string path, string text) => Kind(path) switch
    {
        "yaml" => Yaml.ToJson(Yaml.Root(text)) as JsonObject ?? new JsonObject(),
        "hocon" => new Hocon(text).Root,
        "props" => Props(text),
        _ => string.IsNullOrWhiteSpace(text) ? new JsonObject() : Json.Parse(text),
    };

    static string Change(string path, string text, List<Edit> edits)
    {
        string kind = Kind(path);
        foreach (var e in edits)
            text = kind switch
            {
                "yaml" => Yaml.Change(text, e),
                "hocon" => Hocon.Change(text, e),
                "props" => PropsChange(text, e),
                _ => JsonChange(text, e),
            };
        // Refuse a change that would leave the file unreadable for the add-on, or that didn't land where it should.
        JsonNode values;
        try { values = Parse(path, text); }
        catch (Exception ex) { throw new UserException("That change would break the settings file, so it wasn't saved (" + Short(ex) + ")."); }
        for (int i = 0; i < edits.Count; i++)
        {
            var e = edits[i];
            if (e.Value is JsonObject or JsonArray) continue;
            if (edits.Skip(i + 1).Any(l => Prefix(l.Path, e.Path) || Prefix(e.Path, l.Path))) continue;
            var got = Lookup(values, e.Path, out bool found);
            if (e.Remove ? found : !found || Canon(got) != Canon(e.Value))
                throw new UserException($"Couldn't change \"{string.Join(".", e.Path)}\" in this file, so nothing was saved.");
        }
        return text;
    }

    static bool Prefix(string[] a, string[] of) => a.Length <= of.Length && a.SequenceEqual(of.Take(a.Length));

    static JsonNode Lookup(JsonNode n, string[] path, out bool found)
    {
        found = false;
        foreach (var p in path)
        {
            if (n is JsonArray a && int.TryParse(p, out int ix) && ix >= 0 && ix < a.Count) { n = a[ix]; continue; }
            if (n is not JsonObject o || !o.ContainsKey(p)) return null;
            n = o[p];
        }
        found = true;
        return n;
    }

    /// <summary>Loose comparison text: "48.0", 48 and "48" are the same; so are true and "true".</summary>
    static string Canon(JsonNode v)
    {
        if (v == null) return "";
        switch (v.GetValueKind())
        {
            case JsonValueKind.True: return "true";
            case JsonValueKind.False: return "false";
            case JsonValueKind.Number: return double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
            case JsonValueKind.String:
                string s = v.GetValue<string>();
                return FloatRx.IsMatch(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d.ToString("R", CultureInfo.InvariantCulture) : s;
            default: return v.ToJsonString();
        }
    }

    static string Nl(string text) => text.Contains("\r\n") ? "\r\n" : "\n";
    static int LineStartOf(string t, int idx) => idx <= 0 ? 0 : t.LastIndexOf('\n', Math.Min(idx, t.Length) - 1) + 1;
    static int LineEndAfter(string t, int idx) { int n = t.IndexOf('\n', Math.Clamp(idx, 0, t.Length)); return n < 0 ? t.Length : n + 1; }

    static JsonNode Nest(string[] p, int from, JsonNode v)
    {
        v = v?.DeepClone();
        for (int i = p.Length - 1; i >= from; i--) v = new JsonObject { [p[i]] = v };
        return v;
    }

    public static void JsonSet(JsonNode root, string[] path, JsonNode value, bool remove)
    {
        var cur = root as JsonObject ?? throw new UserException("This file isn't a list of settings.");
        for (int i = 0; i < path.Length - 1; i++)
        {
            var next = cur[path[i]] as JsonObject;
            if (next == null)
            {
                if (remove) return;
                next = new JsonObject();
                cur[path[i]] = next;
            }
            cur = next;
        }
        if (remove) cur.Remove(path[^1]);
        else cur[path[^1]] = value?.DeepClone();
    }

    static JsonNode Typed(string v)
    {
        if (v is "true" or "false") return v == "true";
        // whole numbers too big for JavaScript (world seeds) stay text, so the app shows them exactly
        if (IntRx.IsMatch(v) && long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return Math.Abs(l) > 9007199254740991L ? v : l;
        if (FloatRx.IsMatch(v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        return v;
    }

    // ------------------------------------------------------------------ .properties

    /// <summary>The settings in a .properties file, read the Java way: "\:" means ":", "\\" means "\", and a line
    /// that ends with "\" goes on on the next line. first/last = the lines the setting uses.</summary>
    static List<(string key, string value, int first, int last)> PropLines(List<string> lines)
    {
        var res = new List<(string key, string value, int first, int last)>();
        for (int i = 0; i < lines.Count; i++)
        {
            string tl = lines[i].TrimStart();
            if (tl.Length == 0 || tl[0] is '#' or '!') continue;
            int first = i;
            var sb = new StringBuilder(tl);
            while (GoesOn(sb) && i + 1 < lines.Count) { sb.Length--; sb.Append(lines[++i].TrimStart()); }
            string l = sb.ToString();
            int k = 0;
            var key = new StringBuilder();
            while (k < l.Length && l[k] is not ('=' or ':') && !char.IsWhiteSpace(l[k]))
            {
                if (l[k] == '\\' && k + 1 < l.Length) { key.Append(UnescapeAt(l, ref k)); continue; }
                key.Append(l[k++]);
            }
            while (k < l.Length && char.IsWhiteSpace(l[k])) k++;
            if (k < l.Length && l[k] is '=' or ':') k++;
            while (k < l.Length && char.IsWhiteSpace(l[k])) k++;
            var val = new StringBuilder();
            while (k < l.Length)
            {
                if (l[k] == '\\' && k + 1 < l.Length) { val.Append(UnescapeAt(l, ref k)); continue; }
                val.Append(l[k++]);
            }
            res.Add((key.ToString(), val.ToString(), first, i));
        }
        return res;
    }

    static bool GoesOn(StringBuilder sb)
    {
        int n = 0;
        for (int j = sb.Length - 1; j >= 0 && sb[j] == '\\'; j--) n++;
        return n % 2 == 1;
    }

    /// <summary>Reads the escape at s[k] (a backslash) and moves past it.</summary>
    static string UnescapeAt(string s, ref int k)
    {
        char x = s[k + 1];
        k += 2;
        switch (x)
        {
            case 't': return "\t";
            case 'n': return "\n";
            case 'r': return "\r";
            case 'f': return "\f";
            case 'u' when k + 4 <= s.Length && int.TryParse(s.AsSpan(k, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code):
                k += 4;
                return ((char)code).ToString();
            default: return x.ToString();
        }
    }

    static string PropEscape(string v, bool isKey = false)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < v.Length; i++)
        {
            char c = v[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case ' ' when i == 0 || isKey: sb.Append("\\ "); break;
                case '=' or ':' when isKey: sb.Append('\\').Append(c); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    static JsonObject Props(string text)
    {
        var o = new JsonObject();
        foreach (var p in PropLines(text.Split('\n').Select(l => l.TrimEnd('\r')).ToList())) o[p.key] = Typed(p.value);
        return o;
    }

    static string PropsChange(string text, Edit e)
    {
        if (e.Path.Length != 1) throw new UserException("Settings in this file have simple names.");
        string key = e.Path[0], nl = Nl(text);
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        var hit = PropLines(lines).LastOrDefault(p => p.key == key);   // the last one counts, like in Java
        bool found = hit.key != null;
        if (e.Remove) { if (found) lines.RemoveRange(hit.first, hit.last - hit.first + 1); }
        else
        {
            string v = e.Value == null ? "" : e.Value.GetValueKind() switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.String => PropEscape(e.Value.GetValue<string>()),
                _ => e.Value.ToJsonString(),
            };
            // 48.0 stays a decimal number
            if (found && e.Value?.GetValueKind() == JsonValueKind.Number && hit.value.Contains('.') && FloatRx.IsMatch(hit.value) && IntRx.IsMatch(v)) v += ".0";
            string line = PropEscape(key, isKey: true) + "=" + v;
            if (found)
            {
                lines.RemoveRange(hit.first, hit.last - hit.first + 1);
                lines.Insert(hit.first, line);
            }
            else lines.Add(line);
        }
        return string.Join(nl, lines) + nl;
    }

    // ------------------------------------------------------------------ JSON

    static string JsonChange(string text, Edit e)
    {
        var root = string.IsNullOrWhiteSpace(text) ? new JsonObject() : Json.Parse(text);
        JsonSet(root, e.Path, e.Value, e.Remove);
        return root.ToJsonString(Pretty) + "\n";
    }

    // ------------------------------------------------------------------ YAML

    static class Yaml
    {
        sealed class Hit { public YamlNode Key; public YamlNode Value; public YamlMappingNode Parent; }

        public static YamlNode Root(string text)
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(text));
            return ys.Documents.Count > 0 ? ys.Documents[0].RootNode : null;
        }

        public static JsonNode ToJson(YamlNode n)
        {
            switch (n)
            {
                case YamlMappingNode m:
                    var o = new JsonObject();
                    foreach (var kv in m.Children) o[KeyOf(kv.Key)] = ToJson(kv.Value);
                    return o;
                case YamlSequenceNode q:
                    var a = new JsonArray();
                    foreach (var c in q.Children) a.Add(ToJson(c));
                    return a;
                case YamlScalarNode sc:
                    string v = sc.Value ?? "";
                    if (sc.Style != ScalarStyle.Plain) return v;
                    if (v is "true" or "True" or "TRUE") return true;
                    if (v is "false" or "False" or "FALSE") return false;
                    if (v is "" or "~" or "null" or "Null" or "NULL") return null;
                    return Typed(v);
                default: return null;
            }
        }

        static string KeyOf(YamlNode k) => k is YamlScalarNode sc ? sc.Value ?? "" : k.ToString();

        static bool IsEmpty(YamlNode n) => n is YamlScalarNode sc && sc.Style == ScalarStyle.Plain && string.IsNullOrEmpty(sc.Value) && sc.End.Index <= sc.Start.Index;

        /// <summary>Index of the last character that belongs to a node.</summary>
        static int LastIndex(YamlNode n)
        {
            switch (n)
            {
                case YamlMappingNode m when m.Style != MappingStyle.Flow && m.Children.Count > 0:
                    var last = m.Children.Last();
                    return EntryLast(last.Key, last.Value);
                case YamlSequenceNode q when q.Style != SequenceStyle.Flow && q.Children.Count > 0:
                    var lc = q.Children.Last();
                    return IsEmpty(lc) ? (int)lc.Start.Index : LastIndex(lc);
                default:
                    return Math.Max((int)n.Start.Index, (int)n.End.Index - 1);
            }
        }

        static int EntryLast(YamlNode key, YamlNode value) => IsEmpty(value) ? (int)key.End.Index : LastIndex(value);

        static bool LineSafe(string t, Hit h)
        {
            if (h.Parent.Style == MappingStyle.Flow) return false;
            for (int i = LineStartOf(t, (int)h.Key.Start.Index); i < h.Key.Start.Index; i++)
                if (t[i] != ' ') return false;
            return true;
        }

        public static string Change(string text, Edit e)
        {
            var root = Root(text);
            string nl = Nl(text);
            if (root != null && root is not YamlMappingNode && !IsEmpty(root)) throw new UserException("This file isn't a list of settings.");
            var hits = new List<Hit>();
            var m = root as YamlMappingNode;
            while (m != null && hits.Count < e.Path.Length)
            {
                Hit h = null;
                foreach (var kv in m.Children)
                    if (kv.Key is YamlScalarNode k && k.Value == e.Path[hits.Count]) { h = new Hit { Key = k, Value = kv.Value, Parent = m }; break; }
                if (h == null) break;
                hits.Add(h);
                m = hits.Count < e.Path.Length ? h.Value as YamlMappingNode : null;
            }
            bool full = hits.Count == e.Path.Length;
            if (!full && e.Remove) return text;
            if (full && !e.Remove && hits[^1].Value is YamlScalarNode sc && !IsEmpty(sc) && sc.Style is not (ScalarStyle.Literal or ScalarStyle.Folded)
                && e.Value is not (JsonObject or JsonArray))
                return text[..(int)sc.Start.Index] + Scalar(e.Value, sc) + text[(int)sc.End.Index..];
            if (full && LineSafe(text, hits[^1]))
                return e.Remove ? RemoveEntry(text, hits[^1]) : ReplaceEntry(text, hits[^1], e.Value, nl);
            if (!full && m != null && m.Style != MappingStyle.Flow && m.Children.Count > 0)
                return InsertEntry(text, m, e.Path[hits.Count], Nest(e.Path, hits.Count + 1, e.Value), nl);
            if (!full && hits.Count == 0 && (root == null || IsEmpty(root)))
            {
                string pre = text.Length > 0 && !text.EndsWith('\n') ? nl : "";
                return text + pre + KeyText(e.Path[0]) + ":" + EmitValue(Nest(e.Path, 1, e.Value), 0, nl);
            }
            // The change is inside a {flow} mapping or under a plain value: rewrite the nearest entry that has its own lines.
            for (int k = hits.Count - (full ? 2 : 1); k >= 0; k--)
            {
                if (!LineSafe(text, hits[k])) continue;
                var data = ToJson(hits[k].Value) as JsonObject ?? new JsonObject();
                JsonSet(data, e.Path[(k + 1)..], e.Value, e.Remove);
                return ReplaceEntry(text, hits[k], data, nl);
            }
            var all = ToJson(root) as JsonObject ?? new JsonObject();
            JsonSet(all, e.Path, e.Value, e.Remove);
            var sb = new StringBuilder();
            foreach (var (k, v) in all) sb.Append(KeyText(k)).Append(':').Append(EmitValue(v, 0, nl));
            return sb.ToString();
        }

        static string ReplaceEntry(string t, Hit h, JsonNode value, string nl)
        {
            int start = LineStartOf(t, (int)h.Key.Start.Index);
            int end = LineEndAfter(t, EntryLast(h.Key, h.Value));
            int indent = (int)h.Key.Start.Index - start;
            string keyText = t[(int)h.Key.Start.Index..(int)h.Key.End.Index];
            return t[..start] + new string(' ', indent) + keyText + ":" + EmitValue(value, indent, nl) + t[end..];
        }

        static string RemoveEntry(string t, Hit h)
        {
            int start = LineStartOf(t, (int)h.Key.Start.Index);
            int end = LineEndAfter(t, EntryLast(h.Key, h.Value));
            return t[..start] + t[end..];
        }

        static string InsertEntry(string t, YamlMappingNode m, string key, JsonNode value, string nl)
        {
            var first = m.Children.First().Key;
            var last = m.Children.Last();
            int indent = (int)first.Start.Index - LineStartOf(t, (int)first.Start.Index);
            int at = LineEndAfter(t, EntryLast(last.Key, last.Value));
            string pre = at > 0 && t[at - 1] != '\n' ? nl : "";
            return t.Insert(at, pre + new string(' ', indent) + KeyText(key) + ":" + EmitValue(value, indent, nl));
        }

        /// <summary>The text after "key:" - " value" for a single value, or the nested lines of a section/list.</summary>
        static string EmitValue(JsonNode v, int indent, string nl)
        {
            var sb = new StringBuilder();
            Emit(sb, v, indent, nl);
            return sb.ToString();
        }

        static void Emit(StringBuilder sb, JsonNode v, int indent, string nl)
        {
            if (v is JsonObject o)
            {
                if (o.Count == 0) { sb.Append(" {}").Append(nl); return; }
                sb.Append(nl);
                foreach (var (k, c) in o)
                {
                    sb.Append(' ', indent + 2).Append(KeyText(k)).Append(':');
                    Emit(sb, c, indent + 2, nl);
                }
            }
            else if (v is JsonArray a)
            {
                if (a.Count == 0) { sb.Append(" []").Append(nl); return; }
                sb.Append(nl);
                foreach (var c in a)
                {
                    sb.Append(' ', indent + 2).Append('-');
                    if (c is JsonObject co && co.Count > 0)
                    {
                        bool first = true;
                        foreach (var (k, cc) in co)
                        {
                            if (first) { sb.Append(' '); first = false; } else sb.Append(' ', indent + 4);
                            sb.Append(KeyText(k)).Append(':');
                            Emit(sb, cc, indent + 4, nl);
                        }
                    }
                    else if (c is JsonArray ca && ca.Count > 0) sb.Append(' ').Append(Flow(ca)).Append(nl);
                    else Emit(sb, c, indent + 2, nl);
                }
            }
            else sb.Append(' ').Append(Scalar(v, null)).Append(nl);
        }

        static string Flow(JsonNode v) => v switch
        {
            JsonArray a => "[" + string.Join(", ", a.Select(Flow)) + "]",
            JsonObject o => "{" + string.Join(", ", o.Select(kv => KeyText(kv.Key) + ": " + Flow(kv.Value))) + "}",
            _ => v != null && v.GetValueKind() == JsonValueKind.String && Regex.IsMatch(v.GetValue<string>(), @"[,\[\]{}]")
                ? "'" + v.GetValue<string>().Replace("'", "''") + "'" : Scalar(v, null),
        };

        static readonly Regex Special = new(@"^(?:true|false|yes|no|on|off|null|~|[-+]?(?:\d[\d_]*(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?|0x[0-9a-f]+|0o[0-7]+|[-+]?\.inf|\.nan)$", RegexOptions.IgnoreCase);

        static bool NeedsQuote(string s) => s.Length == 0 || s != s.Trim() || Special.IsMatch(s) || "-?:,[]{}#&*!|>'\"%@`".IndexOf(s[0]) >= 0
                                            || s.Contains(": ") || s.Contains(" #") || s.EndsWith(':') || s.Contains('\t');

        static string KeyText(string k) => NeedsQuote(k) ? "'" + k.Replace("'", "''") + "'" : k;

        /// <summary>A value written the way YAML reads it back the same: text that looks like a number or true/false gets quotes.</summary>
        static string Scalar(JsonNode v, YamlScalarNode old)
        {
            if (v == null) return "null";
            switch (v.GetValueKind())
            {
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Number:
                    string n = v.ToJsonString();
                    // 1.0 stays a decimal number (some add-ons insist on it)
                    if (old is { Style: ScalarStyle.Plain } && FloatRx.IsMatch(old.Value ?? "") && !IntRx.IsMatch(old.Value ?? "") && IntRx.IsMatch(n)) n += ".0";
                    return n;
                case JsonValueKind.String:
                    string s = v.GetValue<string>();
                    var style = old?.Style ?? ScalarStyle.Any;
                    if (style == ScalarStyle.DoubleQuoted || s.Any(ch => ch < ' ' || ch is '\u0085' or '\u2028' or '\u2029')) return JsonSerializer.Serialize(s, Compact);
                    if (style == ScalarStyle.SingleQuoted || NeedsQuote(s)) return "'" + s.Replace("'", "''") + "'";
                    return s;
                default: return Flow(v);
            }
        }
    }

    // ------------------------------------------------------------------ HOCON (.conf)

    sealed class Hocon
    {
        readonly string t;
        int i;
        public readonly JsonObject Root;
        /// <summary>Where each value's text is ("a\u0001b" = a.b).</summary>
        readonly Dictionary<string, (int s, int e)> span = new();
        /// <summary>The braces around each section ("" = the whole file, -1 when it has no braces).</summary>
        readonly Dictionary<string, (int open, int close)> obj = new();

        public Hocon(string text)
        {
            t = text;
            Skip(true);
            if (i < t.Length && t[i] == '{')
            {
                int open = i++;
                Root = Body("");
                Expect('}');
                obj[""] = (open, i - 1);
            }
            else { Root = Body(""); obj[""] = (-1, -1); }
            Skip(true);
            if (i < t.Length) throw new FormatException($"Unexpected '{t[i]}' on line {Line(i)}");
        }

        int Line(int at) => t.Take(Math.Min(at, t.Length)).Count(c => c == '\n') + 1;

        void Expect(char c)
        {
            Skip(true);
            if (i >= t.Length || t[i] != c) throw new FormatException($"Expected '{c}' on line {Line(i)}");
            i++;
        }

        void Skip(bool newlines)
        {
            while (i < t.Length)
            {
                char c = t[i];
                if (c == '\n' ? newlines : char.IsWhiteSpace(c) || c == '\uFEFF') { i++; continue; }
                if (c == '#' || c == '/' && i + 1 < t.Length && t[i + 1] == '/') { while (i < t.Length && t[i] != '\n') i++; continue; }
                break;
            }
        }

        bool Comment(int at) => t[at] == '#' || t[at] == '/' && at + 1 < t.Length && t[at + 1] == '/';

        JsonObject Body(string path)
        {
            var o = new JsonObject();
            while (true)
            {
                Skip(true);
                while (i < t.Length && t[i] == ',') { i++; Skip(true); }
                if (i >= t.Length || t[i] == '}') return o;
                if (string.CompareOrdinal(t, i, "include ", 0, 8) == 0) { while (i < t.Length && t[i] != '\n') i++; continue; }
                string key;
                if (t[i] == '"') key = Quoted();
                else
                {
                    int s = i;
                    while (i < t.Length && !char.IsWhiteSpace(t[i]) && t[i] is not (':' or '=' or '{' or '}' or ',') && !Comment(i)) i++;
                    if (i == s) throw new FormatException($"Unexpected '{t[i]}' on line {Line(i)}");
                    key = t[s..i];
                }
                Skip(false);
                if (i < t.Length && t[i] is ':' or '=') { i++; Skip(false); }
                else if (i >= t.Length || t[i] != '{') throw new FormatException($"Expected ':' after \"{key}\" on line {Line(i)}");
                o[key] = Value(path.Length == 0 ? key : path + "\u0001" + key);
            }
        }

        JsonNode Value(string p)
        {
            if (i >= t.Length || t[i] == '\n') throw new FormatException($"A setting has no value on line {Line(i)}");
            int s = i;
            JsonNode v;
            if (t[i] == '{')
            {
                i++;
                v = Body(p);
                Expect('}');
                obj[p] = (s, i - 1);
            }
            else if (t[i] == '[')
            {
                i++;
                var a = new JsonArray();
                while (true)
                {
                    Skip(true);
                    while (i < t.Length && t[i] == ',') { i++; Skip(true); }
                    if (i >= t.Length) throw new FormatException("A list is missing its ']'");
                    if (t[i] == ']') { i++; break; }
                    a.Add(Value(p + "\u0001" + a.Count));
                }
                v = a;
            }
            else if (t[i] == '"')
            {
                if (string.CompareOrdinal(t, i, "\"\"\"", 0, 3) == 0)
                {
                    int e = t.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                    if (e < 0) throw new FormatException("A text value isn't closed");
                    v = t[(i + 3)..e];
                    i = e + 3;
                }
                else v = Quoted();
            }
            else
            {
                while (i < t.Length && t[i] is not ('\n' or ',' or '}' or ']') && !Comment(i)) i++;
                int e = i;
                while (e > s && char.IsWhiteSpace(t[e - 1])) e--;
                span[p] = (s, e);
                string raw = t[s..e];
                return raw == "null" ? null : Typed(raw);
            }
            span[p] = (s, i);
            return v;
        }

        string Quoted()
        {
            var sb = new StringBuilder();
            i++;
            while (true)
            {
                if (i >= t.Length || t[i] == '\n') throw new FormatException($"A text value isn't closed with \" on line {Line(i)}");
                char c = t[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char x = i < t.Length ? t[i++] : '\\';
                switch (x)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u' when i + 4 <= t.Length: sb.Append((char)Convert.ToInt32(t.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(x); break;
                }
            }
        }

        static string Text(JsonNode v) => v == null ? "null" : v.GetValueKind() switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => v.ToJsonString(),
            _ => v.ToJsonString(Compact),   // strings, lists and sections are written as JSON, which HOCON reads too
        };

        static string KeyText(string k) => Regex.IsMatch(k, "^[A-Za-z0-9_-]+$") ? k : JsonSerializer.Serialize(k, Compact);

        public static string Change(string text, Edit e)
        {
            var h = new Hocon(text);
            string nl = Nl(text);
            if (e.Remove) throw new UserException("Settings can't be removed from this file here, only changed.");
            if (h.span.TryGetValue(string.Join("\u0001", e.Path), out var sp))
                return text[..sp.s] + Text(e.Value) + text[sp.e..];
            // the deepest section that exists along the path
            int depth = e.Path.Length - 1;
            while (depth > 0 && !h.obj.ContainsKey(string.Join("\u0001", e.Path[..depth])))
            {
                // a plain value stands where a section is needed: replace it with the section
                if (h.span.TryGetValue(string.Join("\u0001", e.Path[..depth]), out var plain))
                    return text[..plain.s] + Text(Nest(e.Path, depth, e.Value)) + text[plain.e..];
                depth--;
            }
            var (open, close) = h.obj[string.Join("\u0001", e.Path[..depth])];
            string entry = KeyText(e.Path[depth]) + ": " + Text(Nest(e.Path, depth + 1, e.Value));
            if (open < 0)
            {
                string pre = text.Length > 0 && !text.EndsWith('\n') ? nl : "";
                return text + pre + entry + nl;
            }
            int ls = LineStartOf(text, close);
            if (text[ls..close].Trim().Length == 0)
            {
                int ols = LineStartOf(text, open), ind = 0;
                while (ols + ind < text.Length && text[ols + ind] == ' ') ind++;
                return text.Insert(ls, new string(' ', ind + 2) + entry + nl);
            }
            string before = text[..close].TrimEnd();
            return before + (before.EndsWith('{') ? " " : ", ") + entry + " " + text[close..];
        }
    }

    // ------------------------------------------------------------------ LuckPerms (its data lives in a database)

    static readonly SemaphoreSlim LpLock = new(1, 1);

    /// <summary>All LuckPerms groups, tracks and players, read with LuckPerms' own export (the same in every language).</summary>
    public static async Task<JsonNode> LuckPermsAsync(ServerInstance s)
    {
        if (!s.IsRunning) throw new UserException("Start the server to manage LuckPerms groups.");
        // LuckPerms writes exports to its data folder: plugins/LuckPerms on plugin servers, mods/luckperms on Fabric
        // (its settings are in config/luckperms there), so look in every place it can be.
        var dirs = new[] { "plugins/LuckPerms", "mods/luckperms", "config/luckperms", "luckperms" }.Select(d => Util.SafeJoin(s.Folder, d)).Where(Directory.Exists).ToList();
        if (dirs.Count == 0) throw new UserException("LuckPerms hasn't started on this server yet.");
        await LpLock.WaitAsync();
        try
        {
            var files = dirs.Select(d => Path.Combine(d, "ferrite-export.json.gz")).ToList();
            foreach (var f in files) { try { File.Delete(f); } catch { } }
            await s.RunCommandAsync("lp export ferrite-export", echo: false);
            for (int i = 0; i < 150; i++)
            {
                await Task.Delay(100);
                foreach (var file in files)
                {
                    if (!File.Exists(file)) continue;
                    try
                    {
                        JsonNode j;
                        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                            j = JsonNode.Parse(gz);
                        try { File.Delete(file); } catch { }
                        return j;
                    }
                    catch { /* still being written */ }
                }
            }
            throw new UserException("LuckPerms didn't answer. Check the console for errors.");
        }
        finally { LpLock.Release(); }
    }

    // ------------------------------------------------------------------ featured add-ons' pictures and download counts

    static JsonObject metaCache;
    static string metaKey;
    static DateTime metaAt;

    public static async Task<JsonObject> FeaturedMetaAsync(string[] slugs)
    {
        slugs = slugs.Where(x => Regex.IsMatch(x, "^[a-z0-9_-]{1,64}$")).Distinct().Take(40).ToArray();
        string key = string.Join(",", slugs);
        if (metaCache != null && metaKey == key && DateTime.UtcNow - metaAt < TimeSpan.FromHours(6)) return metaCache;
        string url = "https://api.modrinth.com/v2/projects?ids=" + Uri.EscapeDataString(new JsonArray(slugs.Select(x => (JsonNode)x).ToArray()).ToJsonString());
        var res = new JsonObject();
        foreach (var p in (await Util.GetJsonAsync(url, timeoutSec: 20)).AsArray())
            res[p.Str("slug")] = new JsonObject
            {
                ["id"] = p.Str("id"),
                ["title"] = p.Str("title"),
                ["icon"] = p.Str("icon_url"),
                ["downloads"] = p["downloads"]?.GetValue<long>() ?? 0,
                ["description"] = p.Str("description"),
            };
        metaCache = res;
        metaKey = key;
        metaAt = DateTime.UtcNow;
        return res;
    }
}
