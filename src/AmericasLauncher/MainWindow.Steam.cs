using System.IO;
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const string SteamLauncherName = "Americas Launcher";

    private string SteamShortcutName()
    {
        var game = (_config.SteamGameName ?? "").Trim();
        return _config.SteamShowGameName && game.Length > 0 ? game : SteamLauncherName;
    }

    private static string SteamQuotedExe() => "\"" + Environment.ProcessPath + "\"";

    private void SteamAddRunner_Click(object sender, RoutedEventArgs e)
    {
        var steam = SteamShortcuts.SteamDir();
        if (steam == null)
        {
            System.Windows.MessageBox.Show("Steam was not found on this computer (no SteamPath in the registry).",
                "Add to Steam", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (SteamShortcuts.IsRunning())
        {
            System.Windows.MessageBox.Show("Close Steam first, then try again. Steam rewrites its shortcut file while it runs, so the change would be lost.",
                "Add to Steam", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var exe = Environment.ProcessPath ?? "";
        var dir = Path.GetDirectoryName(exe) ?? "";
        var name = SteamShortcutName();
        var result = SteamShortcuts.AddShortcut(steam, SteamQuotedExe(), "\"" + dir + "\"", name, "");

        var lines = new List<string>();
        if (result.Added > 0) lines.Add($"Added \"{name}\" to {result.Added} Steam account(s).");
        if (result.Updated > 0) lines.Add($"Updated \"{name}\" in {result.Updated} Steam account(s).");
        if (result.Added == 0 && result.Updated == 0 && result.Errors.Count == 0) lines.Add("No Steam account folder was found.");
        lines.AddRange(result.Errors);
        lines.Add("Start Steam again to see it in your library.");
        System.Windows.MessageBox.Show(string.Join(Environment.NewLine, lines), "Add to Steam",
            MessageBoxButton.OK, result.Errors.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void SteamUpdateLabels()
    {
        if (SteamShowGameNameToggle == null) return;
        SteamShowGameNameToggle.Content = SteamShowGameNameToggle.IsChecked == true ? "Show game name in Steam: ON" : "Show game name in Steam: OFF";
    }

    private void SteamShowGameName_Changed(object sender, RoutedEventArgs e)
    {
        if (_config is null) return;
        var enabled = SteamShowGameNameToggle.IsChecked == true;
        SteamUpdateLabels();
        if (_config.SteamShowGameName == enabled) return;
        _config.SteamShowGameName = enabled;
        _configService.Save(_config);
    }

    private void SteamGameName_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_config is null || SteamGameNameBox is null) return;
        var text = SteamGameNameBox.Text.Trim();
        if (_config.SteamGameName == text) return;
        _config.SteamGameName = text;
        _configService.Save(_config);
    }
}
