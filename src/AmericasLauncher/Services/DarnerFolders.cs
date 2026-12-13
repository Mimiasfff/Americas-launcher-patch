// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;

namespace AmericasLauncher.Services;

internal sealed record DarnerFolders(string? Data, string? ChosenHome, string? PreviousHome)
{
    internal static string DefaultHome => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "darner");

    internal static DarnerFolders Read(string gameFolder) =>
        Read(DefaultHome, gameFolder, Environment.GetEnvironmentVariable);

    internal static DarnerFolders Read(string original, string gameFolder, Func<string, string?> environment)
    {
        string? Outside(string name) => environment(name + "_PICKED") == "1" ? null : environment(name);
        string? Resolve(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var path = value.Trim();
            if (path is ['"', .., '"']) path = path[1..^1];
            if (path.Length == 0) return null;
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains('*') || path.Contains('?'))
                throw new IOException("Invalid Darner path.");
            if (Path.IsPathFullyQualified(path)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (Path.IsPathRooted(path) || !Path.IsPathFullyQualified(gameFolder))
                throw new IOException("Unknown working directory for Darner.");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, gameFolder));
        }

        string? data = null, home = null, previous = null;
        try
        {
            data = Resolve(Outside("DARNER_DATA_DIR"));
            home = Resolve(Outside("DARNER_HOME"));
            if (home == null)
            {
                var values = ReadChoices(Path.Combine(original, "folders.txt"));
                if (!values.TryGetValue("DARNER_HOME", out var choice) && !values.ContainsKey("MOVE_HOME_FROM"))
                {
                    data ??= Resolve(environment("VICTORY_DATA_DIR"));
                    choice = environment("VICTORY_HOME");
                }
                home = Resolve(choice) ?? original;
                previous = Resolve(values.GetValueOrDefault("MOVE_HOME_FROM"));
            }
            if (previous == null || string.Equals(previous, home, StringComparison.OrdinalIgnoreCase))
                data ??= Path.Combine(home, "data");
            return new(data, home, previous);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(data, home, previous);
        }
    }

    private static Dictionary<string, string> ReadChoices(string file)
    {
        var choices = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 64 * 1024) throw new IOException("Invalid Darner folders.txt.");
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            while (reader.ReadLine() is { } line)
            {
                var index = line.IndexOf('=');
                if (index < 1) continue;
                var key = line[..index].Trim();
                if (key is "DARNER_HOME" or "MOVE_HOME_FROM") choices[key] = line[(index + 1)..].Trim();
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        return choices;
    }
}
