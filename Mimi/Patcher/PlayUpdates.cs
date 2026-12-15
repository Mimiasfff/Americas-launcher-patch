using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Mimi;

static partial class Patch
{
#if LINUX
    const string ArchiveHash = "879a406d10a383386fd60edfa372b13a7a8f1989d82063189d586c4f6ef0360a";
    const string History = "deca67363a40639f5865aaf55c5b083987635993cba7b3ba5c82f866f2d7682d";
    const string Stocks = "b0502cea09257203ed131f7f786c617d72d9af69071d5260b7694e8322ce712f";
#else
    const string ArchiveHash = "4f732a6c6fc14a3a3619a5959934e9b52edbf56462ae9415161df0f0dc6e35d7";
    const string History = "762e05d1cef84f990c0cd23ecf7e3a062808c168bdad8a5f8fca435eb229a78c,5b9dd4104be449ed9cc300fd8ffcfa8c59a956fb3631b1b0a89417ad901c2b5b,393485ce730d98907e352f54f9c0f4449f6dddbc8be827a8f34d6bb9e3f63805";
    const string Stocks = "c88f28f4bd46e5feaef9ad647368373399b32430b8bcd80882b3e6cebeaec487,d4dd21b7f4f5b823f2605af3d0f74faebb290524a65caccec775d495d4729c07,a32b51e7964aae3233156d8cc2bb6e96d38e6a88733909506f6cff1a2962aa5d,1d7a0a681689bb0621614d8dd8dc170bfd069e09d4dd8b3d3a1f4f4222250d9c";
#endif
    static bool Listed(string hashes, byte[] hash) => hashes.Split(',').Contains(Convert.ToHexString(hash), StringComparer.OrdinalIgnoreCase);
    public static string Previous(string path) => path + ".mimi-previous";
    public static bool Held(string path) => File.Exists(Previous(path)) && IsCurrent(Previous(path)) && IsOutdated(path);
    public static bool Playable(string path) => IsCurrent(path) || Held(path);

    static void CheckPlayPath(string path)
    {
        foreach (string file in new[] { Path.GetDirectoryName(path)!, path, Previous(path) })
            if (new FileInfo(file).LinkTarget != null || new DirectoryInfo(file).LinkTarget != null)
                throw new IOException("A Play path is a link. Choose the actual folder.");
        if (File.Exists(Previous(path)) && !IsOutdated(Previous(path)) && !IsCurrent(Previous(path)))
            throw new IOException("Unrecognized Play backup. Nothing was replaced.");
    }

    static void SaveUpgrade(string stage, string path)
    {
        CheckPlayPath(path);
        RequireClosed();
        if (!IsOutdated(path) || !IsCurrent(stage)) throw new IOException("Play files changed during the update.");
        string backup = Previous(path);
        File.Replace(stage, path, backup);
        try
        {
            if (!IsCurrent(path)) throw new IOException("Updated Play copy failed verification.");
        }
        catch
        {
            if (IsOutdated(backup)) File.Replace(backup, path, null);
            throw;
        }
    }

    public static void SwitchPlay(string path)
    {
        CheckPlayPath(path);
        RequireClosed();
        string prior = Previous(path);
        bool held = Held(path);
        if (!held && (!IsCurrent(path) || !IsOutdated(prior)))
            throw new InvalidDataException("No verified Play backup is available.");
        string stage = path + "." + Guid.NewGuid().ToString("N");
        File.Replace(prior, path, stage);
        try
        {
            if (held ? !IsCurrent(path) : !IsOutdated(path)) throw new IOException("Play backup verification failed.");
            File.Move(stage, prior);
        }
        catch
        {
            File.Replace(stage, path, prior);
            throw;
        }
    }

    static async Task CopyLimited(Stream source, string dest, long limit, CancellationToken ct)
    {
        using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[131072];
        int n;
        while ((n = await source.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + n > limit) throw new InvalidDataException("Launcher download exceeds the size limit.");
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
        }
    }

    public static async Task UpgradePlay(string folder, string input, CancellationToken ct)
    {
        var path = Path.Combine(folder, Exe);
        CheckPlayPath(path);
        RequireClosed();
        if (!IsOutdated(path) || Held(path)) return;
        using var delta = Delta();
        byte[] stock = delta.ReadBytes(32);
        if (File.Exists(input) && Hash(input).SequenceEqual(stock))
        {
            Create(input, folder);
            return;
        }
        var temp = Directory.CreateTempSubdirectory("mimi-play-");
        try
        {
            string file = Path.Combine(temp.FullName, Exe), archive = file + ".download";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var token = timeout.Token;
            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mimi-Patcher");
#if LINUX
            string tag = "v" + Release.Split(' ')[1];
            string name = $"AmericasLauncher-{tag}-linux-x64";
            string url = $"https://github.com/isaac-btw/AmericasLauncher-linux/releases/download/{tag}/{name}.tar.gz";
#else
            string url = $"https://github.com/isaac-btw/AmericasLauncher/releases/download/v{Release}/AmericasLauncher-v{Release}-win-x64.zip";
#endif
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(token);
            await CopyLimited(stream, archive, 512L << 20, token);
            if (!Hash(archive).SequenceEqual(Convert.FromHexString(ArchiveHash)))
                throw new InvalidDataException("Launcher archive SHA-256 mismatch.");
#if LINUX
            using var gzip = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
            using var tar = new TarReader(gzip);
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.Name != name + "/" + Exe) continue;
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream == null)
                    throw new InvalidDataException("Invalid launcher archive entry.");
                await CopyLimited(entry.DataStream, file, 512L << 20, token);
                break;
            }
#else
            using var zip = ZipFile.OpenRead(archive);
            using var original = zip.Entries.Single(e => e.Name == Exe).Open();
            await CopyLimited(original, file, 512L << 20, token);
#endif
            Verify(file, stock, "Original launcher");
            token.ThrowIfCancellationRequested();
            if (!IsOutdated(path)) throw new IOException("Play copy changed. Update cancelled.");
            Create(file, folder);
        }
        finally { temp.Delete(true); }
    }
}

sealed partial class Patcher
{
    bool held;
#if LINUX
    GlassButton switchPlay = null!;
#else
    Button switchPlay = null!;
#endif
    static string LocationFile => Path.Combine(Path.GetDirectoryName(PrefsFile)!, "Mimi-Play-folder.txt");

    void LoadPlayFolder()
    {
        try
        {
            if (!File.Exists(LocationFile)) return;
            var saved = File.ReadAllText(LocationFile);
            if (Path.IsPathFullyQualified(saved) && Path.GetFileName(saved) == "Play" && Directory.Exists(saved))
                target = saved;
        }
        catch (Exception e) { Log(e.Message, "Play folder"); }
    }

    void SavePlayFolder()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LocationFile)!);
            File.WriteAllText(LocationFile, target);
        }
        catch (Exception e) { Log(e.Message, "Play folder"); }
    }

    void UpdateSwitch()
    {
        switchPlay.Text = held ? "Reapply Play update" : "Undo Play update";
#if LINUX
        switchPlay.IsEnabled = !busy && ready && File.Exists(Patch.Previous(PatchedPath));
#else
        switchPlay.Enabled = !busy && ready && File.Exists(Patch.Previous(PatchedPath));
#endif
    }

    async Task TogglePlay()
    {
        if (busy || session != null) { Status("Close your launcher session first."); return; }
        string question = held ? "Switch back to the updated Play launcher?" :
            "Use the previous verified Play launcher? The current build will stay available here.";
#if LINUX
        if (!await Dialog.Ask(this, question, "Switch Play version")) return;
#else
        if (MessageBox.Show(this, question, "Switch Play version", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
#endif
        Busy(true);
        try
        {
            string file = PatchedPath;
            await Task.Run(() => Patch.SwitchPlay(file));
            lock (verified) verified.Clear();
            held = !held;
            Status(held ? "Previous Play version restored. Use Reapply Play update to switch back." : "Play update reapplied.");
            await RefreshPlay();
        }
        catch (Exception e) { Fail(e); }
        finally { Busy(false); }
    }

    async Task Check()
    {
        Busy(true);
        ready = held = false;
        try
        {
            string original = OriginalPath, path = PatchedPath, folder = target;
            bool older = await Task.Run(() => Patch.IsOutdated(path) && !Patch.IsCurrent(path));
            held = older && await Task.Run(() => Patch.Held(path));
            if (older && !held)
            {
                Status($"Updating verified Play copy to Americas Launcher {Patch.Release}…");
                await Task.Run(() => Patch.UpgradePlay(folder, original, updateStop.Token));
                lock (verified) verified.Clear();
            }
            ready = await Task.Run(() => Patch.Playable(path));
            Status(held ? "Using the previous Play build. Reapply the update on the Log tab."
                : ready && older ? $"Updated Play to {Patch.Release}. Undo is available on the Log tab."
                : ready ? "Copy verified. Replacing the installed launcher will save a backup first."
                : "Create a verified copy first. You can then replace the installed launcher.");
        }
        catch (Exception e) { Fail(e); }
        finally { Busy(false); }
    }
}
