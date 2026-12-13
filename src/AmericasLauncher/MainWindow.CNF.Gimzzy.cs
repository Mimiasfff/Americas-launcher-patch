// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private static readonly string[] GimzzySizes =
    {
        "3840x2160", "7680x2160", "5120x2160", "5120x1440", "3440x1440", "2560x1080", "3840x2400",
        "2880x1800", "2560x1600", "2560x1440", "1920x1200", "1920x1080", "1664x936", "1280x720",
    };

    private static string GimzzyChoicePath =>
        Path.Combine(GimzzyDataRoot, "last-choice.txt");

    internal static string GimzzyDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "gimzzylarp");

    private static void GimzzyRedirectDataFolder(string folder)
    {
        var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase));
        foreach (var file in files)
        {
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
            var changed = text
                .Replace("$env:APPDATA 'GimzzyLarp", "$env:LOCALAPPDATA 'gimzzylarp")
                .Replace("%APPDATA%\\GimzzyLarp", "%LOCALAPPDATA%\\gimzzylarp");
            if (changed != text) File.WriteAllBytes(file, System.Text.Encoding.Latin1.GetBytes(changed));
        }
    }

    private static (int Console, string Size, int Ultrawide) ReadGimzzyChoice()
    {
        try
        {
            var parts = (File.ReadLines(GimzzyChoicePath).FirstOrDefault() ?? "").Split(';');
            if (parts.Length == 3 && int.TryParse(parts[0], out var console) && int.TryParse(parts[2], out var uw)
                && parts[1].Length > 0)
                return (console, parts[1], uw);
        }
        catch {   }
        return (0, "1920x1080", 1);
    }

    private void WriteGimzzyChoice(int? console, string? size)
    {
        var (c, s, uw) = ReadGimzzyChoice();
        var value = $"{console ?? c};{size ?? s};{uw}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GimzzyChoicePath)!);
            File.WriteAllText(GimzzyChoicePath, value + "\r\n", System.Text.Encoding.ASCII);
        }
        catch (Exception ex)
        {
            CnfLog("Could not save the Gimzzy start settings: " + ex.Message);
        }
    }

    private UIElement WithGimzzyResolution(UIElement content)
    {
        var box = new ComboBox { Style = (Style)FindResource("ModernComboBox"), Width = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var size in GimzzySizes) box.Items.Add(size);
        var saved = ReadGimzzyChoice().Size;
        box.SelectedItem = GimzzySizes.Contains(saved) ? saved : "1920x1080";
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is string size) WriteGimzzyChoice(console: null, size: size);
        };
        var label = new TextBlock
        {
            Text = "Resolution the game starts with", FontSize = (double)FindResource("Type.Small"),
            Foreground = Themed("Text.Muted"), Margin = new Thickness(0, 0, 0, 4)
        };
        var panel = new StackPanel();
        panel.Children.Add(label);
        panel.Children.Add(box);
        panel.Children.Add(content);
        return panel;
    }

    private void ApplyCnfFirstLaunchName()
    {
        if (CnfFirstLaunchText == null) return;
        CnfFirstLaunchText.Tag ??= CnfFirstLaunchText.Text;
        var name = CnfActive switch
        {
            CnfRunner.Community => "Larpcity",
            CnfRunner.Amd => "Larp-AMD",
            CnfRunner.Gimzzy => "Gimzzy",
            _ => "CNF",
        };
        CnfFirstLaunchText.Text = ((string)CnfFirstLaunchText.Tag).Replace("CNF compiles", name + " compiles");
    }

    private async Task GimzzyChooseCacheAsync()
    {
        var folder = CnfFolderPath;
        var launch = Path.Combine(folder, "bin", "launch.ps1");
        if (!File.Exists(launch))
        {
            CnfLog("bin\\launch.ps1 is not in the Gimzzy folder, so the shader cache was not set.");
            return;
        }

        var wrapper = Path.Combine(Path.GetTempPath(), "AmericasLauncher-gimzzy-cache.ps1");
        File.WriteAllText(wrapper,
            "param([string]$LaunchPath)\r\n" +
            "$ErrorActionPreference = 'Stop'\r\n" +
            "function Read-Host {\r\n" +
            "    param([Parameter(Position = 0)][string]$Prompt, [switch]$AsSecureString)\r\n" +
            "    Write-Host \"$Prompt 1\"\r\n" +
            "    return '1'\r\n" +
            "}\r\n" +
            "& $LaunchPath -ChooseCache\r\n" +
            "if (-not $?) { exit 1 }\r\n");
        var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{wrapper}\" -LaunchPath \"{launch}\"";
        CnfLog("> shader cache: answer 1 (the cache folder inside the Gimzzy folder)");
        try
        {
            var code = await ProcessRunner.RunInteractiveAsync("powershell.exe", args, folder, CnfLog,
                _ => { }, CancellationToken.None, closeInput: true);
            CnfLog($"shader cache step finished with code {code}.");
        }
        catch (Exception ex)
        {
            CnfLog("ERROR: " + ex.Message);
        }
    }
}
