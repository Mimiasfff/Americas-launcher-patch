using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Mimi;

static class UpdateChecks
{
    static readonly byte[] payload = "patcher data"u8.ToArray();

    static PatcherRelease? Read(UpdateKind kind, string name, string tag = "v1.2.0", bool draft = false,
        bool prerelease = false, string? digest = null)
    {
        var release = JsonSerializer.SerializeToElement(new {
            tag_name = tag, draft, prerelease,
            assets = new[] { new { name, size = payload.Length, digest = digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(payload)) } }
        });
        return PatcherRelease.Parse(release, new Version(1, 1, 0), kind);
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Bad update accepted");
    }

    public static async Task Run()
    {
        const string win = "Mimi.s.Americas.Launcher.Patcher.exe", linux = "Mimi-Patcher-1.2.0-linux-x64.tar.gz";
        const string arch = "mimi-americas-launcher-patcher-bin-1.2.0-1-x86_64.pkg.tar.zst";
        if (Read(UpdateKind.Windows, win, "v1.1.0") != null || Read(UpdateKind.Windows, win, "v1.0.3") != null
            || Read(UpdateKind.Windows, win, draft: true) != null || Read(UpdateKind.Windows, win, prerelease: true) != null
            || Read(UpdateKind.Arch, arch) == null || Read(UpdateKind.Windows, win, "v1.10.0") == null)
            throw new Exception("Release selection failed");
        Reject(() => Read(UpdateKind.Windows, "../" + win));
        Reject(() => Read(UpdateKind.Linux, arch));
        Reject(() => Read(UpdateKind.Linux, linux, "v1.3.0"));
        Reject(() => Read(UpdateKind.Windows, win, digest: "sha256:invalid"));
        Reject(() => Read(UpdateKind.Windows, win, "v1.2.0-beta"));

        var release = Read(UpdateKind.Windows, win)!;
        using var verified = new MemoryStream();
        await release.VerifyDownload(new MemoryStream(payload), verified, null, default);
        if (!verified.ToArray().SequenceEqual(payload)) throw new Exception("Download changed");
        foreach (byte[] bad in new[] { payload[..^1], payload.Concat(new byte[] { 0 }).ToArray(), payload.Reverse().ToArray() })
        {
            try { await release.VerifyDownload(new MemoryStream(bad), new MemoryStream(), null, default); }
            catch (InvalidDataException) { continue; }
            throw new Exception("Corrupt download accepted");
        }

        static MemoryStream Archive(bool valid)
        {
            var bytes = new MemoryStream();
            using (var gzip = new GZipStream(bytes, CompressionLevel.Fastest, true))
            using (var tar = new TarWriter(gzip))
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "../mimi-patcher") { DataStream = new MemoryStream("bad"u8.ToArray()) });
                if (valid) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "Mimi-Patcher-1.2.0-linux-x64/mimi-patcher")
                    { DataStream = new MemoryStream(payload) });
            }
            bytes.Position = 0;
            return bytes;
        }

        var portable = Read(UpdateKind.Linux, linux)!;
        using var binary = new MemoryStream();
        portable.Extract(Archive(true), binary);
        if (!binary.ToArray().SequenceEqual(payload)) throw new Exception("Incorrect Linux executable");
        Reject(() => portable.Extract(Archive(false), new MemoryStream()));

        var temp = Directory.CreateTempSubdirectory("mimi-upgrade-");
        try
        {
            string exe = Path.Combine(temp.FullName, "patcher"), stage = exe + ".new";
            File.WriteAllText(exe, "old");
            File.WriteAllText(stage, "new");
            Reject(() => PatcherRelease.Replace(exe, stage, _ => throw new InvalidDataException("restart failed")));
            if (File.ReadAllText(exe) != "old" || File.ReadAllText(stage) != "new") throw new Exception("Rollback failed");
            PatcherRelease.Replace(exe, stage, path => {
                if (File.ReadAllText(path) != "new") throw new Exception("New version missing");
            });
            if (File.ReadAllText(exe + ".previous") != "old") throw new Exception("Backup missing");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("PASS: patcher release filtering, SHA-256, size, archive selection, backup and rollback.");
    }
}
