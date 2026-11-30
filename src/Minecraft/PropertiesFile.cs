using System.Text;

namespace McHost;

/// <summary>Reads and writes Java .properties files (server.properties) keeping comments and order.</summary>
public sealed class PropertiesFile
{
    sealed class Line
    {
        public string Raw;      // for comments / blank lines
        public string Key;      // null when Raw is used
        public string Value;
    }

    readonly List<Line> lines = new();

    public static PropertiesFile Load(string path)
    {
        var p = new PropertiesFile();
        if (!File.Exists(path)) return p;
        var text = File.ReadAllText(path, Encoding.UTF8);
        var raw = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < raw.Length; i++)
        {
            string line = raw[i];
            string trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == '!')
            {
                if (i == raw.Length - 1 && line.Length == 0) continue;
                p.lines.Add(new Line { Raw = line });
                continue;
            }
            // continuation lines
            while (EndsWithOddBackslashes(line) && i + 1 < raw.Length)
                line = line[..^1] + raw[++i].TrimStart();
            var (k, v) = SplitKeyValue(line.TrimStart());
            p.lines.Add(new Line { Key = Unescape(k), Value = Unescape(v) });
        }
        return p;
    }

    static bool EndsWithOddBackslashes(string s)
    {
        int n = 0;
        for (int i = s.Length - 1; i >= 0 && s[i] == '\\'; i--) n++;
        return n % 2 == 1;
    }

    static (string, string) SplitKeyValue(string line)
    {
        int i = 0;
        while (i < line.Length)
        {
            char c = line[i];
            if (c == '\\') { i += 2; continue; }
            if (c == '=' || c == ':' || char.IsWhiteSpace(c)) break;
            i++;
        }
        string key = line[..Math.Min(i, line.Length)];
        int j = i;
        while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
        if (j < line.Length && (line[j] == '=' || line[j] == ':')) j++;
        while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
        return (key, j < line.Length ? line[j..] : "");
    }

    static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
            char e = s[++i];
            switch (e)
            {
                case 't': sb.Append('\t'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 'f': sb.Append('\f'); break;
                case 'u' when i + 4 < s.Length:
                    try { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                    catch { sb.Append('u'); }
                    break;
                default: sb.Append(e); break;
            }
        }
        return sb.ToString();
    }

    static string Escape(string s, bool isKey)
    {
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\f': sb.Append("\\f"); break;
                case '=': case ':': case '#': case '!': sb.Append('\\').Append(c); break;
                case ' ' when isKey || i == 0: sb.Append("\\ "); break;
                default:
                    if (c < 0x20 || c > 0x7E) sb.Append("\\u").Append(((int)c).ToString("X4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    public string Get(string key, string def = null)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
            if (lines[i].Key == key) return lines[i].Value;
        return def;
    }

    public int GetInt(string key, int def) => int.TryParse(Get(key), out var v) ? v : def;
    public bool GetBool(string key, bool def) => bool.TryParse(Get(key), out var v) ? v : def;

    public void Set(string key, string value)
    {
        value ??= "";
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Key == key) { lines[i].Value = value; return; }
        }
        lines.Add(new Line { Key = key, Value = value });
    }

    public bool Remove(string key) => lines.RemoveAll(l => l.Key == key) > 0;

    public Dictionary<string, string> ToDictionary()
    {
        var d = new Dictionary<string, string>();
        foreach (var l in lines) if (l.Key != null) d[l.Key] = l.Value;
        return d;
    }

    public List<string> Keys => lines.Where(l => l.Key != null).Select(l => l.Key).Distinct().ToList();

    public void Save(string path)
    {
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            if (l.Key == null) sb.Append(l.Raw);
            else sb.Append(Escape(l.Key, true)).Append('=').Append(Escape(l.Value, false));
            sb.Append('\n');
        }
        Util.WriteAllTextAtomic(path, sb.ToString());
    }
}
