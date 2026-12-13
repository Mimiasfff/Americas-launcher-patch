// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool ModInstallBusy => LauncherBusy || _keroseneBusy || _achBusy || _radioBusy;

    private async void BrowsePortwatch_Click(object sender, RoutedEventArgs e)
    {
        if (PortwatchHost.Content != null || !ModsView.IsVisible) return;
        var browser = new PortwatchBrowser(PortwatchRunners, CheckRunner);
        browser.InstallingChanged += installing => SidebarPanel.IsEnabled = !installing;
        bool closeAfterCleanup = false;
        void OnClosing(object? source, System.ComponentModel.CancelEventArgs args)
        {
            if (browser.IsBusy) args.Cancel = closeAfterCleanup = true;
            browser.Close();
        }

        Closing += OnClosing;
        ModsHeader.Visibility = ModsLibrary.Visibility = Visibility.Collapsed;
        PortwatchHost.Content = browser;
        PortwatchHost.Visibility = Visibility.Visible;
        try { await browser.BrowseAsync(); }
        finally
        {
            Closing -= OnClosing;
            PortwatchHost.Visibility = Visibility.Collapsed;
            PortwatchHost.Content = null;
            ModsHeader.Visibility = ModsLibrary.Visibility = Visibility.Visible;
        }
        if (closeAfterCleanup) { Close(); return; }
        if (!ModsView.IsVisible) return;
        BrowsePortwatchButton.Focus();
        RefreshModsPage();

        if (browser.BuiltIn == null) return;
        if (ModInstallBusy)
        {
            LocBox.Show("Wait for the current operation or game to finish.", "Mods", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        switch (browser.BuiltIn)
        {
            case "Menyoo DX12": MenyooInstall_Click(sender, e); break;
            case "Kerosene": KeroseneInstall_Click(sender, e); break;
            case "World Smith": WorldSmithInstallLatest_Click(sender, e); break;
            case "SumoNoir Achievements": AchievementsInstallLatest_Click(sender, e); break;
            case "Custom Radio": RadioInstallLatest_Click(sender, e); break;
            case "MFG Unlocker": MfgInstallLatest_Click(sender, e); break;
        }

        PortwatchRunner? CheckRunner(string build)
        {
            if (ModInstallBusy) return null;
            var installed = PortwatchRunners();
            var runner = installed.FirstOrDefault(r => r.Build == build);
            if (runner == null) return null;
            foreach (var other in installed)
            {
                if (other != runner && (runner.Mods == null ||
                    !runner.Mods.Equals(other.Mods, StringComparison.OrdinalIgnoreCase))) continue;
                if (CheckCnfProcesses(other.Exe, Process.GetProcessesByName(Path.GetFileNameWithoutExtension(other.Exe)),
                    onMatch: null)) return null;
            }
            return runner;
        }
    }

    private IReadOnlyList<PortwatchRunner> PortwatchRunners()
    {
        var runners = new List<PortwatchRunner>();
        void Add(string build, string name, string exe, string? folder)
        {
            if (!Path.IsPathFullyQualified(exe) || exe.StartsWith(@"\\", StringComparison.Ordinal) ||
                !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) return;
            exe = Path.GetFullPath(exe);
            var bin = Path.GetDirectoryName(exe)!;
            bool Protected(string target)
            {
                foreach (var path in new[] { _config.GameFolder, Path.GetDirectoryName(_config.GameExe),
                    LocalSavesRoot, VodkaDataHome(), Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.GetEnvironmentVariable("VICTORY_DATA_DIR"), Environment.GetEnvironmentVariable("DARNER_DATA_DIR"),
                    Environment.GetEnvironmentVariable("LARP_DATA_DIR") })
                    if (!string.IsNullOrWhiteSpace(path) && (AtOrUnder(target, path) || AtOrUnder(path, target))) return true;
                return AtOrUnder(target, AppContext.BaseDirectory) && !(Paths.IsPortable && AtOrUnder(target, Paths.DataHome));
            }
            bool plugins = !Protected(Path.Combine(bin, "plugins")) && !Protected(Path.Combine(bin, "scripts"));
            if (folder != null && (Protected(folder) || !DedicatedModsFolder(folder))) folder = null;
            if (folder == null && (!plugins || !File.Exists(Path.Combine(bin, "vise.ini")) ||
                !File.Exists(Path.Combine(bin, "vise_core.dll")))) return;
            runners.Add(new(build, name, exe, folder, plugins));
        }

        void AddProfile(Models.RunnerProfile profile, string build, string? folder)
        {
            string exe = RunnerService.ExePath(profile);
            if (AtOrUnder(exe, RunnerService.SourceDir(profile))) Add(build, profile.Name, exe, folder);
        }

        Add("cnf", "LarpCity (Community)", Path.Combine(CnfCommunityFolder, "bin", "larp.exe"), CnfCommunityModsPath);
        Add("larp-amd", "Larp-AMD", Path.Combine(CnfAmdFolder, "bin", "larp.exe"), CnfAmdModsPath);
        Add("minixs", "MiniXS", MiniXsService.Exe, Path.Combine(MiniXsService.Dir, "mods"));
        if (RuntimeVodkaProfile() is { } vodka)
        {
            string? folder = RunnerService.VodkaModsDirectory;
            var option = VodkaOption(vodka, "LARP_MODS_DIR");
            if (option != null && !string.Equals(folder, VodkaOptionPath(vodka, option), StringComparison.OrdinalIgnoreCase))
                folder = null;
            AddProfile(vodka, "vodka", folder);
        }
        Add("darner", "Darner", NvidiaExe, Path.Combine(VictoryHome(), "mods"));
        string shared = Path.Combine(VictoryBasedHome(), "mods");
        Add("revictory", "ReVIctory", ReVIctoryExe, shared);
        foreach (var p in _profiles.Where(p => p.Id is "sandbar" or "victory-bogdy"))
            AddProfile(p, p.Id == "sandbar" ? "victory-sandbar" : p.Id, shared);

        Add("cnf-original", "Original CNF", Path.Combine(CnfOriginalFolder, "bin", "larp.exe"), null);
        Add("gimmzy", "Gimzzy", Path.Combine(CnfGimzzyFolder, "bin", "larp.exe"), null);
        return runners.Where(r => runners.Count(x => x.Build == r.Build ||
                string.Equals(x.Exe, r.Exe, StringComparison.OrdinalIgnoreCase)) == 1)
            .Select(r => runners.Any(x => x != r && string.Equals(Path.GetDirectoryName(x.Exe),
                Path.GetDirectoryName(r.Exe), StringComparison.OrdinalIgnoreCase)) ? r with { AllowPlugins = false } : r)
            .Where(r => r.Mods != null || r.AllowPlugins).ToList();
    }
}
