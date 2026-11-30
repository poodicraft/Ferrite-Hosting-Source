using System.IO.Compression;

namespace McHost;

/// <summary>World backups as zip files in &lt;server&gt;/backups.</summary>
public static class BackupService
{
    static readonly SemaphoreSlim Gate = new(1, 1);

    static string Dir(ServerInstance s) => Path.Combine(s.Folder, "backups");

    public static object List(ServerInstance s)
    {
        var dir = Dir(s);
        var items = Directory.Exists(dir)
            ? new DirectoryInfo(dir).GetFiles("*.zip").OrderByDescending(f => f.CreationTime)
                .Select(f => new { name = f.Name, size = f.Length, created = f.CreationTime }).ToList<object>()
            : new List<object>();
        return new { folder = dir, items, autoHours = s.Config.AutoBackupHours, keep = s.Config.KeepBackups, last = s.Config.LastBackup };
    }

    public static async Task<string> CreateAsync(ServerInstance s, string label = null)
    {
        if (!await Gate.WaitAsync(0)) throw new UserException("A backup is already running.");
        bool savingOff = false;
        try
        {
            var worlds = LevelData.WorldFolders(s);
            if (worlds.Count == 0) throw new UserException("There is no world to back up yet - start the server once first.");
            App.Events.Broadcast("backup", new { id = s.Config.Id, state = "start" });
            if (s.IsRunning && s.RconReady)
            {
                await s.RunCommandAsync("save-off", echo: false);
                savingOff = true;
                await s.RunCommandAsync("save-all flush", echo: false);
                await Task.Delay(1500);
            }
            Directory.CreateDirectory(Dir(s));
            string name = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}{(string.IsNullOrWhiteSpace(label) ? "" : "_" + Util.SafeFolderName(label))}.zip";
            string zipPath = Path.Combine(Dir(s), name);
            string tmp = zipPath + ".part";
            await Task.Run(() =>
            {
                using var fs = File.Create(tmp);
                using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
                foreach (var world in worlds)
                {
                    string baseName = Path.GetFileName(world);
                    foreach (var file in Directory.EnumerateFiles(world, "*", SearchOption.AllDirectories))
                    {
                        if (Path.GetFileName(file).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                        string entry = baseName + "/" + Path.GetRelativePath(world, file).Replace('\\', '/');
                        try
                        {
                            using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            var e = zip.CreateEntry(entry, CompressionLevel.Fastest);
                            e.LastWriteTime = File.GetLastWriteTime(file);
                            using var dst = e.Open();
                            src.CopyTo(dst);
                        }
                        catch (IOException ex) { Log.Warn($"Backup skipped {entry}: {ex.Message}"); }
                    }
                }
            });
            File.Move(tmp, zipPath, true);
            s.Config.LastBackup = DateTime.Now;
            s.SaveConfig();
            Prune(s);
            App.Events.Broadcast("backup", new { id = s.Config.Id, state = "done", name });
            return name;
        }
        catch (Exception ex)
        {
            App.Events.Broadcast("backup", new { id = s.Config.Id, state = "failed", error = ex.Message });
            throw;
        }
        finally
        {
            if (savingOff) { try { await s.RunCommandAsync("save-on", echo: false); } catch { } }
            Gate.Release();
        }
    }

    static void Prune(ServerInstance s)
    {
        if (s.Config.KeepBackups <= 0) return;
        var files = new DirectoryInfo(Dir(s)).GetFiles("*.zip").Where(f => !f.Name.Contains("_keep")).OrderByDescending(f => f.CreationTime).ToList();
        foreach (var f in files.Skip(Math.Max(s.Config.KeepBackups, 1))) Util.TryDelete(f.FullName);
    }

    public static async Task RestoreAsync(ServerInstance s, string name)
    {
        if (s.IsRunning) throw new UserException("Stop the server before restoring a backup.");
        string zipPath = Util.SafeJoin(Dir(s), name);
        if (!File.Exists(zipPath)) throw new UserException("Backup not found.", 404);
        await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var roots = zip.Entries.Select(e => e.FullName.Split('/')[0]).Distinct().ToList();
            foreach (var r in roots)
            {
                string target = Util.SafeJoin(s.Folder, r);
                Util.TryDeleteDir(target);
            }
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith("/")) continue;
                string dest = Util.SafeJoin(s.Folder, e.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
        });
    }

    public static void Delete(ServerInstance s, string name) => Util.TryDelete(Util.SafeJoin(Dir(s), name));

    /// <summary>Deletes the world so a fresh one is generated on next start.</summary>
    public static void ResetWorld(ServerInstance s, string newSeed)
    {
        if (s.IsRunning) throw new UserException("Stop the server before resetting the world.");
        foreach (var w in LevelData.WorldFolders(s)) Util.DeleteDirectory(w);
        if (newSeed != null)
        {
            var p = PropertiesFile.Load(s.PropertiesPath);
            p.Set("level-seed", newSeed);
            p.Save(s.PropertiesPath);
            s.InvalidateProps();
        }
    }

    /// <summary>Background job: automatic backups for servers that ask for them.</summary>
    public static void StartScheduler()
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(5));
                foreach (var s in App.Servers.All)
                {
                    try
                    {
                        if (s.Config.AutoBackupHours <= 0 || !s.IsRunning || s.Status != ServerStatus.Running) continue;
                        if (s.Config.LastBackup is DateTime last && DateTime.Now - last < TimeSpan.FromHours(s.Config.AutoBackupHours)) continue;
                        s.AddSystemLine("Automatic backup started...");
                        var n = await CreateAsync(s, "auto");
                        s.AddSystemLine("Automatic backup saved: " + n);
                    }
                    catch (Exception ex) { Log.Warn("Auto backup failed: " + ex.Message); }
                }
            }
        });
    }
}
