using System.Text.Json;

namespace Mimi;

internal sealed record PlayRunner(string Id, string Name, bool Console, string Kind)
{
    public override string ToString() => Kind.Length == 0 ? Name : $"{Name}  ·  {Kind}";
}

internal sealed record LauncherSetup(string Root, IReadOnlyList<PlayRunner> Runners, string? Preferred, string GameExe, bool Discord)
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string DataRoot(string? launcher)
    {
        string? dir = string.IsNullOrEmpty(launcher) ? null : Path.GetDirectoryName(Path.GetFullPath(launcher));
        string home = dir != null && File.Exists(Path.Combine(dir, "portable.txt")) ? Path.Combine(dir, "LauncherData") : Local;
        return Path.Combine(home, "AmericasLauncher");
    }

    static JsonElement Config(string root)
    {
        foreach (string name in new[] { "config.json", "config.json.bak" })
        {
            try
            {
                string file = Path.Combine(root, name);
                if (!File.Exists(file) || new FileInfo(file).Length > 4 << 20) continue;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    static bool CnfFiles(string folder) => Directory.Exists(folder)
        && ((File.Exists(Path.Combine(folder, "bin", "larp.exe"))
             && (File.Exists(Path.Combine(folder, "series-s.cmd")) || File.Exists(Path.Combine(folder, "series-x.cmd"))))
            || (File.Exists(Path.Combine(folder, "bin", "launch.ps1")) && File.Exists(Path.Combine(folder, "play.cmd"))));

    public static LauncherSetup Read(string root, string runnersJson)
    {
        var config = Config(root);
        string Text(string name) => config.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        string Or(string value, string fallback) => value.Length > 0 ? value : fallback;
        IEnumerable<JsonProperty> Fields(string name) =>
            config.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v.EnumerateObject() : [];
        IEnumerable<string> Items(string name) =>
            config.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!) : [];
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var installed = Fields("InstalledVersions").Select(p => p.Name).ToHashSet(ignoreCase);
        var added = Items("AddedCustomRunners").ToHashSet(ignoreCase);
        var names = Fields("CustomRunnerNames").Where(p => p.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(p => p.Name, p => p.Value.GetString()!.Trim(), ignoreCase);
        string home = Path.GetDirectoryName(root)!;
        string runnersRoot = Or(Text("CustomRunnersDir"), root);
        bool Released(string id) => File.Exists(Path.Combine(runnersRoot, "releases", id, ".al-release.txt"));

        var list = new List<PlayRunner>();
        using (var profiles = JsonDocument.Parse(runnersJson))
        {
            foreach (var p in profiles.RootElement.EnumerateArray())
            {
                string id = p.GetProperty("id").GetString()!;
                string name = p.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
                bool console = p.TryGetProperty("launchArgs", out var a) && (a.GetString() ?? "").Contains("--execute");
                bool custom = id.StartsWith("custom", StringComparison.OrdinalIgnoreCase);
                if (custom && !added.Contains(id)) continue;
                bool ready = id == "nvidia"
                    ? Text("NvidiaFolder") is { Length: > 0 } darner && File.Exists(Path.Combine(darner, "darner.exe"))
                    : installed.Contains(id) || Released(id);
                if (!ready) continue;
                string kind = custom ? "Custom " + (id.Length > 6 ? id[6..] : "1") : "";
                if (custom && names.TryGetValue(id, out var own) && own.Length > 0) name = own;
                list.Add(new(id, id == "nvidia" ? "Darner" : name, console && id != "nvidia", kind));
            }
        }
        if (File.Exists(Path.Combine(Or(Text("FoxHoundFolder"), Path.Combine(root, "foxhound")), "Foxhound.exe")))
            list.Add(new("foxhound", "FoxHound", false, ""));
        if (Text("ReVIctoryFolder") is { Length: > 0 } revi && File.Exists(Path.Combine(revi, "victory.exe")))
            list.Add(new("revictory", "ReVIctory", false, ""));
        foreach (var (id, name, folder, console) in new[] {
            ("cnf-original", "Original CNF", Or(Text("CnfFolder"), Path.Combine(home, "CNF-Larp")), true),
            ("cnf-community", "Larpcity (Community)", Or(Text("CnfCommunityFolder"), Path.Combine(home, "CNF-Larp-Community")), true),
            ("cnf-amd", "Larp-AMD", Or(Text("CnfAmdFolder"), Path.Combine(home, "CNF-Larp-AMD")), true),
            ("cnf-gimzzy", "Gimzzy", Path.Combine(Local, "gimzzylarp"), false) })
            if (CnfFiles(folder)) list.Add(new(id, name, console, "Larp based"));

        var recent = Fields("PlayTime")
            .Select(p => (Id: p.Name.Replace(':', '-'), When: p.Value.ValueKind == JsonValueKind.Object
                && p.Value.TryGetProperty("LastPlayed", out var t) && t.TryGetDateTimeOffset(out var d) ? d : DateTimeOffset.MinValue))
            .OrderByDescending(x => x.When).Select(x => x.Id);
        string? preferred = Items("FavoriteRunnerIds").Concat(recent).Append(Text("SelectedRunnerId"))
            .FirstOrDefault(id => list.Any(r => ignoreCase.Equals(r.Id, id)));
        bool discord = !config.TryGetProperty("DiscordRpcEnabled", out var rpc) || rpc.ValueKind != JsonValueKind.False;
        return new(root, list, preferred, Text("GameExe"), discord);
    }
}
