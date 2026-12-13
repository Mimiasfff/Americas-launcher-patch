// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.Json;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

public static class Paths
{
    public const string PortableMarker = "portable.txt";
    public const string PortableFolder = "LauncherData";
    public static readonly bool IsPortable = File.Exists(Path.Combine(LauncherUpdateService.InstallDir, PortableMarker));
    public static readonly string DataHome = IsPortable
        ? Path.Combine(LauncherUpdateService.InstallDir, PortableFolder)
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string Root = Path.Combine(DataHome, "AmericasLauncher");

    public static string ConfigFile => Path.Combine(Root, "config.json");
}

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string BackupFile => Paths.ConfigFile + ".bak";

    public AppConfig Load()
    {
        if (TryRead(Paths.ConfigFile) is { } config) return config;
        try
        {
            if (File.Exists(Paths.ConfigFile))
            {
                File.Copy(Paths.ConfigFile, Paths.ConfigFile + ".corrupt", overwrite: true);
                File.Delete(Paths.ConfigFile);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {   }
        return TryRead(BackupFile) ?? new AppConfig();
    }

    private static AppConfig? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public event Action<Exception>? SaveFailed;

    public void Save(AppConfig config)
    {
        try { SaveOrThrow(config); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            SaveFailed?.Invoke(ex);
        }
    }

    internal void SaveOrThrow(AppConfig config)
    {
        Directory.CreateDirectory(Paths.Root);
        var temp = Paths.ConfigFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(config, Options));
            if (File.Exists(Paths.ConfigFile)) File.Replace(temp, Paths.ConfigFile, BackupFile, ignoreMetadataErrors: true);
            else File.Move(temp, Paths.ConfigFile);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static List<RunnerProfile> LoadProfiles() =>
        LoadRunnerList(Path.Combine(AppContext.BaseDirectory, "Data", "runners.json"), ReadEmbeddedRunners());

    internal static List<RunnerProfile> LoadRunnerList(string path, string embedded)
    {
        var shippedPath = path + ".shipped";
        var onDisk = TryReadText(path);
        if (ParseRunners(embedded) is not { } bundled)
            return onDisk == null ? new() : ParseRunners(onDisk) ?? new();
        if (onDisk == null && File.Exists(path)) return bundled;
        var shipped = TryReadText(shippedPath);

        if (onDisk != null && (onDisk == embedded || shipped == embedded || shipped == null || ParseRunners(shipped) == null)
            && ParseRunners(onDisk) is { } kept)
        {
            if (shipped != embedded) TryWrite(shippedPath, embedded, File.Exists(shippedPath));
            return kept;
        }

        string? backup = null;
        if (onDisk != null && (onDisk != shipped || ParseRunners(onDisk) == null))
            backup = File.Exists(path + ".bak") ? $"{path}.{Guid.NewGuid():N}.bak" : path + ".bak";
        if (TryWrite(path, embedded, onDisk != null, backup))
            TryWrite(shippedPath, embedded, File.Exists(shippedPath));
        return bundled;
    }

    internal static List<RunnerProfile>? ParseRunners(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<RunnerProfile>>(json);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return list is { Count: > 0 } && list.All(p => p != null && !string.IsNullOrWhiteSpace(p.Id) && ids.Add(p.Id))
                ? list : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? TryReadText(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool TryWrite(string path, string text, bool replace, string? backup = null)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, text);
            if (replace) File.Replace(temp, path, backup);
            else File.Move(temp, path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    private static string ReadEmbeddedRunners()
    {
        using var stream = typeof(ConfigService).Assembly.GetManifestResourceStream("Data/runners.json");
        if (stream == null) return "[]";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
