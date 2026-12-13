// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const string AutoSaveIndexUrl = "https://raw.githubusercontent.com/isaac-btw/AmericasLauncher/main/saves/index.json";
    private const string AutoSaveRawBaseUrl = "https://raw.githubusercontent.com/isaac-btw/AmericasLauncher/main/saves/";
    private const string AutoSaveDarner = "Darner";
    private const string AutoSaveVictory = "VIctory";
    private const string AutoSaveCnf = "CNF";
    private const string AutoSaveVodka = "Vodka";
    private const string AutoSaveCommunity = "Community CNF-Larp";
    private const string AutoSaveAmd = "Larp-AMD";
    private const string AutoSaveGimzzy = "Gimzzy";
    private static readonly string[] AutoSaveAllLabels = { AutoSaveDarner, AutoSaveVictory, AutoSaveVodka, AutoSaveCnf, AutoSaveCommunity, AutoSaveAmd, AutoSaveGimzzy };
    private const string AutoSaveBackupName = "saves.old";
    private const string AutoSaveReplacedSuffix = ".replaced";

    public sealed record AutoSaveItem(string Name, string Url, string InstalledOn)
    {
        internal LocalSaveArchive? Archive { get; } = LocalSaveArchive.Inspect(LocalSavesRoot, Url);
    }

    private bool _autoSaveBusy;
    private List<(string Name, string Url)> _autoSaveSaves = new();

    private string? AutoSaveSavesFolder(string label)
    {
        if (label == AutoSaveDarner) return FindSavesFolder();
        if (label == AutoSaveVodka) return FindSavesFolderIn(VodkaDataHome());
        if (label == AutoSaveCnf) return FindSavesFolderIn(Path.Combine(CnfOriginalFolder, "data"));
        if (label == AutoSaveCommunity) return FindSavesFolderIn(Path.Combine(CnfCommunityFolder, "data"));
        if (label == AutoSaveGimzzy) return FindSavesFolderIn(Path.Combine(GimzzyDataRoot, "data"));
        if (label == AutoSaveAmd) return FindSavesFolderIn(Path.Combine(CnfAmdFolder, "data"));
        return FindSavesFolderIn(Path.Combine(VictoryBasedHome(), "data"));
    }

    private static string AutoSaveBackupPath(string saves) =>
        Path.Combine(Path.GetDirectoryName(saves)!, AutoSaveBackupName);

    private bool AutoSaveHasBackup()
    {
        foreach (var label in AutoSaveAllLabels)
        {
            var saves = AutoSaveSavesFolder(label);
            if (saves != null && Directory.Exists(AutoSaveBackupPath(saves))) return true;
        }
        return false;
    }

    private void UpdateAutoSaveButtons()
    {
        if (AutoSaveInstallButton == null) return;
        AutoSaveInstallButton.IsEnabled = !_autoSaveBusy;
        AutoSaveReSaveButton.IsEnabled = !_autoSaveBusy && AutoSaveHasBackup();
        AutoSaveDeleteButton.IsEnabled = !_autoSaveBusy
            && AutoSaveListBox.SelectedItem is AutoSaveItem selected && IsLocalSave(selected);
    }

    private void AutoSaveListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateAutoSaveButtons();

    internal static string BuildAutoSaveDownloadUrl(string fileName, string downloadUrl)
    {
        var queryIndex = downloadUrl.IndexOf('?');
        var pathPart = queryIndex >= 0 ? downloadUrl[..queryIndex] : downloadUrl;
        var queryPart = queryIndex >= 0 ? downloadUrl[queryIndex..] : "";
        var slashIndex = pathPart.LastIndexOf('/');
        if (slashIndex < 0) return downloadUrl;
        return pathPart[..(slashIndex + 1)] + Uri.EscapeDataString(fileName) + queryPart;
    }

    private int _saveListRequest;

    private async Task RefreshAutoSaveListAsync()
    {
        if (AutoSaveListBox == null || _autoSaveBusy) return;
        var request = ++_saveListRequest;
        var loading = Localizer.T("Loading saves...");
        AutoSaveInfoText.Text = loading;
        RebuildAutoSaveList();
        try
        {
            using var resp = await ApiHttp.GetAsync(AutoSaveIndexUrl);
            resp.EnsureSuccessStatusCode();
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (request != _saveListRequest) return;
            var list = new List<(string Name, string Url)>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                var file = entry.GetString() ?? "";
                if (file.Length <= 4 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || !file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !names.Add(file)) continue;
                list.Add((Path.GetFileNameWithoutExtension(file), BuildAutoSaveDownloadUrl(file, AutoSaveRawBaseUrl)));
            }
            _autoSaveSaves = list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (_autoSaveBusy) return;
            RebuildAutoSaveList();
            if (AutoSaveInfoText.Text == loading)
                AutoSaveInfoText.Text = AutoSaveListBox.Items.Count == 0 ? "No saves in the list yet." : "";
        }
        catch (Exception ex)
        {
            if (request != _saveListRequest || _autoSaveBusy || AutoSaveInfoText.Text != loading) return;
            AutoSaveInfoText.Text = "Could not load the saves list: " + ex.Message
                + (_autoSaveSaves.Count > 0 ? " The last loaded list is still shown." : "");
        }
    }

    private void RebuildAutoSaveList()
    {
        if (AutoSaveListBox == null) return;
        var selected = AutoSaveListBox.SelectedItem as AutoSaveItem;
        var installed = _config.AutoSaveInstalled;
        AutoSaveListBox.ItemsSource = _autoSaveSaves.Concat(LocalSaveItems()).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(save =>
        {
            var runners = new List<string>();
            if (installed.TryGetValue(AutoSaveDarner, out var d) && d == save.Name) runners.Add(AutoSaveDarner);
            if (installed.TryGetValue(AutoSaveVictory, out var v) && v == save.Name) runners.Add(AutoSaveVictory);
            if (installed.TryGetValue(AutoSaveVodka, out var vk) && vk == save.Name) runners.Add(AutoSaveVodka);
            if (installed.TryGetValue(AutoSaveCnf, out var c) && c == save.Name) runners.Add(AutoSaveCnf);
            if (installed.TryGetValue(AutoSaveCommunity, out var cc) && cc == save.Name) runners.Add(AutoSaveCommunity);
            if (installed.TryGetValue(AutoSaveGimzzy, out var g) && g == save.Name) runners.Add(AutoSaveGimzzy);
            if (installed.TryGetValue(AutoSaveAmd, out var ca) && ca == save.Name) runners.Add(AutoSaveAmd);
            return new AutoSaveItem(save.Name, save.Url, runners.Count == 0 ? "" : "   Installed: " + string.Join(", ", runners));
        }).ToList();
        if (selected != null)
            AutoSaveListBox.SelectedItem = AutoSaveListBox.Items.Cast<AutoSaveItem>()
                .FirstOrDefault(item => item.Url == selected.Url);
        UpdateAutoSaveButtons();
    }

    private async void AutoSaveInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_autoSaveBusy) return;
        if (AutoSaveListBox.SelectedItem is not AutoSaveItem save)
        {
            LocBox.Show("Choose a save in the list first.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var made = new List<string>();
        try
        {
            foreach (var label in AutoSaveAllLabels)
            {
                var saves = AutoSaveSavesFolder(label);
                if (saves == null) continue;
                var backup = AutoSaveBackupPath(saves);
                if (Directory.Exists(backup)) continue;
                await Task.Run(() => CopyAutoSaveBackup(saves, backup));
                made.Add(label);
            }
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not make the saves.old backup: " + ex.Message, "Auto Save", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (made.Count > 0)
        {
            LocBox.Show(
                "Your current save was kept in a backup folder called saves.old, next to the saves folder, for: " +
                string.Join(", ", made) + ".\n\n" +
                "This backup stays the same from now on, however often you install. To bring your current save back, press Re-Save.",
                "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        var darnerBox = new CheckBox { Content = "Darner", IsChecked = true, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var victoryBox = new CheckBox { Content = "VIctory Based Runners", IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var cnfBox = new CheckBox { Content = "CNF", IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var communityBox = new CheckBox { Content = "Community CNF-Larp", IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var gimzzyBox = new CheckBox { Content = AutoSaveGimzzy, IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var amdBox = new CheckBox { Content = "Larp-AMD", IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var vodkaBox = new CheckBox { Content = "Vodka", IsChecked = false, Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = ThemeBrushes.Get("Text.Primary") };
        var win = NewDialog("Install save", 460, 470);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (darnerBox.IsChecked != true && victoryBox.IsChecked != true && cnfBox.IsChecked != true
                && communityBox.IsChecked != true && amdBox.IsChecked != true && vodkaBox.IsChecked != true && gimzzyBox.IsChecked != true)
            {
                LocBox.Show(win, "Choose at least one runner.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        win.Content = DialogLayout(new UIElement[]
        {
            Txt("Install \"" + save.Name + "\" into:", 14, "Text.Heading"),
            darnerBox,
            victoryBox,
            cnfBox,
            vodkaBox,
            communityBox,
            amdBox,
            gimzzyBox
        }, ok, cancel);
        win.ShowDialog();
        if (!picked) return;

        var targets = new List<string>();
        if (darnerBox.IsChecked == true) targets.Add(AutoSaveDarner);
        if (victoryBox.IsChecked == true) targets.Add(AutoSaveVictory);
        if (vodkaBox.IsChecked == true) targets.Add(AutoSaveVodka);
        if (cnfBox.IsChecked == true) targets.Add(AutoSaveCnf);
        if (communityBox.IsChecked == true) targets.Add(AutoSaveCommunity);
        if (amdBox.IsChecked == true) targets.Add(AutoSaveAmd);
        if (gimzzyBox.IsChecked == true) targets.Add(AutoSaveGimzzy);
        var missing = targets.Where(t => AutoSaveSavesFolder(t) == null).ToList();
        if (missing.Count > 0)
        {
            LocBox.Show("Start " + string.Join(" and ", missing) + " once first, so its saves folder (data\\<TITLE_ID>\\saves) is created. Nothing was installed there.",
                "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
            targets = targets.Except(missing).ToList();
            if (targets.Count == 0) return;
        }

        _autoSaveBusy = true;
        UpdateAutoSaveButtons();
        var zipPath = Path.Combine(Path.GetTempPath(), $"AmericasLauncher-save-{Guid.NewGuid():N}.zip");
        var done = new List<string>();
        try
        {
            AutoSaveInfoText.Text = "Installing " + save.Name + "...";
            if (save.Url.StartsWith(LocalSaveUrlPrefix, StringComparison.OrdinalIgnoreCase))
            {
                await LocalSaveArchive.CopyToAsync(LocalSavesRoot, save.Url, save.Archive, zipPath);
            }
            else
            {
                using var resp = await NvidiaHttp.GetAsync(save.Url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                await using var file = File.Create(zipPath);
                await resp.Content.CopyToAsync(file);
            }
            foreach (var label in targets)
            {
                var saves = AutoSaveSavesFolder(label)!;
                await Task.Run(() => ReplaceSavesFolder(zipPath, saves));
                _config.AutoSaveInstalled[label] = save.Name;
                done.Add(label);
            }
            AutoSaveInfoText.Text = "Installed " + save.Name + " into " + string.Join(", ", done) + ".";
        }
        catch (Exception ex)
        {
            LocBox.Show("Install failed: " + ex.Message, "Auto Save", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { File.Delete(zipPath); } catch {   }
            if (done.Count > 0) _configService.Save(_config);
            _autoSaveBusy = false;
            UpdateAutoSaveButtons();
            RebuildAutoSaveList();
        }
    }

    private List<string>? PickReSaveTargets(List<string> labels)
    {
        List<string>? result = null;
        var win = NewDialog("Re-Save", 420, 340);
        win.SizeToContent = SizeToContent.Height;
        var stack = new StackPanel();
        void Add(string text, List<string> chosen)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += (_, _) => { result = chosen; win.Close(); };
            stack.Children.Add(button);
        }
        foreach (var label in labels) Add(label, new List<string> { label });
        if (labels.Count > 1) Add("All (" + string.Join(", ", labels) + ")", new List<string>(labels));
        var close = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Which runner's saves do you want to bring back?", 14, "Text.Heading"), stack }, close);
        win.ShowDialog();
        return result;
    }

    private async void AutoSaveReSave_Click(object sender, RoutedEventArgs e)
    {
        if (_autoSaveBusy) return;
        if (!AutoSaveHasBackup()) { UpdateAutoSaveButtons(); return; }
        var backups = new List<(string Label, string Saves, string Backup)>();
        foreach (var label in AutoSaveAllLabels)
        {
            var saves = AutoSaveSavesFolder(label);
            if (saves == null) continue;
            var backup = AutoSaveBackupPath(saves);
            if (Directory.Exists(backup)) backups.Add((label, saves, backup));
        }
        if (backups.Count == 0)
        {
            LocBox.Show("There is no saves.old backup to bring back yet. A backup is made the first time you press Install.",
                "Re-Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (backups.Count > 1)
        {
            var picked = PickReSaveTargets(backups.Select(b => b.Label).ToList());
            if (picked == null) return;
            backups = backups.Where(b => picked.Contains(b.Label)).ToList();
        }
        var names = string.Join(", ", backups.Select(b => b.Label));
        var oldest = backups.Min(b => Directory.GetLastWriteTime(b.Backup));
        if (LocBox.Show(Localizer.T($"Restore the original saves for {names}?")
                + "\n" + Localizer.T($"The oldest backup is from {oldest:g}.")
                + "\n\n" + Localizer.T("Your current saves will move to saves.replaced and replace any previous copy there."),
                "Re-Save", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _autoSaveBusy = true;
        UpdateAutoSaveButtons();
        try
        {
            await Task.Run(() =>
            {
                foreach (var b in backups)
                {
                    FolderSwap.Replace(b.Backup, b.Saves, AutoSaveReplacedSuffix, keepAside: true);
                }
            });
            foreach (var b in backups) _config.AutoSaveInstalled.Remove(b.Label);
            _configService.Save(_config);
            AutoSaveInfoText.Text = "Re-Saved: " + names + ".";
        }
        catch (Exception ex)
        {
            LocBox.Show("Re-Save failed: " + ex.Message, "Re-Save", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _autoSaveBusy = false;
            UpdateAutoSaveButtons();
            RebuildAutoSaveList();
        }
    }

    private static void CopyAutoSaveBackup(string saves, string backup)
    {
        var temp = backup + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        foreach (var dir in Directory.EnumerateDirectories(saves, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(temp, Path.GetRelativePath(saves, dir)));
        foreach (var file in Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(temp, Path.GetRelativePath(saves, file)), true);
        Directory.Move(temp, backup);
    }

    private static void ReplaceSavesFolder(string zipPath, string saves)
    {
        var staging = saves + "." + Guid.NewGuid().ToString("N") + ".new";
        Directory.CreateDirectory(staging);
        try
        {
            var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            var files = 0;
            var buffer = new byte[81920];
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith("saves/", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = name["saves/".Length..];
                if (relative.Length == 0) continue;
                var target = Path.GetFullPath(Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsafe path in the save: " + entry.FullName);
                if (name.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                VerifiedZip.Extract(entry, target, buffer);
                files++;
            }
            if (files == 0) throw new InvalidDataException("The save zip has no saves folder.");
            FolderSwap.Replace(staging, saves, AutoSaveReplacedSuffix, keepAside: true);
        }
        catch
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            throw;
        }
    }
}
