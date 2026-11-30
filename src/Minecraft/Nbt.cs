using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McHost.Nbt;

public enum TagType : byte { End = 0, Byte = 1, Short = 2, Int = 3, Long = 4, Float = 5, Double = 6, ByteArray = 7, String = 8, List = 9, Compound = 10, IntArray = 11, LongArray = 12 }

public abstract class Tag
{
    public abstract TagType Type { get; }
    public virtual double? Number => null;
    public override string ToString() => Snbt.Write(this);
}

public sealed class ByteTag : Tag { public sbyte V; public ByteTag(sbyte v) { V = v; } public override TagType Type => TagType.Byte; public override double? Number => V; }
public sealed class ShortTag : Tag { public short V; public ShortTag(short v) { V = v; } public override TagType Type => TagType.Short; public override double? Number => V; }
public sealed class IntTag : Tag { public int V; public IntTag(int v) { V = v; } public override TagType Type => TagType.Int; public override double? Number => V; }
public sealed class LongTag : Tag { public long V; public LongTag(long v) { V = v; } public override TagType Type => TagType.Long; public override double? Number => V; }
public sealed class FloatTag : Tag { public float V; public FloatTag(float v) { V = v; } public override TagType Type => TagType.Float; public override double? Number => V; }
public sealed class DoubleTag : Tag { public double V; public DoubleTag(double v) { V = v; } public override TagType Type => TagType.Double; public override double? Number => V; }
public sealed class StringTag : Tag { public string V; public StringTag(string v) { V = v ?? ""; } public override TagType Type => TagType.String; }
public sealed class ByteArrayTag : Tag { public byte[] V; public ByteArrayTag(byte[] v) { V = v; } public override TagType Type => TagType.ByteArray; }
public sealed class IntArrayTag : Tag { public int[] V; public IntArrayTag(int[] v) { V = v; } public override TagType Type => TagType.IntArray; }
public sealed class LongArrayTag : Tag { public long[] V; public LongArrayTag(long[] v) { V = v; } public override TagType Type => TagType.LongArray; }

public sealed class ListTag : Tag
{
    public TagType ElementType;
    public List<Tag> Items = new();
    public ListTag(TagType elementType = TagType.End) { ElementType = elementType; }
    public override TagType Type => TagType.List;
    public int Count => Items.Count;
    public Tag this[int i] => Items[i];
    public void Add(Tag t)
    {
        if (ElementType == TagType.End) ElementType = t.Type;
        Items.Add(t);
    }
}

public sealed class CompoundTag : Tag
{
    readonly List<string> order = new();
    readonly Dictionary<string, Tag> map = new();
    public override TagType Type => TagType.Compound;

    public Tag this[string key]
    {
        get => map.TryGetValue(key, out var t) ? t : null;
        set
        {
            if (value == null) { Remove(key); return; }
            if (!map.ContainsKey(key)) order.Add(key);
            map[key] = value;
        }
    }

    public bool Has(string key) => map.ContainsKey(key);
    public bool Remove(string key)
    {
        if (!map.Remove(key)) return false;
        order.Remove(key);
        return true;
    }
    public int Count => order.Count;
    public IEnumerable<string> Keys => order;
    public IEnumerable<KeyValuePair<string, Tag>> Entries => order.Select(k => new KeyValuePair<string, Tag>(k, map[k]));

    public double? Num(string key) => this[key]?.Number;
    public int Int(string key, int def = 0) => (int)(Num(key) ?? def);
    public float Float(string key, float def = 0) => (float)(Num(key) ?? def);
    public double Double(string key, double def = 0) => Num(key) ?? def;
    public string Str(string key) => (this[key] as StringTag)?.V;
    public CompoundTag Compound(string key) => this[key] as CompoundTag;
    public ListTag List(string key) => this[key] as ListTag;
}

/// <summary>Binary NBT reader/writer (gzip, zlib or raw).</summary>
public static class NbtIO
{
    public static CompoundTag ReadFile(string path) => Read(File.ReadAllBytes(path));

    public static CompoundTag Read(byte[] raw)
    {
        byte[] data = Decompress(raw);
        int pos = 0;
        var type = (TagType)data[pos++];
        if (type != TagType.Compound) throw new InvalidDataException("NBT root is not a compound");
        ReadString(data, ref pos); // root name
        return (CompoundTag)ReadPayload(data, ref pos, TagType.Compound, 0);
    }

    static byte[] Decompress(byte[] raw)
    {
        if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B)
        {
            using var gz = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            return ms.ToArray();
        }
        if (raw.Length >= 2 && raw[0] == 0x78)
        {
            try
            {
                using var z = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                z.CopyTo(ms);
                return ms.ToArray();
            }
            catch { }
        }
        return raw;
    }

    static Tag ReadPayload(byte[] d, ref int p, TagType type, int depth)
    {
        if (depth > 512) throw new InvalidDataException("NBT too deep");
        switch (type)
        {
            case TagType.Byte: return new ByteTag((sbyte)d[p++]);
            case TagType.Short: { var v = BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(p)); p += 2; return new ShortTag(v); }
            case TagType.Int: { var v = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4; return new IntTag(v); }
            case TagType.Long: { var v = BinaryPrimitives.ReadInt64BigEndian(d.AsSpan(p)); p += 8; return new LongTag(v); }
            case TagType.Float: { var v = BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(p)); p += 4; return new FloatTag(v); }
            case TagType.Double: { var v = BinaryPrimitives.ReadDoubleBigEndian(d.AsSpan(p)); p += 8; return new DoubleTag(v); }
            case TagType.ByteArray:
            {
                int n = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4;
                var a = d.AsSpan(p, n).ToArray(); p += n;
                return new ByteArrayTag(a);
            }
            case TagType.String: return new StringTag(ReadString(d, ref p));
            case TagType.List:
            {
                var et = (TagType)d[p++];
                int n = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4;
                var l = new ListTag(et);
                for (int i = 0; i < n; i++) l.Items.Add(ReadPayload(d, ref p, et, depth + 1));
                return l;
            }
            case TagType.Compound:
            {
                var c = new CompoundTag();
                while (true)
                {
                    var t = (TagType)d[p++];
                    if (t == TagType.End) break;
                    string name = ReadString(d, ref p);
                    c[name] = ReadPayload(d, ref p, t, depth + 1);
                }
                return c;
            }
            case TagType.IntArray:
            {
                int n = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4;
                var a = new int[n];
                for (int i = 0; i < n; i++) { a[i] = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4; }
                return new IntArrayTag(a);
            }
            case TagType.LongArray:
            {
                int n = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(p)); p += 4;
                var a = new long[n];
                for (int i = 0; i < n; i++) { a[i] = BinaryPrimitives.ReadInt64BigEndian(d.AsSpan(p)); p += 8; }
                return new LongArrayTag(a);
            }
            default: throw new InvalidDataException("Bad NBT tag type " + (int)type);
        }
    }

    static string ReadString(byte[] d, ref int p)
    {
        int len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p)); p += 2;
        string s = DecodeMutf8(d, p, len);
        p += len;
        return s;
    }

    static string DecodeMutf8(byte[] d, int start, int len)
    {
        var sb = new StringBuilder(len);
        int i = start, end = start + len;
        while (i < end)
        {
            int b = d[i];
            if (b < 0x80) { sb.Append((char)b); i++; }
            else if ((b & 0xE0) == 0xC0 && i + 1 < end) { sb.Append((char)(((b & 0x1F) << 6) | (d[i + 1] & 0x3F))); i += 2; }
            else if ((b & 0xF0) == 0xE0 && i + 2 < end) { sb.Append((char)(((b & 0x0F) << 12) | ((d[i + 1] & 0x3F) << 6) | (d[i + 2] & 0x3F))); i += 3; }
            else if ((b & 0xF8) == 0xF0 && i + 3 < end)
            {
                int cp = ((b & 0x07) << 18) | ((d[i + 1] & 0x3F) << 12) | ((d[i + 2] & 0x3F) << 6) | (d[i + 3] & 0x3F);
                sb.Append(char.ConvertFromUtf32(cp)); i += 4;
            }
            else { sb.Append('?'); i++; }
        }
        return sb.ToString();
    }

    static void EncodeMutf8(Stream w, string s)
    {
        var buf = new List<byte>(s.Length + 8);
        foreach (char c in s)
        {
            if (c != 0 && c < 0x80) buf.Add((byte)c);
            else if (c < 0x800) { buf.Add((byte)(0xC0 | (c >> 6))); buf.Add((byte)(0x80 | (c & 0x3F))); }
            else { buf.Add((byte)(0xE0 | (c >> 12))); buf.Add((byte)(0x80 | ((c >> 6) & 0x3F))); buf.Add((byte)(0x80 | (c & 0x3F))); }
        }
        if (buf.Count > 65535) throw new InvalidDataException("String too long for NBT");
        Span<byte> len = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)buf.Count);
        w.Write(len);
        w.Write(buf.ToArray());
    }

    public static byte[] Write(CompoundTag root, bool gzip = true, string rootName = "")
    {
        using var ms = new MemoryStream();
        ms.WriteByte((byte)TagType.Compound);
        EncodeMutf8(ms, rootName);
        WritePayload(ms, root);
        var raw = ms.ToArray();
        if (!gzip) return raw;
        using var outMs = new MemoryStream();
        using (var gz = new GZipStream(outMs, CompressionLevel.Optimal, true)) gz.Write(raw);
        return outMs.ToArray();
    }

    public static void WriteFile(string path, CompoundTag root, bool gzip = true)
    {
        Util.WriteAllBytesAtomic(path, Write(root, gzip));
    }

    static void WritePayload(Stream w, Tag t)
    {
        Span<byte> b8 = stackalloc byte[8];
        switch (t)
        {
            case ByteTag x: w.WriteByte((byte)x.V); break;
            case ShortTag x: BinaryPrimitives.WriteInt16BigEndian(b8, x.V); w.Write(b8[..2]); break;
            case IntTag x: BinaryPrimitives.WriteInt32BigEndian(b8, x.V); w.Write(b8[..4]); break;
            case LongTag x: BinaryPrimitives.WriteInt64BigEndian(b8, x.V); w.Write(b8[..8]); break;
            case FloatTag x: BinaryPrimitives.WriteSingleBigEndian(b8, x.V); w.Write(b8[..4]); break;
            case DoubleTag x: BinaryPrimitives.WriteDoubleBigEndian(b8, x.V); w.Write(b8[..8]); break;
            case ByteArrayTag x: BinaryPrimitives.WriteInt32BigEndian(b8, x.V.Length); w.Write(b8[..4]); w.Write(x.V); break;
            case StringTag x: EncodeMutf8(w, x.V); break;
            case ListTag x:
            {
                var et = x.Items.Count == 0 ? (x.ElementType == TagType.End ? TagType.End : x.ElementType) : x.Items[0].Type;
                w.WriteByte((byte)et);
                BinaryPrimitives.WriteInt32BigEndian(b8, x.Items.Count); w.Write(b8[..4]);
                foreach (var it in x.Items) WritePayload(w, it);
                break;
            }
            case CompoundTag x:
                foreach (var kv in x.Entries)
                {
                    w.WriteByte((byte)kv.Value.Type);
                    EncodeMutf8(w, kv.Key);
                    WritePayload(w, kv.Value);
                }
                w.WriteByte(0);
                break;
            case IntArrayTag x:
                BinaryPrimitives.WriteInt32BigEndian(b8, x.V.Length); w.Write(b8[..4]);
                foreach (var v in x.V) { BinaryPrimitives.WriteInt32BigEndian(b8, v); w.Write(b8[..4]); }
                break;
            case LongArrayTag x:
                BinaryPrimitives.WriteInt32BigEndian(b8, x.V.Length); w.Write(b8[..4]);
                foreach (var v in x.V) { BinaryPrimitives.WriteInt64BigEndian(b8, v); w.Write(b8[..8]); }
                break;
        }
    }

    /// <summary>Converts NBT into plain JSON for the UI (types are dropped).</summary>
    public static JsonNode ToJson(Tag t)
    {
        switch (t)
        {
            case null: return null;
            case ByteTag x: return JsonValue.Create((int)x.V);
            case ShortTag x: return JsonValue.Create((int)x.V);
            case IntTag x: return JsonValue.Create(x.V);
            case LongTag x: return JsonValue.Create(x.V);
            case FloatTag x: return float.IsFinite(x.V) ? JsonValue.Create(Math.Round((double)x.V, 5)) : null;
            case DoubleTag x: return double.IsFinite(x.V) ? JsonValue.Create(x.V) : null;
            case StringTag x: return JsonValue.Create(x.V);
            case ByteArrayTag x: return new JsonArray(x.V.Select(v => (JsonNode)JsonValue.Create((int)(sbyte)v)).ToArray());
            case IntArrayTag x: return new JsonArray(x.V.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
            case LongArrayTag x: return new JsonArray(x.V.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
            case ListTag x: return new JsonArray(x.Items.Select(ToJson).ToArray());
            case CompoundTag x:
            {
                var o = new JsonObject();
                foreach (var kv in x.Entries) o[kv.Key] = ToJson(kv.Value);
                return o;
            }
        }
        return null;
    }
}

/// <summary>Parser/writer for SNBT, the text form printed by "/data get entity".</summary>
public sealed class Snbt
{
    readonly string s;
    int i;
    Snbt(string text) { s = text; }

    public static Tag Parse(string text)
    {
        var p = new Snbt(text.Trim());
        var t = p.Value(0);
        return t;
    }

    void Ws() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
    char Peek() => i < s.Length ? s[i] : '\0';
    void Expect(char c)
    {
        Ws();
        if (Peek() != c) throw new FormatException($"Expected '{c}' at {i} in SNBT");
        i++;
    }

    Tag Value(int depth)
    {
        if (depth > 512) throw new FormatException("SNBT too deep");
        Ws();
        char c = Peek();
        if (c == '{') return Compound(depth);
        if (c == '[') return ListOrArray(depth);
        if (c == '"' || c == '\'') return new StringTag(Quoted());
        string tok = Unquoted();
        if (tok.Length == 0) throw new FormatException($"Unexpected '{c}' at {i} in SNBT");
        return Primitive(tok);
    }

    CompoundTag Compound(int depth)
    {
        Expect('{');
        var c = new CompoundTag();
        Ws();
        if (Peek() == '}') { i++; return c; }
        while (true)
        {
            Ws();
            string key = Peek() == '"' || Peek() == '\'' ? Quoted() : Unquoted();
            Expect(':');
            c[key] = Value(depth + 1);
            Ws();
            if (Peek() == ',') { i++; continue; }
            Expect('}');
            return c;
        }
    }

    Tag ListOrArray(int depth)
    {
        Expect('[');
        Ws();
        if (i + 1 < s.Length && s[i + 1] == ';' && (s[i] == 'B' || s[i] == 'I' || s[i] == 'L'))
        {
            char kind = s[i];
            i += 2;
            var vals = new List<Tag>();
            Ws();
            if (Peek() != ']')
            {
                while (true)
                {
                    vals.Add(Value(depth + 1));
                    Ws();
                    if (Peek() == ',') { i++; continue; }
                    break;
                }
            }
            Expect(']');
            return kind switch
            {
                'B' => new ByteArrayTag(vals.Select(v => (byte)(sbyte)(v.Number ?? 0)).ToArray()),
                'I' => new IntArrayTag(vals.Select(v => (int)(v.Number ?? 0)).ToArray()),
                _ => new LongArrayTag(vals.Select(v => (long)(v.Number ?? 0)).ToArray()),
            };
        }
        var l = new ListTag();
        if (Peek() == ']') { i++; return l; }
        while (true)
        {
            l.Items.Add(Value(depth + 1));
            Ws();
            if (Peek() == ',') { i++; Ws(); if (Peek() == ']') { i++; break; } continue; }
            Expect(']');
            break;
        }
        if (l.Items.Count > 0) l.ElementType = l.Items[0].Type;
        return l;
    }

    string Quoted()
    {
        char q = s[i++];
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == q) return sb.ToString();
            if (c != '\\') { sb.Append(c); continue; }
            if (i >= s.Length) break;
            char e = s[i++];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 's': sb.Append(' '); break;
                case 'x': sb.Append((char)Convert.ToInt32(s.Substring(i, 2), 16)); i += 2; break;
                case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                case 'U': sb.Append(char.ConvertFromUtf32(Convert.ToInt32(s.Substring(i, 8), 16))); i += 8; break;
                default: sb.Append(e); break;
            }
        }
        throw new FormatException("Unterminated string in SNBT");
    }

    string Unquoted()
    {
        int start = i;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '+') i++;
            else break;
        }
        return s[start..i];
    }

    static readonly Regex NumRe = new(@"^([-+]?(?:0x[0-9a-fA-F_]+|0b[01_]+|[0-9_]*\.?[0-9_]+(?:[eE][-+]?[0-9_]+)?|[0-9_]+\.))([bBsSlLfFdD]|[uUsS][bBsSiIlL])?$", RegexOptions.Compiled);

    static Tag Primitive(string tok)
    {
        if (tok == "true") return new ByteTag(1);
        if (tok == "false") return new ByteTag(0);
        var m = NumRe.Match(tok);
        if (m.Success)
        {
            string num = m.Groups[1].Value.Replace("_", "");
            string suf = m.Groups[2].Value.ToLowerInvariant();
            char kind = suf.Length == 0 ? '\0' : suf[^1];
            bool isInt = !num.Contains('.') && !num.Contains('e') && !num.Contains('E');
            try
            {
                if (num.StartsWith("0x") || num.StartsWith("-0x") || num.StartsWith("+0x"))
                {
                    bool neg = num.StartsWith("-");
                    long v = Convert.ToInt64(num.TrimStart('-', '+')[2..], 16) * (neg ? -1 : 1);
                    return IntLike(kind, v);
                }
                if (num.StartsWith("0b") || num.StartsWith("-0b") || num.StartsWith("+0b"))
                {
                    bool neg = num.StartsWith("-");
                    long v = Convert.ToInt64(num.TrimStart('-', '+')[2..], 2) * (neg ? -1 : 1);
                    return IntLike(kind, v);
                }
                switch (kind)
                {
                    case 'f': return new FloatTag(float.Parse(num, CultureInfo.InvariantCulture));
                    case 'd': return new DoubleTag(double.Parse(num, CultureInfo.InvariantCulture));
                    case 'b': case 's': case 'l': case 'i':
                        return IntLike(kind, (long)double.Parse(num, CultureInfo.InvariantCulture));
                    default:
                        if (isInt && long.TryParse(num, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var iv))
                            return iv is >= int.MinValue and <= int.MaxValue ? new IntTag((int)iv) : new LongTag(iv);
                        return new DoubleTag(double.Parse(num, CultureInfo.InvariantCulture));
                }
            }
            catch { }
        }
        return new StringTag(tok);
    }

    static Tag IntLike(char kind, long v) => kind switch
    {
        'b' => new ByteTag(unchecked((sbyte)v)),
        's' => new ShortTag(unchecked((short)v)),
        'l' => new LongTag(v),
        _ => new IntTag(unchecked((int)v)),
    };

    public static string Write(Tag t)
    {
        var sb = new StringBuilder();
        WriteTo(sb, t);
        return sb.ToString();
    }

    /// <summary>Multi-line SNBT for editing by hand (round-trips through Parse).</summary>
    public static string WritePretty(Tag t)
    {
        var sb = new StringBuilder();
        Pretty(sb, t, 0);
        return sb.ToString();
    }

    static void Pretty(StringBuilder sb, Tag t, int ind)
    {
        if (t is CompoundTag c && c.Count > 0)
        {
            sb.Append("{\n");
            int i = 0;
            foreach (var kv in c.Entries)
            {
                sb.Append(' ', (ind + 1) * 2).Append(SimpleKey.IsMatch(kv.Key) ? kv.Key : Quote(kv.Key)).Append(": ");
                Pretty(sb, kv.Value, ind + 1);
                if (++i < c.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', ind * 2).Append('}');
            return;
        }
        if (t is ListTag l && l.Items.Any(x => x is CompoundTag || x is ListTag))
        {
            sb.Append("[\n");
            for (int i = 0; i < l.Items.Count; i++)
            {
                sb.Append(' ', (ind + 1) * 2);
                Pretty(sb, l.Items[i], ind + 1);
                if (i < l.Items.Count - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', ind * 2).Append(']');
            return;
        }
        WriteTo(sb, t);
    }

    static readonly Regex SimpleKey = new(@"^[A-Za-z0-9._+-]+$", RegexOptions.Compiled);

    static void WriteTo(StringBuilder sb, Tag t)
    {
        var ci = CultureInfo.InvariantCulture;
        switch (t)
        {
            case ByteTag x: sb.Append(x.V.ToString(ci)).Append('b'); break;
            case ShortTag x: sb.Append(x.V.ToString(ci)).Append('s'); break;
            case IntTag x: sb.Append(x.V.ToString(ci)); break;
            case LongTag x: sb.Append(x.V.ToString(ci)).Append('L'); break;
            case FloatTag x: sb.Append(x.V.ToString("R", ci)).Append('f'); break;
            case DoubleTag x: sb.Append(x.V.ToString("R", ci)).Append('d'); break;
            case StringTag x: sb.Append(Quote(x.V)); break;
            case ByteArrayTag x: sb.Append("[B;").Append(string.Join(",", x.V.Select(v => ((sbyte)v).ToString(ci) + "b"))).Append(']'); break;
            case IntArrayTag x: sb.Append("[I;").Append(string.Join(",", x.V.Select(v => v.ToString(ci)))).Append(']'); break;
            case LongArrayTag x: sb.Append("[L;").Append(string.Join(",", x.V.Select(v => v.ToString(ci) + "L"))).Append(']'); break;
            case ListTag x:
                sb.Append('[');
                for (int k = 0; k < x.Items.Count; k++) { if (k > 0) sb.Append(','); WriteTo(sb, x.Items[k]); }
                sb.Append(']');
                break;
            case CompoundTag x:
                sb.Append('{');
                bool first = true;
                foreach (var kv in x.Entries)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(SimpleKey.IsMatch(kv.Key) ? kv.Key : Quote(kv.Key)).Append(':');
                    WriteTo(sb, kv.Value);
                }
                sb.Append('}');
                break;
        }
    }

    public static string Quote(string v)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in v)
        {
            if (c == '"' || c == '\\') sb.Append('\\');
            sb.Append(c);
        }
        return sb.Append('"').ToString();
    }
}
