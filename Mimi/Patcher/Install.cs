using System.Diagnostics;
using System.Security.Cryptography;

namespace Mimi;

static partial class Patch
{
    public const string Exe = "AmericasLauncher.exe";
    public static string Backup(string original) => original + ".mimi.bak";

    static readonly byte[][] Earlier = [Convert.FromHexString("93A201BD329BF13B575E79F2DDBFA1E1CA91284371E3776913F873FB2D18E79F"),
        Convert.FromHexString("B9E7AEBE29AFE006B0ADE6D9EAD99906024F26B52A5AC23F18D791A8033E350E"),
        Convert.FromHexString("01F4D02DA7900C96FF7AEED35A0EADFDA98F8F758C2578B65014A04B334136F1")];
    static bool IsEarlier(byte[] hash) => Earlier.Any(hash.SequenceEqual);

    static readonly (string Name, string Label)[] Apps = [
        ("AmericasLauncher", "Americas Launcher"), ("game_scarlett_master", "GTA VI"),
        ("vodka", "Vodka"), ("victory", "VIctory"), ("larp", "Larp") ];

    public static string? Running()
    {
        foreach (var (name, label) in Apps)
        {
            var running = Process.GetProcessesByName(name);
            foreach (var p in running) p.Dispose();
            if (running.Length > 0) return label;
        }
        return null;
    }

    public static void RequireClosed()
    {
        if (Running() != null)
            throw new IOException("Finish playing and close Americas Launcher and the game first. Nothing was replaced.");
    }

    static byte[] Hash(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
    }

    public static bool IsCurrent(string path)
    {
        if (!File.Exists(path)) return false;
        using var delta = Delta();
        delta.ReadBytes(32);
        return Hash(path).SequenceEqual(delta.ReadBytes(32));
    }

    public static bool IsOutdated(string path) => File.Exists(path) && IsEarlier(Hash(path));

    static void Verify(string path, byte[] expected, string description)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"{description} is missing or is a link. Choose the actual file.");
        if (!Hash(path).SequenceEqual(expected))
            throw new InvalidDataException($"{description} does not match the expected 3.2.1 file. No other version can be used.");
    }

    public static void Swap(string original, string play, bool restore)
    {
        original = Path.GetFullPath(original);
        string copy = Path.GetFullPath(Path.Combine(play, Exe));
        if (!string.Equals(Path.GetFileName(original), Exe, StringComparison.OrdinalIgnoreCase)
            || string.Equals(original, copy, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose the installed AmericasLauncher.exe in the top box, separate from the Play copy.");
        string backup = Backup(original);
        using var delta = Delta();
        byte[] stock = delta.ReadBytes(32), patched = delta.ReadBytes(32);
        byte[] next = restore ? stock : patched;
        string input = restore ? backup : copy;
        if (!File.Exists(original) || (File.GetAttributes(original) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The installed launcher is missing or is a link. Choose the actual file.");
        byte[] current = Hash(original);
        if (!current.SequenceEqual(restore ? patched : stock) && !IsEarlier(current))
            throw new InvalidDataException($"{(restore ? "Installed patch" : "Original launcher")} does not match the expected 3.2.1 file. No other version can be used.");
        if (!restore && IsEarlier(current) && !File.Exists(backup))
            throw new IOException("An older Mimi build is installed but its backup is missing. Put AmericasLauncher.exe.mimi.bak back beside it first.");
        Verify(input, next, restore ? "Backup" : "Patched copy");
        if (!restore && !File.Exists(backup))
        {
            string tempBackup = backup + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(original, tempBackup, false);
                Verify(tempBackup, stock, "Backup");
                File.Move(tempBackup, backup);
            }
            finally { File.Delete(tempBackup); }
        }
        Verify(backup, stock, "Backup");

        string stage = original + ".mimi-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(input, stage, false);
            Verify(stage, next, "Staged file");
            Verify(original, current, "Installed launcher");
            File.Replace(stage, original, null);
            Verify(original, next, "Replaced launcher");
        }
        finally { File.Delete(stage); }
    }
}
