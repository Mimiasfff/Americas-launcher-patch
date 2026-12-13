// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private static string JsonText(System.Text.Json.JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int[] VersionNumbers(string tag)
    {
        var core = tag.TrimStart('v', 'V');
        var dash = core.IndexOf('-');
        if (dash >= 0) core = core[..dash];
        return core.Split('.')
            .Select(part => int.TryParse(part, out var n) ? n : 0)
            .ToArray();
    }

    private sealed class VersionComparer : IComparer<int[]>
    {
        public static readonly VersionComparer Instance = new();

        public int Compare(int[]? a, int[]? b)
        {
            a ??= Array.Empty<int>();
            b ??= Array.Empty<int>();
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var x = i < a.Length ? a[i] : 0;
                var y = i < b.Length ? b[i] : 0;
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }
    }

    private async Task ShowNvidiaOldReleasesAsync()
    {
        if (_nvidiaBusy || _nvidiaRunning) return;

        _nvidiaBusy = true;
        UpdateNvidiaState();
        NvidiaStatusText.Text = "Loading releases...";
        List<(string Tag, string Url)> releases;
        string? warning;
        try
        {
            (releases, warning) = await GetNvidiaLinksAsync();
        }
        finally
        {
            _nvidiaBusy = false;
            UpdateNvidiaState();
        }
        if (warning != null)
            LocBox.Show("Could not load the other releases from the release page: " + warning, "Install old", MessageBoxButton.OK, MessageBoxImage.Warning);
        releases = releases.OrderByDescending(r => VersionNumbers(r.Tag), VersionComparer.Instance).ToList();

        var win = NewDialog("Install an older version", 520, 560);
        var list = new StackPanel();
        foreach (var (tag, url) in releases)
        {
            var installed = string.Equals(tag, _config.NvidiaTag, StringComparison.OrdinalIgnoreCase);
            var label = tag.Contains("test", StringComparison.OrdinalIgnoreCase) ? tag + "  (experimental)" : tag;
            var button = new Button
            {
                Content = installed ? $"{label}  (installed)" : label,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = tag
            };
            button.Click += async (_, _) =>
            {
                win.Close();
                await NvidiaInstallAsync(tag, url);
            };
            list.Children.Add(button);
        }
        var scroll = new ScrollViewer { Content = list, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var close = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Choose a release of darner.exe to download:", 14, "Text.Heading"), scroll }, close);
        win.ShowDialog();
    }
}
