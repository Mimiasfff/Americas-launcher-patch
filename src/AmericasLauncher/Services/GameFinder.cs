// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Reflection.PortableExecutable;

namespace AmericasLauncher.Services;

internal static class GameFinder
{
    internal const string ExeName = "game_scarlett_master.exe";

    internal static string? ExeIn(string folder) =>
        new[] { Path.Combine(folder, ExeName), Path.Combine(folder, "game", ExeName) }.FirstOrDefault(IsGame);

    private static bool IsGame(string exe)
    {
        try
        {
            if (!File.Exists(exe)) return false;
            using var file = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(file);
            return pe.PEHeaders is { PEHeader.Magic: PEMagic.PE32Plus, CoffHeader.Machine: Machine.Amd64 };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    internal static IReadOnlyList<string> Search(IEnumerable<string> roots, CancellationToken ct)
    {
        var found = new List<string>();
        InstallFinder.Walk(roots, dir =>
        {
            var exe = Path.Combine(dir, ExeName);
            if (!IsGame(exe)) return false;
            found.Add(exe);
            return true;
        }, null, ct, maxDepth: 6);
        return found;
    }
}
