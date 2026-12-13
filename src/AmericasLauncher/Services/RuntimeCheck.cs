using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace AmericasLauncher.Services;

public static class RuntimeCheck
{
    public sealed record RuntimeFile(string Component, string Path, string Sha256);
    public sealed record RuntimeSet(string Runner, List<RuntimeFile> Files);
    public sealed record ComponentResult(string Name, int Ok, int Total);
    public sealed record RuntimeResult(List<ComponentResult> Components)
    {
        public int Ok => Components.Sum(c => c.Ok);
        public int Total => Components.Sum(c => c.Total);
    }

    private static readonly ConcurrentDictionary<string, (long Length, long Ticks, bool Ok)> _cache = new();

    public static Dictionary<string, RuntimeSet> Manifest()
    {
        try
        {
            using var stream = typeof(RuntimeCheck).Assembly.GetManifestResourceStream("Data/runtimes.json");
            if (stream == null) return new();
            var list = JsonSerializer.Deserialize<List<RuntimeSet>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (list ?? new()).ToDictionary(s => s.Runner, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException) { return new(); }
    }

    public static async Task<RuntimeResult> VerifyAsync(RuntimeSet set, string root)
    {
        var results = new List<ComponentResult>();
        foreach (var group in set.Files.GroupBy(f => f.Component))
        {
            int ok = 0;
            foreach (var file in group)
                if (await MatchesAsync(Path.Combine(root, file.Path), file.Sha256)) ok++;
            results.Add(new ComponentResult(group.Key, ok, group.Count()));
        }
        return new RuntimeResult(results);
    }

    private static async Task<bool> MatchesAsync(string full, string expected)
    {
        var info = new FileInfo(full);
        if (!info.Exists) return false;
        var key = full + "|" + expected;
        if (_cache.TryGetValue(key, out var hit) && hit.Length == info.Length && hit.Ticks == info.LastWriteTimeUtc.Ticks)
            return hit.Ok;
        bool ok;
        try
        {
            await using var fs = File.OpenRead(full);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs));
            ok = string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
        _cache[key] = (info.Length, info.LastWriteTimeUtc.Ticks, ok);
        return ok;
    }
}
