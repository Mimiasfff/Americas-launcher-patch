// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

public static class FolderSwap
{
    public static void Replace(string ready, string target, string asideSuffix, bool keepAside)
    {
        if (!Directory.Exists(ready)) throw new DirectoryNotFoundException("Missing replacement folder: " + ready);
        if (!Directory.Exists(target))
        {
            Directory.Move(ready, target);
            return;
        }
        var temporary = target + asideSuffix + "." + Guid.NewGuid().ToString("N");
        var aside = keepAside ? target + asideSuffix : temporary;
        var hadBackup = keepAside && Directory.Exists(aside);
        if (hadBackup)
        {
            if ((File.GetAttributes(aside) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Cannot replace a linked backup folder: " + aside);
            Directory.Move(aside, temporary);
        }
        var moved = false;
        try
        {
            Directory.Move(target, aside);
            moved = true;
            Directory.Move(ready, target);
        }
        catch (Exception error)
        {
            try
            {
                if (moved) Directory.Move(aside, target);
                if (hadBackup) Directory.Move(temporary, aside);
            }
            catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
            {
                throw new IOException("Could not restore all folders. Keep the recovery files at " + aside +
                    (hadBackup ? " and " + temporary : ""), new AggregateException(error, restore));
            }
            throw;
        }
        if (keepAside && !hadBackup) return;
        try { RunnerService.DeleteDirectorySafe(temporary); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {   }
    }
}
