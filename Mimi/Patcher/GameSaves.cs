using AmericasLauncher.Services;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimi;

internal static class GameSaves
{
    const long Limit = 256L << 20;
    const string Game = "00000000-0000-0000-0000-00007952987a";
    static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    static readonly Regex Slot = new(@"^(SARC00(?:0[0-9]|1[0-5])|Player|SettingsProfileSettings)~[0-9a-fA-F]{16}\z");
    static readonly Regex Profile = new(@"^[0-9a-fA-F]{16}\z");
    static readonly Regex Version = new(@"^v[0-9]{1,9}\z");

    internal record Snapshot(string Folder, string Hash, SaveScanner.SaveSummary Info, string? User);
    internal static string History(string saves) => Path.Combine(Path.GetDirectoryName(saves)!, "Mimi Save Backups");

    static void Plain(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Choose a regular save folder without links or junctions.");
    }

    static void CheckPath(string[] parts, bool directory)
    {
        if (parts.Length > (directory ? 4 : 5) || (!directory && parts.Length != 5)
            || (parts.Length > 0 && !Profile.IsMatch(parts[0]))
            || (parts.Length > 1 && !IgnoreCase.Equals(parts[1], Game))
            || (parts.Length > 2 && !Slot.IsMatch(parts[2]))
            || (parts.Length > 3 && !Version.IsMatch(parts[3]))
            || (parts.Length > 4 && parts[4] is not ("0" or "1" or "manifest" or "blobs")))
            throw new InvalidDataException("Unexpected save contents. Choose a compatible GTA VI saves folder.");
    }

    static bool Unrelated(string[] parts, bool directory) =>
        !Profile.IsMatch(parts[0]) || (parts.Length == 1 && !directory);

    static List<string> Files(string folder, ICollection<string>? skipped = null)
    {
        var files = new List<string>();
        long total = 0;
        int count = 0;
        void Walk(string path)
        {
            Plain(path);
            foreach (var item in Directory.EnumerateFileSystemEntries(path))
            {
                if (++count > 8192) throw new InvalidDataException("Too many save entries.");
                var relative = Path.GetRelativePath(folder, item);
                bool dir = Directory.Exists(item);
                var parts = relative.Split(Path.DirectorySeparatorChar);
                if (skipped != null && parts.Length == 1 && Unrelated(parts,dir))
                {
                    skipped.Add(dir ? relative + Path.DirectorySeparatorChar : relative);
                    continue;
                }
                Plain(item);
                CheckPath(parts,dir);
                if (dir) Walk(item);
                else
                {
                    long size = new FileInfo(item).Length;
                    if (size > Limit - total) throw new InvalidDataException("The save exceeds 256 MB.");
                    total += size;
                    files.Add(relative);
                }
            }
        }
        Walk(folder);
        return files;
    }

    static void ValidateVersion(string folder)
    {
        string name = Directory.GetParent(folder)!.Name;
        string key = name.Split('~')[0];
        ulong hash = 0xcbf29ce484222325UL;
        foreach (byte b in Encoding.ASCII.GetBytes(key)) hash = unchecked((hash ^ b) * 0x100000001b3UL);
        string manifest = Path.Combine(folder, "manifest");
        string count = Path.Combine(folder, "blobs");
        long Size(string file) => File.Exists(file) ? new FileInfo(file).Length : -1;
        if (!IgnoreCase.Equals(name, $"{key}~{hash:x16}") || Size(Path.Combine(folder,"0")) <= 0
            || Size(Path.Combine(folder,"1")) != 296 || Size(manifest) is < 16 or > 4096
            || (File.Exists(count) && (Size(count) != 4 || BitConverter.ToInt32(File.ReadAllBytes(count)) != 2)))
            throw new InvalidDataException($"Incomplete or incompatible {key} save. No files were changed.");
        using var reader = new BinaryReader(File.OpenRead(manifest));
        string Part()
        {
            var size = reader.ReadInt32();
            if (size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Invalid save manifest.");
            return Encoding.UTF8.GetString(reader.ReadBytes(size));
        }
        if (Part() != key) throw new InvalidDataException("Save manifest does not match the slot.");
        Part();
        if (Part() != "Save Game Data" || Part() != "Save Game Header" || reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Unexpected GTA VI save manifest.");
    }

    internal static Snapshot Inspect(string folder, bool needStory = true)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Select the runner’s saves folder. Launch the game once if it hasn't been created.");
        var files = Files(folder);
        foreach (var version in files.Select(f => Path.GetDirectoryName(f)!).Distinct(IgnoreCase))
            ValidateVersion(Path.Combine(folder, version));
        var users = Directory.GetDirectories(folder);
        if (users.Length > 1) throw new InvalidDataException("Multiple profiles found. Use a single-profile save.");
        var info = SaveScanner.Scan(folder);
        if (needStory && !info.HasSaves) throw new InvalidDataException("No playable story slots found. Save in the game first or pick another runner.");
        return new(folder, SaveScanner.ContentHash(folder), info, users.Length == 1 ? Path.GetFileName(users[0]) : null);
    }

    static bool IsStory(string relative) => relative.Split(Path.DirectorySeparatorChar)[2].StartsWith("SARC", StringComparison.Ordinal);

    internal static string SavesFolder(string path)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!IgnoreCase.Equals(Path.GetFileName(folder),"saves") || !Directory.Exists(folder))
            throw new InvalidDataException("Select the folder named “saves” itself, not its parent or a profile inside it.");
        Plain(folder);
        return folder;
    }

    internal static Imported ImportFolder(string path, string destination)
    {
        string folder = SavesFolder(path);
        if (IgnoreCase.Equals(folder,Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination))))
            throw new InvalidDataException("That is the active save folder. Select the separate saves folder you want to import.");
        var skipped = new List<string>();
        var files = Files(folder,skipped);
        string stage = Directory.CreateTempSubdirectory("mimi-stage-").FullName;
        try
        {
            foreach (string rel in files)
            {
                string dest = Path.Combine(stage,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(folder,rel),dest);
            }
            return new(Inspect(stage),skipped);
        }
        catch { RemoveTemp(stage); throw; }
    }

    static void VerifyExport(Snapshot current, Snapshot check)
    {
        if (check.Info.Slots.Count != current.Info.Slots.Count || Inspect(current.Folder).Hash != current.Hash)
            throw new IOException("The save changed while exporting. Please try again.");
        foreach (string rel in Files(current.Folder).Where(IsStory))
        {
            using var a = File.OpenRead(Path.Combine(current.Folder,rel));
            using var b = File.OpenRead(Path.Combine(check.Folder,rel));
            if (!System.Security.Cryptography.SHA256.HashData(a).SequenceEqual(System.Security.Cryptography.SHA256.HashData(b)))
                throw new IOException("Could not verify the exported save.");
        }
    }

    internal static string ExportFolder(Snapshot current, string selection)
    {
        string chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selection));
        Plain(chosen);
        string output = IgnoreCase.Equals(Path.GetFileName(chosen),"saves") ? chosen : Path.Combine(chosen,"saves");
        if (IgnoreCase.Equals(current.Folder,output) ||
            output.StartsWith(current.Folder + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a destination outside the runner’s active saves folder.");
        bool exists = Directory.Exists(output);
        if (exists) Plain(output);
        if (File.Exists(output) || (exists && Directory.EnumerateFileSystemEntries(output).Any()))
            throw new IOException("This saves folder is not empty. Choose a different location to keep its files intact.");
        string parent = Path.GetDirectoryName(output)!;
        Plain(parent);
        string stage = Path.Combine(parent,"mimi-stage-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            Copy(current,stage,IsStory);
            var check = Inspect(stage);
            VerifyExport(current,check);
            if (exists)
            {
                Plain(output);
                if (Directory.EnumerateFileSystemEntries(output).Any())
                    throw new IOException("The destination is no longer empty. Choose another location.");
                Directory.Move(Path.Combine(stage,check.User!),Path.Combine(output,check.User!));
            }
            else Directory.Move(stage,output);
            return output;
        }
        finally { RemoveTemp(stage); }
    }

    internal static void Export(Snapshot current, string output)
    {
        output = Path.GetFullPath(output);
        if (!output.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)
            || output.StartsWith(current.Folder + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Save the ZIP outside the game's saves folder.");
        if (File.Exists(output)) throw new IOException("Choose a new ZIP name to keep the existing file.");
        string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
                foreach (var rel in Files(current.Folder).Where(IsStory))
                    zip.CreateEntryFromFile(Path.Combine(current.Folder,rel),"saves/" + rel.Replace('\\','/'),CompressionLevel.Optimal);
            using var check = OpenZip(temp);
            VerifyExport(current,check.Save);
            File.Move(temp,output);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal sealed record Imported(Snapshot Save, IReadOnlyList<string> Skipped) : IDisposable
    {
        public void Dispose() => RemoveTemp(Save.Folder);
    }

    static void RemoveTemp(string folder)
    {
        if (!Path.GetFileName(folder).StartsWith("mimi-stage-",StringComparison.Ordinal) || !Directory.Exists(folder)) return;
        try { Directory.Delete(folder,true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static Imported OpenZip(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > Limit + (8 << 20)) throw new InvalidDataException("Save ZIP is too large.");
        using var zip = new ZipArchive(file,ZipArchiveMode.Read);
        if (zip.Entries.Count is 0 or > 8192) throw new InvalidDataException("Unexpected number of ZIP entries.");
        string stage = Directory.CreateTempSubdirectory("mimi-stage-").FullName;
        try
        {
            long total = 0;
            byte[] buffer = new byte[81920];
            var seen = new HashSet<string>(IgnoreCase);
            var skipped = new List<string>();
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\','/');
                if (!name.StartsWith("saves/",StringComparison.OrdinalIgnoreCase)
                    || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000
                    || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Choose an Americas Launcher ZIP containing a saves folder, without links.");
                bool dir = name.EndsWith('/');
                string rel = name[6..];
                if (rel.Length == 0 && dir) continue;
                if (dir) rel = rel[..^1];
                var parts = rel.Split('/');
                if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                    throw new InvalidDataException("Unsafe path in the ZIP. Nothing was imported.");
                if (Unrelated(parts,dir))
                {
                    string item = parts.Length > 1 || dir ? parts[0] + "/" : parts[0];
                    if (!skipped.Contains(item,IgnoreCase)) skipped.Add(item);
                    continue;
                }
                CheckPath(parts,dir);
                if (!seen.Add(rel) || entry.Length > Limit - total || (dir && entry.Length != 0))
                    throw new InvalidDataException("Duplicate or oversized save entry.");
                total += entry.Length;
                if (!dir) VerifiedZip.Extract(entry,Path.Combine(stage,Path.Combine(parts)),buffer);
            }
            return new(Inspect(stage),skipped);
        }
        catch { RemoveTemp(stage); throw; }
    }

    static void Copy(Snapshot save, string stage, Func<string,bool> include)
    {
        foreach (string rel in Files(save.Folder).Where(include))
        {
            string dest = Path.Combine(stage,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(Path.Combine(save.Folder,rel),dest);
        }
    }

    internal static string Install(Snapshot current, Snapshot incoming, bool restore, Action checkClosed)
    {
        checkClosed();
        string root = current.Folder;
        string parent = Path.GetDirectoryName(root)!;
        SavesFolder(root);
        Plain(parent);
        string history = History(root);
        if (restore && !IgnoreCase.Equals(Path.GetDirectoryName(Path.GetDirectoryName(incoming.Folder)),history))
            throw new InvalidDataException("Choose a backup for this runner.");
        if (current.User != null && incoming.User != null && !IgnoreCase.Equals(current.User,incoming.User))
            throw new InvalidDataException("The save belongs to a different profile.");
        if (!restore && !incoming.Info.HasSaves) throw new InvalidDataException("No story saves in this file.");
        var slots = incoming.Info.Slots.Select(s=>s.Container).ToHashSet(IgnoreCase);
        string stage = Path.Combine(parent,"mimi-stage-"+Guid.NewGuid().ToString("N"));
        string backup = Path.Combine(history, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff")+"-"+Guid.NewGuid().ToString("N")[..6],"saves");
        Directory.CreateDirectory(stage);
        try
        {
            if (!restore) Copy(current,stage,rel => !slots.Contains(rel.Split(Path.DirectorySeparatorChar)[2].Split('~')[0]));
            Copy(incoming,stage,rel => restore || IsStory(rel));
            var prepared = Inspect(stage,!restore);
            if (restore && prepared.Hash != incoming.Hash) throw new IOException("Backup verification failed.");
            if (prepared.Hash == current.Hash) throw new IOException("These saves already match. Nothing was changed.");
            if (Inspect(root,false).Hash != current.Hash || Inspect(incoming.Folder,false).Hash != incoming.Hash)
                throw new IOException("The saves changed since the preview. Try again.");
            Directory.CreateDirectory(history);
            Plain(history);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            checkClosed();
            Directory.Move(root,backup);
            try { Directory.Move(stage,root); }
            catch
            {
                try { Directory.Move(backup,root); }
                catch (Exception e) { throw new IOException("The old saves are safe in " + backup,e); }
                throw;
            }
            return backup;
        }
        finally { RemoveTemp(stage); }
    }
}
