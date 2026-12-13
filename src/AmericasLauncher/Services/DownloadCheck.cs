using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace AmericasLauncher.Services;

internal static class DownloadCheck
{
    internal static Func<string, string, bool> Confirm = AskPlayer;

    public static async Task EnsureAsync(HttpClient http, string url, Stream content, CancellationToken ct = default)
    {
        if (!TryReleaseApi(url, out var api, out var file)) return;
        content.Position = 0;
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(content, ct)).ToLowerInvariant();
        content.Position = 0;

        var published = await PublishedAsync(http, api, file, ct);
        if (published.Length > 0)
        {
            if (!published.Contains(actual))
                throw new InvalidDataException($"{file} does not match the SHA-256 its publisher lists, so it was not installed.");
            return;
        }
        if (!Confirm(file, actual))
            throw new InvalidDataException($"{file} was not installed: it could not be checked.");
    }

    public static async Task EnsureFileAsync(HttpClient http, string url, string path, CancellationToken ct = default)
    {
        try
        {
            await using var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            await EnsureAsync(http, url, content, ct);
        }
        catch (InvalidDataException)
        {
            try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    internal static bool TryReleaseApi(string url, out string api, out string file)
    {
        api = file = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.IndexOf(parts, "releases");
        if (at < 2 || parts.Length != at + 4 || parts[at + 1] != "download") return false;
        var repo = string.Join('/', parts[..at]);
        var root = uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            ? "https://api.github.com/repos/" : $"{uri.Scheme}://{uri.Authority}/api/v1/repos/";
        api = $"{root}{repo}/releases/tags/{parts[at + 2]}";
        file = Uri.UnescapeDataString(parts[at + 3]);
        return true;
    }

    internal static string[] PublishedHashes(string releaseJson, string file)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("assets", out var assets)) return [];
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name) || name.GetString() != file) continue;
            if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String
                && digest.GetString() is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                return [d[7..].ToLowerInvariant()];
        }
        var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString()! : "";
        const string Hex = "(?<![0-9a-fA-F])([0-9a-fA-F]{64})(?![0-9a-fA-F])";
        var n = Regex.Escape(file);
        var named = Regex.Matches(notes, $@"(?<![\w.\-]){n}[`*\s|:=]*(?:\([^)\r\n]*\)|inside it)?[`*\s|:=]*{Hex}", RegexOptions.IgnoreCase)
            .Concat(Regex.Matches(notes, $@"^[ \t`]*{Hex}[` \t]+\*?{n}[` \t\r]*$", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            .Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct().ToArray();
        if (named.Length > 0) return named;
        var all = Regex.Matches(notes, Hex);
        return all.Count == 1 && assets.GetArrayLength() == 1 ? [all[0].Value.ToLowerInvariant()] : [];
    }

    private static async Task<string[]> PublishedAsync(HttpClient http, string api, string file, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, api);
            request.Headers.UserAgent.ParseAdd("AmericasLauncher");
            using var response = await http.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? PublishedHashes(await response.Content.ReadAsStringAsync(ct), file) : [];
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException) { return []; }
    }

    private static bool AskPlayer(string file, string sha256)
    {
        if (Application.Current is not { } app) return false;
        return app.Dispatcher.Invoke(() => LocBox.Show(
            $"{file}\n\n{Localizer.T("This download cannot be checked: its publisher lists no SHA-256, or the list could not be read.")}"
            + $"\n\nSHA-256: {sha256}\n\n{Localizer.T("You can look this value up on virustotal.com. Install the file?")}",
            "Unverified download", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes);
    }
}
