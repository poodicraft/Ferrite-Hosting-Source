using System.Text;
using McHost.Nbt;

namespace McHost;

/// <summary>Browse and edit files inside a server folder (never outside it). Any file can be opened:
/// text in any common encoding, Minecraft NBT files (.dat/.nbt) as editable SNBT text.</summary>
public static class FileService
{
    static readonly HashSet<string> NbtExt = new(StringComparer.OrdinalIgnoreCase) { ".dat", ".dat_old", ".nbt", ".schem", ".schematic", ".litematic", ".mcstructure" };
    static readonly HashSet<string> BinaryExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jar", ".zip", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".mca", ".mcr", ".exe", ".dll", ".class", ".gz", ".7z", ".rar", ".ogg", ".mp3", ".wav", ".ico", ".db", ".sqlite",
    };
    const long MaxEdit = 12 * 1024 * 1024;

    public static object List(ServerInstance s, string rel)
    {
        string dir = Util.SafeJoin(s.Folder, rel);
        if (!Directory.Exists(dir)) throw new UserException("Folder not found.", 404);
        var di = new DirectoryInfo(dir);
        var entries = new List<object>();
        foreach (var d in di.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            entries.Add(new { name = d.Name, dir = true, size = 0L, modified = d.LastWriteTime, kind = "dir" });
        foreach (var f in di.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            entries.Add(new { name = f.Name, dir = false, size = f.Length, modified = f.LastWriteTime, kind = Kind(f.FullName, f.Length) });
        string relOut = Path.GetRelativePath(s.Folder, dir).Replace('\\', '/');
        return new { path = relOut == "." ? "" : relOut, entries };
    }

    /// <summary>text | nbt | binary - what happens when the file is opened.</summary>
    static string Kind(string path, long size)
    {
        string ext = Path.GetExtension(path);
        if (NbtExt.Contains(ext)) return "nbt";
        if (BinaryExt.Contains(ext)) return "binary";
        return size > MaxEdit ? "binary" : "text";
    }

    static byte[] ReadShared(string f)
    {
        using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    static (string text, string encoding) Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return (Encoding.UTF8.GetString(b, 3, b.Length - 3), "utf-8-bom");
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode.GetString(b, 2, b.Length - 2), "utf-16le");
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2), "utf-16be");
        if (b.Take(8000).Any(x => x == 0)) return (null, "binary");
        try { return (new UTF8Encoding(false, true).GetString(b), "utf-8"); }
        catch (DecoderFallbackException) { }
        // Not UTF-8: old Windows files (e.g. Hebrew/Western ANSI) - use the PC's ANSI code page.
        var ansi = AnsiEncoding();
        return (ansi.GetString(b), "ansi:" + ansi.CodePage);
    }

    static Encoding AnsiEncoding()
    {
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch { return Encoding.Latin1; }
    }

    static byte[] Encode(string text, string encoding)
    {
        text ??= "";
        switch (encoding)
        {
            case "utf-8-bom": return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
            case "utf-16le": return Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
            case "utf-16be": return Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();
            default:
                if (encoding != null && encoding.StartsWith("ansi:") && int.TryParse(encoding[5..], out int cp))
                {
                    try { return Encoding.GetEncoding(cp).GetBytes(text); } catch { }
                }
                return new UTF8Encoding(false).GetBytes(text);
        }
    }

    public static object Read(ServerInstance s, string rel)
    {
        string f = Util.SafeJoin(s.Folder, rel);
        if (!File.Exists(f)) throw new UserException("File not found.", 404);
        var fi = new FileInfo(f);
        if (fi.Length > MaxEdit) throw new UserException("This file is too big to edit here (over 12 MB). Use \"Open in Windows\" instead.", 413);
        var bytes = ReadShared(f);
        if (NbtExt.Contains(fi.Extension) || (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B && fi.Extension.Length == 0))
        {
            try
            {
                var root = NbtIO.Read(bytes);
                bool gzip = bytes.Length > 1 && bytes[0] == 0x1F && bytes[1] == 0x8B;
                return new { path = rel, content = Snbt.WritePretty(root), mode = "nbt", encoding = gzip ? "gzip" : "raw", modified = fi.LastWriteTime, size = fi.Length };
            }
            catch { /* not NBT after all - fall through to text */ }
        }
        var (text, enc) = Decode(bytes);
        if (text == null) throw new UserException("BINARY: This is not a text file, so it can't be edited here. Use \"Open in Windows\" or download it.", 415);
        return new { path = rel, content = text, mode = "text", encoding = enc, modified = fi.LastWriteTime, size = fi.Length };
    }

    public static void Write(ServerInstance s, string rel, string content, string mode, string encoding)
    {
        string f = Util.SafeJoin(s.Folder, rel);
        if (Path.GetFileName(f).Equals("server.properties", StringComparison.OrdinalIgnoreCase)) s.InvalidateProps();
        byte[] data;
        if (mode == "nbt")
        {
            Tag t;
            try { t = Snbt.Parse(content ?? ""); }
            catch (Exception ex) { throw new UserException("The data has a mistake and was not saved: " + ex.Message); }
            if (t is not CompoundTag root) throw new UserException("The data must start with { and end with }.");
            data = NbtIO.Write(root, gzip: encoding != "raw");
            if (File.Exists(f)) { try { File.Copy(f, f + ".mcsh-backup", true); } catch { } }
        }
        else data = Encode(content, encoding);
        WriteBytes(f, data);
    }

    /// <summary>Writes safely; if the server holds the file open, writes into it in place.</summary>
    static void WriteBytes(string f, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        try
        {
            Util.WriteAllBytesAtomic(f, data);
            return;
        }
        catch (IOException) { Util.TryDelete(f + ".tmp"); }
        catch (UnauthorizedAccessException) { Util.TryDelete(f + ".tmp"); }
        try
        {
            if (File.Exists(f)) File.SetAttributes(f, File.GetAttributes(f) & ~FileAttributes.ReadOnly);
            using var fs = new FileStream(f, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            fs.SetLength(0);
            fs.Write(data);
        }
        catch (IOException)
        {
            throw new UserException("The server is using this file right now. Stop the server, then save again.");
        }
    }

    public static void Create(ServerInstance s, string rel)
    {
        string f = Util.SafeJoin(s.Folder, rel);
        if (File.Exists(f) || Directory.Exists(f)) throw new UserException("Something with that name already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, Array.Empty<byte>());
    }

    public static void OpenNative(ServerInstance s, string rel)
    {
        string f = Util.SafeJoin(s.Folder, rel);
        if (!File.Exists(f)) throw new UserException("File not found.", 404);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = f, UseShellExecute = true }); }
        catch
        {
            // no program registered for this file type: let Windows ask
            System.Diagnostics.Process.Start("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {f}");
        }
    }

    public static void Delete(ServerInstance s, IEnumerable<string> rels)
    {
        foreach (var rel in rels)
        {
            string p = Util.SafeJoin(s.Folder, rel);
            if (p.TrimEnd('\\').Equals(s.Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new UserException("Can't delete the server folder itself here.");
            if (Directory.Exists(p)) Util.DeleteDirectory(p);
            else if (File.Exists(p)) { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); }
        }
    }

    public static void Rename(ServerInstance s, string rel, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new UserException("Invalid name.");
        string p = Util.SafeJoin(s.Folder, rel);
        string dest = Path.Combine(Path.GetDirectoryName(p)!, newName);
        Util.SafeJoin(s.Folder, Path.GetRelativePath(s.Folder, dest));
        if (Directory.Exists(p)) Directory.Move(p, dest);
        else if (File.Exists(p)) File.Move(p, dest);
        else throw new UserException("Not found.", 404);
    }

    public static void MakeDir(ServerInstance s, string rel) => Directory.CreateDirectory(Util.SafeJoin(s.Folder, rel));

    public static async Task<int> SaveUploadsAsync(ServerInstance s, string relDir, IFormFileCollection files)
    {
        string dir = Util.SafeJoin(s.Folder, relDir);
        Directory.CreateDirectory(dir);
        int n = 0;
        foreach (var f in files)
        {
            // keep sub-folders when a whole folder is dropped (file name may contain a relative path)
            string rel = (f.FileName ?? "").Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(Path.GetFileName(rel))) continue;
            string dest = Util.SafeJoin(dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            await using (var fs = File.Create(dest)) await f.CopyToAsync(fs);
            n++;
        }
        return n;
    }
}
