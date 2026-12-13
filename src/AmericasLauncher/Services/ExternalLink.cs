using System.Diagnostics;
using System.Windows;

namespace AmericasLauncher.Services;

internal static class ExternalLink
{
    public static void Open(string url)
    {
        var question = Localizer.T("This page is outside the launcher and opens in your web browser:") + "\n\n" + url
            + "\n\n" + Localizer.T("Open it?");
        if (LocBox.Show(question, "Open in browser", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
