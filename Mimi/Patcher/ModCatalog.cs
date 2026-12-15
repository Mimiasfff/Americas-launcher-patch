using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace AmericasLauncher.Services;

internal sealed record ModListing(string Id, string Name, string Repo, string Category,
    string Summary, string Version = "", string Windows = "", DateTimeOffset Added = default, int Stars = 0,
    bool HasGuide = false)
{
    public string Project => $"https://github.com/{Repo}";
    public string Guide => HasGuide ? $"{ModCatalog.Site}/{Id}" : Project + "#readme";
    public string Releases => Project + "/releases/latest";
    public override string ToString() => Name;
    public bool Matches(string term) => new[] { Name, Repo, Summary, Windows, Version, Category }
        .Any(s => s.Contains(term, StringComparison.OrdinalIgnoreCase));
}

internal static class ModCatalog
{
    public const string Site = "https://portwatchvi.com/mods";

    // Add future projects here. Both Windows interfaces use this list, even offline.
    public static readonly IReadOnlyList<ModListing> MimiMods = [
        new("mimi-police", "Mimi's Police settings", "Mimiasfff/Mimis-police-overhall", "Gameplay",
            "Speed limits, traffic stops and a speedometer for offline story mode. Requires VISE 0.6.0 with the overlay and Luau enabled. Close the game and extract the ZIP before using Install.cmd.",
            Windows: "Larp · Vodka")
    ];

    static readonly HttpClient Http = new(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    }) { MaxResponseContentBufferSize = 4 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<IReadOnlyList<ModListing>> LoadAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Site);
        request.Headers.UserAgent.ParseAdd("Mimi-AmericasLauncher/1.0");
        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return await Task.Run(() => Parse(html), token).ConfigureAwait(false);
    }

    internal static IReadOnlyList<ModListing> Parse(string html)
    {
        var doc = new HtmlAgilityPack.HtmlDocument { OptionMaxNestedChildNodes = 128 };
        doc.LoadHtml(html);
        static string Clean(string value, int limit)
        {
            var s = WebUtility.HtmlDecode(value).Trim();
            if (s.Length > limit || s.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)
                || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')) return "";
            return Regex.Replace(s, @"\s+", " ");
        }
        var mods = new List<ModListing>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in doc.DocumentNode.Descendants("article"))
        {
            string Attr(string key, int limit = 100) => Clean(card.GetAttributeValue("data-" + key, ""), limit);
            var id = Attr("entry");
            var link = card.SelectSingleNode(".//h3/a");
            var name = Clean(link?.InnerText ?? "", 140);
            var source = Attr("repo", 240);
            const string prefix = "https://github.com/";
            if (name == "" || !Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z")
                || link == null
                || !source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            bool hasGuide = link.GetAttributeValue("data-detail", "") == id;
            if (!hasGuide && link.GetAttributeValue("href", "") != source + "#readme") continue;
            var repo = source[prefix.Length..].TrimEnd('/');
            if (!Regex.IsMatch(repo, @"\A[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_][A-Za-z0-9._-]*\z")
                || !ids.Add(id)) continue;
            DateTimeOffset.TryParse(Attr("added"), out var added);
            int.TryParse(Attr("stars"), out int stars);
            mods.Add(new(id, name, repo, Attr("type") is { Length: > 0 } type ? type : "Other",
                Clean(card.SelectSingleNode("./p")?.InnerText ?? "", 800), Attr("v"),
                Attr("win", 400).Replace("|", " · "), added, Math.Max(0, stars), hasGuide));
        }
        if (mods.Count == 0) throw new InvalidDataException("Portwatch returned no readable mods. Try Refresh or open the site.");
        return mods;
    }
}
