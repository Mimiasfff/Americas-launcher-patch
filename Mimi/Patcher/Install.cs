using System.Diagnostics;
using System.Security.Cryptography;

namespace Mimi;

static partial class Patch
{
    public const string Exe = "AmericasLauncher.exe";
    public static string Backup(string original) => original + ".mimi.bak";

    public static void RequireClosed()
    {
        foreach (string name in new[] { "AmericasLauncher", "vodka", "victory", "larp", "game_scarlett_master" })
        {
            var running = Process.GetProcessesByName(name);
            foreach (var p in running) p.Dispose();
            if (running.Length > 0)
                throw new IOException("Finish playing and close Americas Launcher and the game first. Nothing was replaced.");
        }
    }

    static void Verify(string path, byte[] expected, string description)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"{description} is missing or is a link. Choose the actual file.");
        using var file = File.OpenRead(path);
        if (!SHA256.HashData(file).SequenceEqual(expected))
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
        byte[] current = restore ? patched : stock;
        byte[] next = restore ? stock : patched;
        string input = restore ? backup : copy;
        Verify(original, current, restore ? "Installed patch" : "Original launcher");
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
