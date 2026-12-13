// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace AmericasLauncher.Services;

public sealed class SaveBackupStore
{
    public const int SlotCount = 10;
    private const string IndexName = "index.json";
    private const string FilePrefix = "backup-";

    public sealed class Entry
    {
        public string File { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public string Source { get; set; } = "";
        public string SourcePath { get; set; } = "";
        public string Title { get; set; } = "";
        public DateTime? SavedAtUtc { get; set; }
        public double Progress { get; set; }
        public int SlotsInSave { get; set; }
        public string Hash { get; set; } = "";
        public long Bytes { get; set; }
        public bool Locked { get; set; }
        public bool Manual { get; set; }
        public string Note { get; set; } = "";
    }

    public enum Outcome { Created, Unchanged, AllLocked }

    public sealed record Result(Outcome Outcome, Entry? Entry, IReadOnlyList<Entry> Removed);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly object _gate = new();

    public SaveBackupStore(string root) => Root = root;

    public string Root { get; }

    public string PathOf(Entry e) => Path.Combine(Root, e.File);

    public List<Entry> List()
    {
        lock (_gate)
        {
            var list = Load();
            var kept = list.Where(e => System.IO.File.Exists(PathOf(e))).ToList();
            var adopted = AdoptOrphans(kept);
            if (kept.Count != list.Count || adopted) Write(kept);
            return kept.OrderByDescending(e => e.CreatedUtc).ToList();
        }
    }

    public Result Create(string saves, string source, string hash, SaveScanner.SaveSummary summary, bool manual, string note = "", string? sourcePath = null)
    {
        lock (_gate)
        {
            var list = Load().Where(e => System.IO.File.Exists(PathOf(e))).ToList();
            var same = list.FirstOrDefault(e => e.Hash == hash);
            if (same != null) return new Result(Outcome.Unchanged, same, Array.Empty<Entry>());

            var removable = list.Where(e => !e.Locked).OrderBy(e => e.CreatedUtc).ToList();
            var toRemove = Math.Max(0, list.Count + 1 - SlotCount);
            if (toRemove > removable.Count) return new Result(Outcome.AllLocked, null, Array.Empty<Entry>());

            Directory.CreateDirectory(Root);
            var now = DateTime.UtcNow;
            var file = FilePrefix + now.ToString("yyyyMMdd-HHmmss") + ".zip";
            for (var n = 2; System.IO.File.Exists(Path.Combine(Root, file)); n++)
                file = FilePrefix + now.ToString("yyyyMMdd-HHmmss") + "-" + n + ".zip";
            var path = Path.Combine(Root, file);
            WriteZip(saves, path);

            var entry = new Entry
            {
                File = file,
                CreatedUtc = now,
                Source = source,
                SourcePath = sourcePath ?? saves,
                Title = summary.Title,
                SavedAtUtc = summary.SavedAtUtc,
                Progress = summary.Progress,
                SlotsInSave = summary.Slots.Count,
                Hash = hash,
                Bytes = new FileInfo(path).Length,
                Manual = manual,
                Note = note,
            };
            list.Add(entry);

            var removed = removable.Take(toRemove).ToList();
            foreach (var old in removed)
            {
                list.Remove(old);
                TryDelete(PathOf(old));
            }
            Write(list);
            return new Result(Outcome.Created, entry, removed);
        }
    }

    public void SetLocked(Entry entry, bool locked)
    {
        lock (_gate)
        {
            var list = Load();
            var e = list.FirstOrDefault(x => x.File == entry.File);
            if (e == null) return;
            e.Locked = locked;
            entry.Locked = locked;
            Write(list);
        }
    }

    public void Delete(Entry entry)
    {
        lock (_gate)
        {
            var list = Load();
            list.RemoveAll(x => x.File == entry.File);
            var path = PathOf(entry);
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
                TryDelete(path);
            Write(list);
        }
    }

    public static void WriteZip(string saves, string zipPath)
    {
        var files = Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).ToList();
        if (files.Count == 0) throw new InvalidDataException("The saves folder is empty.");
        var temp = zipPath + ".tmp";
        if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp);
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    var relative = Path.GetRelativePath(saves, file).Replace(Path.DirectorySeparatorChar, '/');
                    var entry = zip.CreateEntry("saves/" + relative, CompressionLevel.Optimal);
                    entry.LastWriteTime = System.IO.File.GetLastWriteTime(file);
                    using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var output = entry.Open();
                    input.CopyTo(output);
                }
            }
            System.IO.File.Move(temp, zipPath, true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private bool AdoptOrphans(List<Entry> list)
    {
        if (!Directory.Exists(Root)) return false;
        var known = new HashSet<string>(list.Select(e => e.File), StringComparer.OrdinalIgnoreCase);
        var adopted = false;
        foreach (var path in Directory.EnumerateFiles(Root, FilePrefix + "*.zip"))
        {
            var file = Path.GetFileName(path);
            if (known.Contains(file) || !file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var summary = SaveScanner.ScanZip(path);
                list.Add(new Entry
                {
                    File = file,
                    CreatedUtc = System.IO.File.GetLastWriteTimeUtc(path),
                    Source = "Recovered",
                    Title = summary.Title,
                    SavedAtUtc = summary.SavedAtUtc,
                    Progress = summary.Progress,
                    SlotsInSave = summary.Slots.Count,
                    Hash = SaveScanner.ZipContentHash(path),
                    Bytes = new FileInfo(path).Length,
                    Locked = true,
                    Note = "Found in the backups folder",
                });
                adopted = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
            }
        }
        return adopted;
    }

    private List<Entry> Load()
    {
        var path = Path.Combine(Root, IndexName);
        try
        {
            if (!System.IO.File.Exists(path)) return new List<Entry>();
            return JsonSerializer.Deserialize<List<Entry>>(System.IO.File.ReadAllText(path)) ?? new List<Entry>();
        }
        catch (JsonException)
        {
            TryMove(path, path + ".broken");
            return new List<Entry>();
        }
    }

    private void Write(List<Entry> list)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, IndexName);
        var temp = path + ".tmp";
        System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(list, Json));
        System.IO.File.Move(temp, path, true);
    }

    private static void TryDelete(string path)
    {
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch {   }
    }

    private static void TryMove(string from, string to)
    {
        try { System.IO.File.Move(from, to, true); } catch { }
    }
}
