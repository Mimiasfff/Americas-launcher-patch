// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

public sealed record FoundInstall(string RunnerId, string Folder, string Exe);

public static class InstallFinder
{
    public const string CnfOriginal = "cnf-original";
    public const string CnfCommunity = "cnf-community";
    public const string CnfAmd = "cnf-amd";
    public const string CnfOwn = "cnf-own";
    public const string VictoryOwn = "victory-own";

    public static IReadOnlyList<string> VictorySlots(FoundInstall found) =>
        string.Equals(Path.GetDirectoryName(found.Exe), found.Folder, StringComparison.OrdinalIgnoreCase)
            ? new[] { "revictory", "sandbar", "victory-bogdy" }
            : new[] { "sandbar", "victory-bogdy" };

    private static readonly (string Exe, string Id)[] NamedExes =
    {
        ("vodka.exe", "vodka"), ("darner.exe", "nvidia"), ("foxhound.exe", "foxhound"), ("MiniXS.exe", "minixs"),
    };

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "$Recycle.Bin", "System Volume Information", "ProgramData", "AppData", "Recovery",
        "node_modules", ".git", "target", "WindowsApps", "WinSxS",
    };

    public static IReadOnlyList<FoundInstall> Identify(string folder, IReadOnlyDictionary<string, string> gitUrls)
    {
        var found = new List<FoundInstall>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return found;
        var release = Path.Combine(folder, "target", "release");

        foreach (var (name, id) in NamedExes)
        {
            var exe = File.Exists(Path.Combine(folder, name)) ? Path.Combine(folder, name) : Path.Combine(release, name);
            if (File.Exists(exe)) found.Add(new(id, RootOf(exe), exe));
        }

        var larp = Path.Combine(folder, "bin", "larp.exe");
        if (File.Exists(larp) && (File.Exists(Path.Combine(folder, "series-s.cmd")) || File.Exists(Path.Combine(folder, "series-x.cmd"))))
            found.Add(new(CnfVariant(folder), folder, larp));

        var built = File.Exists(Path.Combine(release, "victory.exe"));
        var victory = built ? Path.Combine(release, "victory.exe") : Path.Combine(folder, "victory.exe");
        if (File.Exists(victory))
        {
            var root = RootOf(victory);
            var origin = ReadText(Path.Combine(root, ".git", "config"));
            var owner = origin == "" ? null : gitUrls.FirstOrDefault(g => g.Key != "vodka" && Matches(origin, g.Value)).Key;
            found.Add(new(owner ?? VictoryOwn, root, victory));
        }
        return found;
    }

    public static FoundInstall? Find(string runnerId, string folder, IReadOnlyDictionary<string, string> gitUrls)
    {
        if (!Directory.Exists(folder)) return null;
        foreach (var dir in new[] { folder, RootOf(Path.Combine(folder, "x")) }.Concat(Children(folder)))
        {
            var match = Identify(dir, gitUrls).FirstOrDefault(f => f.RunnerId == runnerId
                || (f.RunnerId == VictoryOwn && VictorySlots(f).Contains(runnerId)));
            if (match != null) return match with { RunnerId = runnerId };
            if (runnerId.StartsWith("custom", StringComparison.Ordinal) && dir == folder)
            {
                var exe = new[] { Path.Combine(dir, "target", "release", "victory.exe"), Path.Combine(dir, "victory.exe") }
                    .FirstOrDefault(File.Exists);
                if (exe != null) return new(runnerId, RootOf(exe), exe);
            }
        }
        return null;
    }

    public static string RootOf(string exe)
    {
        var dir = Path.GetDirectoryName(exe) ?? "";
        var parent = Path.GetDirectoryName(dir);
        return parent != null && Path.GetFileName(dir).Equals("release", StringComparison.OrdinalIgnoreCase)
               && Path.GetFileName(parent).Equals("target", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(parent) ?? dir
            : dir;
    }

    public static void Search(IEnumerable<string> roots, IReadOnlyDictionary<string, string> gitUrls,
        Action<FoundInstall> found, Action<string>? visiting, CancellationToken ct, int maxDepth = 5) =>
        Walk(roots, dir =>
        {
            var installs = Identify(dir, gitUrls);
            foreach (var install in installs) found(install);
            return installs.Count > 0;
        }, visiting, ct, maxDepth);

    public static IReadOnlyList<string> DefaultRoots() =>
        new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            }.Where(Directory.Exists)
            .Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName))
            .ToList();

    internal static void Walk(IEnumerable<string> roots, Func<string, bool> holds, Action<string>? visiting, CancellationToken ct, int maxDepth)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Dir, int Depth)>(roots.Where(r => r.Length > 0 && seen.Add(r)).Select(r => (r, 0)));
        var visited = 0;
        while (queue.Count > 0 && !ct.IsCancellationRequested)
        {
            var (dir, depth) = queue.Dequeue();
            if (visited++ % 200 == 0) visiting?.Invoke(dir);
            if (holds(dir) || depth >= maxDepth) continue;
            foreach (var child in Children(dir).Where(seen.Add)) queue.Enqueue((child, depth + 1));
        }
    }

    private static string[] Children(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateDirectories("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
                })
                .Where(d => !Skipped.Contains(d.Name))
                .Select(d => d.FullName)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Array.Empty<string>();
        }
    }

    private static string CnfVariant(string folder)
    {
        var build = ReadText(Path.Combine(folder, "BUILD.txt"));
        if (build.StartsWith("LarpCity", StringComparison.OrdinalIgnoreCase)) return CnfCommunity;
        if (build.Contains("iceboerg00/larp-amd", StringComparison.OrdinalIgnoreCase)) return CnfAmd;
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Equals("CNF-Larp", StringComparison.OrdinalIgnoreCase)
            ? CnfOriginal
            : CnfOwn;
    }

    public static string Describe(string folder)
    {
        var line = ReadText(Path.Combine(folder, "BUILD.txt")).Split('\n')[0].Trim();
        var hash = line.IndexOf(" - bin", StringComparison.OrdinalIgnoreCase);
        return hash > 0 ? line[..hash] : line;
    }

    private static bool Matches(string gitConfig, string url)
    {
        url = url.Trim().TrimEnd('/');
        if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) url = url[..^4];
        return url.Length > 0 && gitConfig.Contains(url, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadText(string file)
    {
        try { return File.Exists(file) && new FileInfo(file).Length < 64 * 1024 ? File.ReadAllText(file) : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}
