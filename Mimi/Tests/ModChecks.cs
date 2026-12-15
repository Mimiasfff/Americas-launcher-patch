using AmericasLauncher.Services;

static class ModChecks
{
    public static void Run()
    {
        const string card = """
            <article data-entry="city" data-type="Driving" data-v="v2" data-win="Vodka|LarpCity"
              data-repo="https://github.com/author/city">
              <h3><a data-detail="city" href="/mods/city">City &amp; Coast</a></h3>
              <p>Roads &amp; <b>traffic</b>.</p>
            </article>
            """;
        var result = ModCatalog.Parse(card + card + card.Replace("city", "second")
            .Replace("github.com/", "github.com.evil/") + card.Replace("city", "../escape"));
        if (result.Single() is not { Name: "City & Coast", Category: "Driving", Version: "v2",
            Summary: "Roads & traffic.", Windows: "Vodka · LarpCity", Guide: "https://portwatchvi.com/mods/city" } mod
            || !mod.Matches("AUTHOR") || !mod.Matches("traffic") || mod.Matches("unknown"))
            throw new Exception("Unexpected Portwatch card or search result.");
        var readme = card.Replace("data-detail=\"city\" href=\"/mods/city\"", "data-source href=\"https://github.com/author/city#readme\"");
        if (ModCatalog.Parse(readme).Single().Guide != "https://github.com/author/city#readme")
            throw new Exception("Missing project README fallback.");
        try { ModCatalog.Parse("<html>offline</html>"); throw new Exception("An empty page replaced the catalog."); }
        catch (InvalidDataException) { }
        if (ModCatalog.MimiMods.Select(m => m.Id).Distinct().Count() != ModCatalog.MimiMods.Count
            || !ModCatalog.MimiMods.Any(m => m.Releases == "https://github.com/Mimiasfff/Mimis-police-overhall/releases/latest"))
            throw new Exception("Mimi's Mods must have unique IDs and include the police mod.");
        Console.WriteLine("PASS: Portwatch cards, links, duplicate filtering, search and Mimi's Mods.");
    }
}
