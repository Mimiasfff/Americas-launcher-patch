// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const string RadioApi = "https://api.github.com/repos/kunaiss/GTA-6-Custom-Radio-Station/releases/latest";
    private const string RadioReleasesApi = "https://api.github.com/repos/kunaiss/GTA-6-Custom-Radio-Station/releases?per_page=30";
    private const string RadioPage = "https://github.com/kunaiss/GTA-6-Custom-Radio-Station";
    private const string RadioZip = "GTA6-Custom-Radio.zip";
    private const string RadioInstaller = "Install-GTA6-Custom-Radio.cmd";
    private const string RadioAsi = "gta6-custom-radio.asi";
    private const string RadioDataName = "gta6-custom-radio";

    private string? _radioLatestTag;
    private string? _radioLatestUrl;
    private bool _radioBusy;

    private List<KeroseneTarget> RadioTargets() =>
        KeroseneTargets().Where(t => t.Kind == KeroseneService.Kind.Larp && !t.ByName).ToList();

    private static string? RadioExeDir(KeroseneTarget t)
    {
        var folder = t.Folder();
        return string.IsNullOrWhiteSpace(folder) ? null : Path.GetDirectoryName(Path.Combine(folder, t.Exe));
    }

    private List<(KeroseneTarget T, string ExeDir)> RadioInstalledRows()
    {
        var rows = new List<(KeroseneTarget, string)>();
        foreach (var t in RadioTargets())
        {
            var dir = RadioExeDir(t);
            if (dir != null && File.Exists(Path.Combine(dir, "plugins", RadioAsi))) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshRadioPanel()
    {
        if (RadioInstallButton == null) return;
        var installed = RadioInstalledRows();
        var names = installed.Select(r => r.T.Name).ToList();
        var tags = installed.Select(r => _config.RadioInstalled.TryGetValue(r.T.Name, out var tag) ? tag : "?").ToList();
        var hasUpdate = _radioLatestTag != null && installed.Any(r =>
            !string.Equals(_config.RadioInstalled.GetValueOrDefault(r.T.Name), _radioLatestTag, StringComparison.OrdinalIgnoreCase));

        RadioInstallButton.IsEnabled = !_radioBusy;
        RadioCheckButton.IsEnabled = !_radioBusy;
        RadioMusicButton.IsEnabled = !_radioBusy && installed.Count > 0;
        RadioDeleteButton.IsEnabled = !_radioBusy && installed.Count > 0;

        RadioRunnersText.Text = installed.Count == 0
            ? "Not installed for any runner."
            : "Installed for: " + string.Join(", ", names.Select((n, i) => $"{n} ({tags[i]})"));

        RadioStatusText.Text = _radioBusy ? "Working..."
            : _radioLatestTag == null ? ""
            : hasUpdate ? $"Update available: {_radioLatestTag}"
            : installed.Count == 0 ? $"Latest version: {_radioLatestTag}"
            : $"Up to date ({_radioLatestTag}).";
    }

    private static (string Tag, string Url) RadioReadRelease(System.Text.Json.JsonElement release)
    {
        var tag = JsonText(release, "tag_name");
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (string.Equals(JsonText(asset, "name"), RadioZip, StringComparison.OrdinalIgnoreCase))
                    return (tag, JsonText(asset, "browser_download_url"));
            }
        }
        return (tag, "");
    }

    private async Task<bool> RadioFetchLatestAsync()
    {
        try
        {
            using var resp = await ApiHttp.GetAsync(RadioApi);
            resp.EnsureSuccessStatusCode();
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var (tag, url) = RadioReadRelease(doc.RootElement);
            if (tag.Length == 0 || url.Length == 0) throw new InvalidOperationException("the newest release has no " + RadioZip + ".");
            _radioLatestTag = tag;
            _radioLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            _radioLatestTag = null;
            _radioLatestUrl = null;
            LocBox.Show("Could not read the GTA6 Custom Radio release page: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private static async Task<List<(string Tag, string Url)>> RadioFetchReleasesAsync()
    {
        var list = new List<(string Tag, string Url)>();
        using var resp = await ApiHttp.GetAsync(RadioReleasesApi);
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return list;
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            var (tag, url) = RadioReadRelease(release);
            if (tag.Length > 0 && url.Length > 0) list.Add((tag, url));
        }
        return list;
    }

    private async void RadioCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_radioBusy) return;
        _radioBusy = true;
        RefreshRadioPanel();
        try { await RadioFetchLatestAsync(); }
        finally { _radioBusy = false; }
        RefreshRadioPanel();
    }

    private void RadioGitHub_Click(object sender, RoutedEventArgs e) =>
        AmericasLauncher.Services.ExternalLink.Open(RadioPage);

    private void RadioMusic_Click(object sender, RoutedEventArgs e)
    {
        var installed = RadioInstalledRows();
        if (installed.Count == 0) return;
        var music = Path.Combine(installed[0].ExeDir, "plugins", RadioDataName, "music");
        try
        {
            Directory.CreateDirectory(music);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{music}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not open the music folder: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RadioDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_radioBusy) return;
        var installed = RadioInstalledRows();
        if (installed.Count == 0) return;
        if (LocBox.Show("Remove GTA6 Custom Radio from: " + string.Join(", ", installed.Select(r => r.T.Name)) +
                "? Your music and settings are kept. VISE stays installed. Close the game first.",
                "GTA6 Custom Radio", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _ = RadioUninstallAsync(installed.Select(r => (r.T, r.T.Folder()!)).ToList());
    }

    private async Task RadioUninstallAsync(List<(KeroseneTarget T, string Folder)> rows)
    {
        _radioBusy = true;
        RefreshRadioPanel();
        string? pkg = null;
        try
        {
            var release = await RadioLatestForScriptAsync();
            pkg = release;
        }
        catch (Exception ex)
        {
            _radioBusy = false;
            RefreshRadioPanel();
            LocBox.Show("Could not get the GTA6 Custom Radio installer to remove it: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _radioBusy = false;
        var cmds = rows.Select(r => new[] { "/uninstall", r.Folder }).ToList();
        foreach (var r in rows) _config.RadioInstalled.Remove(r.T.Name);
        _configService.Save(_config);
        RadioRun(pkg!, cmds, "Remove GTA6 Custom Radio", "Running the GTA6 Custom Radio uninstaller...");
    }

    private List<(KeroseneTarget T, string Folder)>? RadioAskRunners()
    {
        var rows = new List<(KeroseneTarget T, string Folder, CheckBox Box)>();
        foreach (var t in RadioTargets())
        {
            var f = t.Folder();
            if (string.IsNullOrWhiteSpace(f) || !File.Exists(Path.Combine(f, t.Exe))) continue;
            var box = new CheckBox
            {
                Content = $"{t.Name}   ({f})",
                IsChecked = RadioExeDir(t) is { } d && File.Exists(Path.Combine(d, "plugins", RadioAsi)),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary")
            };
            rows.Add((t, f, box));
        }
        if (rows.Count == 0)
        {
            LocBox.Show("No larp or Vodka runner with its game exe was found. Set the runner's folder first (under its Play button).",
                "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }

        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("GTA6 Custom Radio", 480, 200 + rows.Count * 36);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var body = new List<UIElement> { Txt("Install into the plugins folder of:", 14, "Text.Heading") };
        body.AddRange(rows.Select(r => (UIElement)r.Box));
        win.Content = DialogLayout(body, ok, cancel);
        win.ShowDialog();
        if (!picked) return null;
        return rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Folder)).ToList();
    }

    private void RadioInstallMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_radioBusy) return;
        RadioInstallMenu.IsOpen = true;
    }

    private async void RadioInstallLatest_Click(object sender, RoutedEventArgs e)
    {
        RadioInstallMenu.IsOpen = false;
        if (_radioBusy) return;
        if (_radioLatestTag == null || _radioLatestUrl == null)
        {
            _radioBusy = true;
            RefreshRadioPanel();
            try { await RadioFetchLatestAsync(); }
            finally { _radioBusy = false; }
            RefreshRadioPanel();
            if (_radioLatestTag == null || _radioLatestUrl == null) return;
        }
        await RadioInstallAsync(_radioLatestTag!, _radioLatestUrl!);
    }

    private async void RadioInstallOld_Click(object sender, RoutedEventArgs e)
    {
        RadioInstallMenu.IsOpen = false;
        if (_radioBusy) return;

        _radioBusy = true;
        RefreshRadioPanel();
        List<(string Tag, string Url)> releases;
        try { releases = await RadioFetchReleasesAsync(); }
        catch (Exception ex)
        {
            LocBox.Show("Could not read the GTA6 Custom Radio releases: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            _radioBusy = false;
            RefreshRadioPanel();
        }
        if (releases.Count == 0)
        {
            LocBox.Show("No GTA6 Custom Radio release with " + RadioZip + " was found.", "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (tag, url) = RadioPickRelease(releases);
        if (tag == null || url == null) return;
        await RadioInstallAsync(tag, url);
    }

    private (string? Tag, string? Url) RadioPickRelease(List<(string Tag, string Url)> releases)
    {
        var win = NewDialog("Install an older GTA6 Custom Radio", 520, 560);
        string? pickedTag = null, pickedUrl = null;
        var stack = new StackPanel();
        foreach (var (tag, url) in releases)
        {
            var label = tag + (string.Equals(tag, _radioLatestTag, StringComparison.OrdinalIgnoreCase) ? "  (newest)" : "");
            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += (_, _) =>
            {
                pickedTag = tag;
                pickedUrl = url;
                win.Close();
            };
            stack.Children.Add(button);
        }
        var close = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[]
        {
            Txt("Choose a GTA6 Custom Radio version to download:", 14, "Text.Heading"),
            new ScrollViewer { Content = stack, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        }, close);
        win.ShowDialog();
        return (pickedTag, pickedUrl);
    }

    private async Task RadioInstallAsync(string tag, string url)
    {
        var chosen = RadioAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _radioBusy = true;
        RefreshRadioPanel();
        string pkg;
        try
        {
            pkg = await RadioDownloadAndUnpackAsync(tag, url);
        }
        catch (Exception ex)
        {
            _radioBusy = false;
            RefreshRadioPanel();
            LocBox.Show("Could not download GTA6 Custom Radio: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var cmds = new List<string[]>();
        foreach (var (t, folder) in chosen)
        {
            var exeDir = RadioExeDir(t) ?? folder;
            var args = new List<string> { "/install", folder };
            if (File.Exists(Path.Combine(exeDir, "vise_core.dll"))) args.Add("/skipvise");
            cmds.Add(args.ToArray());
            _config.RadioInstalled[t.Name] = tag;
        }
        _configService.Save(_config);
        _radioBusy = false;
        RadioRun(pkg, cmds, $"Install GTA6 Custom Radio {tag} for {string.Join(", ", chosen.Select(c => c.T.Name))}",
            "Running the GTA6 Custom Radio installer...");
    }

    private async Task<string> RadioDownloadAndUnpackAsync(string tag, string url)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmericasLauncher", "radio",
            System.Text.RegularExpressions.Regex.Replace(tag, @"[^\w.\-]", "_"));
        var pkg = Path.Combine(root, "package");
        if (File.Exists(Path.Combine(pkg, RadioInstaller))) return pkg;

        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        var zip = Path.Combine(root, RadioZip);
        using (var resp = await NvidiaHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(zip);
            await resp.Content.CopyToAsync(fs);
        }
        await DownloadCheck.EnsureFileAsync(NvidiaHttp, url, zip);
        ZipFile.ExtractToDirectory(zip, pkg);
        File.Delete(zip);
        var script = Directory.EnumerateFiles(pkg, RadioInstaller, SearchOption.AllDirectories)
            .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).FirstOrDefault()
            ?? throw new InvalidDataException("The zip has no " + RadioInstaller + ".");
        return Path.GetDirectoryName(script)!;
    }

    private async Task<string> RadioLatestForScriptAsync()
    {
        if (_radioLatestTag == null || _radioLatestUrl == null)
            if (!await RadioFetchLatestAsync()) throw new InvalidOperationException("the release could not be read.");
        return await RadioDownloadAndUnpackAsync(_radioLatestTag!, _radioLatestUrl!);
    }

    private void RadioRun(string folder, List<string[]> commands, string title, string status)
    {
        Directory.CreateDirectory(MenyooService.LogDir);
        var log = Path.Combine(MenyooService.LogDir, $"radio-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        var script = Path.Combine(folder, RadioInstaller);
        var calls = string.Join("; ", commands.Select(c => "& " + MenyooQuote(script) + " " + string.Join(" ", c.Select(MenyooQuote))));
        var command = $"Start-Transcript -Path {MenyooQuote(log)} -Force | Out-Null; {calls}; Stop-Transcript | Out-Null";
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = folder };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(command);

        _radioBusy = true;
        RadioStatusText.Text = status;
        RefreshRadioPanel();
        Log($"[Radio] {title} (log: {log})");
        Process proc;
        try { proc = Process.Start(psi)!; }
        catch (Exception ex)
        {
            RadioFinished(null);
            LocBox.Show("Could not start the GTA6 Custom Radio installer: " + ex.Message, "GTA6 Custom Radio", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        ShowRadioLog(proc, log, title);
    }

    private void ShowRadioLog(Process proc, string logPath, string title)
    {
        var box = new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = ThemeBrushes.Get("Text.Body")
        };
        var win = NewDialog("GTA6 Custom Radio log", 840, 480);
        win.Content = new Border { Padding = new Thickness(16), Child = box };

        string header = $"Americas Launcher: {title}\r\n\r\n";
        void Refresh()
        {
            try
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                var text = header + sr.ReadToEnd();
                if (box.Text != text) { box.Text = text; box.ScrollToEnd(); }
            }
            catch (IOException) { box.Text = header; }
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            Refresh();
            if (!proc.HasExited) return;
            timer.Stop();
            Refresh();
            var code = "unknown";
            try { code = proc.ExitCode.ToString(); } catch (InvalidOperationException) { }
            box.AppendText($"\r\n[Launcher] The GTA6 Custom Radio window was closed (exit code {code}).\r\n");
            box.ScrollToEnd();
            RadioFinished(proc);
            win.Close();
        };
        win.Closed += (_, _) => timer.Stop();
        Refresh();
        timer.Start();
        win.Show();
    }

    private void RadioFinished(Process? proc)
    {
        _radioBusy = false;
        RadioStatusText.Text = proc == null ? "Could not start the installer." : "Finished.";
        RefreshRadioPanel();
        RefreshModsPage();
    }
}
