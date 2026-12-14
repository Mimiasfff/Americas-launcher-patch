using System.Diagnostics;

namespace Mimi;

static class Desktop
{
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static IEnumerable<string> LikelyFolders()
    {
        yield return Downloads();
        yield return Path.Combine(Home, "Applications");
        yield return Path.Combine(Home, "Games");
        yield return Home;
    }

    static string Downloads()
    {
        try
        {
            string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(Home, ".config");
            string dirs = Path.Combine(config, "user-dirs.dirs");
            if (File.Exists(dirs))
                foreach (var line in File.ReadLines(dirs))
                {
                    if (!line.StartsWith("XDG_DOWNLOAD_DIR=", StringComparison.Ordinal)) continue;
                    string value = line["XDG_DOWNLOAD_DIR=".Length..].Trim().Trim('"').Replace("$HOME", Home);
                    if (Path.IsPathFullyQualified(value)) return value;
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(Home, "Downloads");
    }

    public static void Reveal(string file)
    {
        var show = new ProcessStartInfo("dbus-send") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "--type=method_call",
            "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems", "array:string:" + new Uri(file).AbsoluteUri, "string:" })
            show.ArgumentList.Add(arg);
        try
        {
            using var process = Process.Start(show);
            if (process != null && process.WaitForExit(5000) && process.ExitCode == 0) return;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        Open(Path.GetDirectoryName(file)!);
    }

    public static void Open(string path)
    {
        var open = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
        open.ArgumentList.Add(path);
        using var process = Process.Start(open) ?? throw new IOException("Could not start xdg-open.");
    }
}
