// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const string CnfUnreachableText = "Could not connect to git.gtahub.st. The site may be blocked on your network or temporarily unavailable. Check your internet connection (or try a different network), then try again.";

    private static string CnfReadError(string what, Exception ex, string? site = null)
    {
        if (ex is GitHubRateLimitException) return ex.Message;
        if (!IsNetworkError(ex)) return what + ": " + ex.Message;
        if (string.IsNullOrEmpty(site) || string.Equals(site, CnfSite, StringComparison.OrdinalIgnoreCase))
            return CnfUnreachableText;
        var host = Uri.TryCreate(site, UriKind.Absolute, out var uri) ? uri.Host : site;
        return $"Could not connect to {host}. The site may be blocked on your network or temporarily unavailable. Check your internet connection (or try a different network), then try again.";
    }

    private static bool IsNetworkError(Exception ex)
    {
        if (ex is System.Net.Http.HttpRequestException http && http.StatusCode.HasValue) return false;
        return ex is System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException or System.Net.Sockets.SocketException
            || ex.InnerException is System.Net.Sockets.SocketException;
    }

    private const string CnfSite = "https://git.gtahub.st";
    private const string CnfRepo = "recklessfish/CNF-Larp";
    private const string CnfPage = CnfSite + "/" + CnfRepo + "/";
    private const string CnfZipName = "larp.zip";

    private bool _cnfBusy;
    private bool _cnfKeptFiles;
    private bool _cnfRunning;
    private bool _cnfConfiguring;
    private bool _cnfRecoveryRequired;
    private string? _cnfNote;
    private bool _cnfUnreachable;
    private string? _cnfLatestTag;
    private string? _cnfLatestUrl;
    private string? _cnfLatestUpdateUrl;
    private Action<string>? _cnfSend;
    private CancellationTokenSource? _cnfCts;
    private readonly ConcurrentQueue<string> _cnfLogQueue = new();

    internal static string CnfFolderOverride = "";

    private static string CnfDefaultFolder =>
        Path.Combine(Paths.DataHome, "CNF-Larp");

    private static string CnfFolderPath => CnfFolderFor(CnfActive);

    private static string CnfFolderFor(CnfRunner runner) => runner switch
    {
        CnfRunner.Community => CnfCommunityFolder,
        CnfRunner.Amd => CnfAmdFolder,
        CnfRunner.Gimzzy => CnfGimzzyFolder,
        _ => string.IsNullOrWhiteSpace(CnfFolderOverride) ? CnfDefaultFolder : CnfFolderOverride,
    };

    internal enum CnfRunner { Original, Community, Amd, Gimzzy }

    internal static string CnfDisplayName(CnfRunner runner) => runner switch
    {
        CnfRunner.Original => "Original CNF",
        CnfRunner.Community => "Larpcity (Community)",
        CnfRunner.Amd => "Larp-AMD",
        CnfRunner.Gimzzy => "Gimzzy",
        _ => runner.ToString()
    };

    private static bool CnfIsCommunity => CnfActive != CnfRunner.Original;

    private static CnfRunner CnfActive = CnfRunner.Original;

    internal static string CnfCommunityFolderOverride = "";
    internal static string CnfAmdFolderOverride = "";

    private static string CnfCommunityDefaultFolder =>
        Path.Combine(Paths.DataHome, "CNF-Larp-Community");

    private static string CnfAmdDefaultFolder =>
        Path.Combine(Paths.DataHome, "CNF-Larp-AMD");

    private static string CnfCommunityFolder =>
        string.IsNullOrWhiteSpace(CnfCommunityFolderOverride) ? CnfCommunityDefaultFolder : CnfCommunityFolderOverride;

    private static string CnfAmdFolder =>
        string.IsNullOrWhiteSpace(CnfAmdFolderOverride) ? CnfAmdDefaultFolder : CnfAmdFolderOverride;

    internal static string CnfGimzzyFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "gimzzylarp");

    private static string CnfDefaultFolderOf(CnfRunner runner) => runner switch
    {
        CnfRunner.Community => CnfCommunityDefaultFolder,
        CnfRunner.Amd => CnfAmdDefaultFolder,
        CnfRunner.Gimzzy => CnfGimzzyFolder,
        _ => CnfDefaultFolder,
    };

    private static string CnfActiveDefaultFolder => CnfDefaultFolderOf(CnfActive);

    private static string CnfActiveFolderName => Path.GetFileName(CnfActiveDefaultFolder);

    private string CnfActiveTag
    {
        get => CnfActive switch
        {
            CnfRunner.Community => _config.CnfCommunityTag,
            CnfRunner.Amd => _config.CnfAmdTag,
            CnfRunner.Gimzzy => _config.CnfGimzzyTag,
            _ => _config.CnfTag,
        };
        set
        {
            if (CnfActive == CnfRunner.Community) _config.CnfCommunityTag = value;
            else if (CnfActive == CnfRunner.Amd) _config.CnfAmdTag = value;
            else if (CnfActive == CnfRunner.Gimzzy) _config.CnfGimzzyTag = value;
            else _config.CnfTag = value;
        }
    }

    private bool _cnfExpanded;

    private bool CnfFilesPresent => CnfFilesPresentIn(CnfFolderPath);

    private static bool CnfFilesPresentIn(string folder) => Directory.Exists(folder)
        && ((File.Exists(Path.Combine(folder, "bin", "larp.exe"))
            && (File.Exists(Path.Combine(folder, "series-s.cmd")) || File.Exists(Path.Combine(folder, "series-x.cmd"))))
            || (File.Exists(Path.Combine(folder, "bin", "launch.ps1")) && File.Exists(Path.Combine(folder, "play.cmd"))));

    private bool CnfInstalled => CnfFilesPresent;

    private static bool CnfIsNewerTag(string candidate, string current)
    {
        static (int[] Parts, bool Pre)? Parse(string tag)
        {
            var m = System.Text.RegularExpressions.Regex.Match(tag, @"^[vV]?(\d+(?:\.\d+)*)(.*)$");
            if (!m.Success) return null;
            var parts = m.Groups[1].Value.Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
            return (parts, m.Groups[2].Value.Length > 0);
        }
        var a = Parse(candidate);
        var b = Parse(current);
        if (a is null || b is null) return !string.Equals(candidate, current, StringComparison.OrdinalIgnoreCase);
        var len = Math.Max(a.Value.Parts.Length, b.Value.Parts.Length);
        for (var i = 0; i < len; i++)
        {
            var x = i < a.Value.Parts.Length ? a.Value.Parts[i] : 0;
            var y = i < b.Value.Parts.Length ? b.Value.Parts[i] : 0;
            if (x != y) return x > y;
        }
        return !a.Value.Pre && b.Value.Pre;
    }

    private void CnfLog(string msg) => _cnfLogQueue.Enqueue(msg);

    private void UpdateCnfState()
    {
        if (CnfStatusText == null) return;
        SyncCnfPlatformBox();
        if (CnfConfigureHintText != null)
        {
            CnfConfigureHintText.Visibility = _cnfConfiguring ? Visibility.Visible : Visibility.Collapsed;
            if (_cnfConfiguring && CnfConfigureHintText.Text.Length == 0)
                CnfConfigureHintText.Text = Localizer.T("Please continue from the log below.");
        }
        if (CnfManualHintText != null)
        {
            var unreachable = _cnfUnreachable;
            CnfManualHintText.Visibility = unreachable ? Visibility.Visible : Visibility.Collapsed;
            if (unreachable && CnfManualHintText.Inlines.Count == 0)
            {
                CnfManualHintText.Inlines.Add(new System.Windows.Documents.Run(Localizer.T("To add a CNF folder you downloaded yourself, click Choose folder under the Play button, or drop the folder onto the launcher."))
                    { Foreground = Themed("Status.Attention") });
                CnfManualHintText.Inlines.Add(new System.Windows.Documents.Run(" " + Localizer.T("(please extract the file from the zip)"))
                    { Foreground = Themed("Text.Muted") });
            }
        }
        var installed = CnfInstalled;
        var hasUpdate = _cnfLatestTag != null && installed && !string.IsNullOrEmpty(CnfActiveTag) && CnfIsNewerTag(_cnfLatestTag, CnfActiveTag);

        var mismatch = !_cnfBusy && !_cnfRunning ? CommunityPlatformWarning() : null;
        CnfPlatformBox.ToolTip = mismatch;
        if (_cnfNote != null) CnfStatusText.Text = _cnfNote;
        else if (mismatch != null) CnfStatusText.Text = mismatch;
        else if (_cnfBusy) CnfStatusText.Text = "Working...";
        else if (_cnfRunning) CnfStatusText.Text = "Running...";
        else if (!installed) CnfStatusText.Text = "Not installed yet. Click Install.";
        else if (hasUpdate) CnfStatusText.Text = $"Installed: {CnfActiveTag}. Update available: {_cnfLatestTag}.";
        else if (string.IsNullOrEmpty(CnfActiveTag)) CnfStatusText.Text = "Installed (manual install).";
        else CnfStatusText.Text = $"Installed: {CnfActiveTag}" + (_cnfLatestTag == null ? "" : " (up to date).");

        var (pill, dot) = _cnfRunning ? ("Running...", "Accent.Light")
            : _cnfBusy ? ("Working...", "Accent.Light")
            : !installed ? ("Not installed", "Text.StatusIdle")
            : mismatch != null ? ("Different build", "Status.Attention")
            : hasUpdate ? ("New Update Available", "Status.Attention")
            : ("Installed", "Status.SuccessVivid");
        CnfStatePill.Text = pill;
        CnfStatusDot.Fill = CnfStatusLineDot.Fill = ThemeBrushes.Get(dot);

        CnfInstallButton.IsEnabled = !_cnfBusy && !_cnfRunning;
        if (CnfGitHubButton != null) CnfGitHubButton.ToolTip = CnfIsCommunity ? CommunityPageFor(CnfActive) : CnfPage;
        CnfInstallOldButton.Content = Localizer.T("Select Version (+ Pre-Release)");
        CnfInstallLastButton.Content = Localizer.T("Stable Last");
        CnfCheckButton.IsEnabled = !_cnfBusy && !_cnfRunning;
        if (CnfOriginalWarningText != null) CnfOriginalWarningText.Visibility = CnfActive == CnfRunner.Original ? Visibility.Visible : Visibility.Collapsed;
        CnfPlayButton.IsEnabled = installed && !_cnfBusy && !_cnfRunning;
        ApplyCnfFirstLaunchName();
        ApplyCnfConsoleThumb(animate: false);
        CnfStopButton.IsEnabled = _cnfRunning;
        UpdateCnfCards(hasUpdate);
        RefreshCnfLocationBar();
        CnfPhotosButton.Visibility = CnfActive == CnfRunner.Community ? Visibility.Visible : Visibility.Collapsed;
        CnfErrorFixButton.Visibility = CnfActive == CnfRunner.Community ? Visibility.Visible : Visibility.Collapsed;
        CnfAchievementsButton.Visibility = CnfErrorFixButton.Visibility;
    }

    private static async Task<System.Text.Json.JsonElement> GetCnfApiAsync(string path)
    {
        using var resp = await ApiHttp.GetAsync($"{CnfSite}/api/v1/repos/{CnfRepo}/{path}");
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string CnfAssetUrl(System.Text.Json.JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != System.Text.Json.JsonValueKind.Array) return "";
        var fallback = "";
        foreach (var asset in assets.EnumerateArray())
        {
            var name = JsonText(asset, "name");
            var url = JsonText(asset, "browser_download_url");
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(name, CnfZipName, StringComparison.OrdinalIgnoreCase)) return url;
            if (fallback.Length == 0) fallback = url;
        }
        return fallback;
    }

    private async Task<bool> CnfFetchLatestAsync()
    {
        try
        {
            var release = await GetCnfApiAsync("releases/latest");
            var tag = JsonText(release, "tag_name");
            var url = CnfAssetUrl(release);
            if (tag.Length == 0 || url.Length == 0) throw new InvalidOperationException($"the newest release has no {CnfZipName}.");
            _cnfLatestTag = tag;
            _cnfLatestUrl = url;
            _cnfUnreachable = false;
            return true;
        }
        catch (Exception ex)
        {
            _cnfLatestTag = null;
            _cnfLatestUrl = null;
            _cnfUnreachable = IsNetworkError(ex);
            _cnfNote = CnfReadError("Could not read the CNF release page", ex);
            return false;
        }
    }

    private async void CnfCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_cnfBusy || _cnfRunning) return;
        _cnfBusy = _cnfChecking = true;
        _cnfNote = "Checking for updates...";
        UpdateCnfState();
        try
        {
            if (await (CnfIsCommunity ? CommunityFetchLatestAsync() : CnfFetchLatestAsync()))
                _cnfNote = CommunityPlatformWarning() != null ? null
                    : string.IsNullOrEmpty(CnfActiveTag) ? $"Latest release: {_cnfLatestTag}. Click Install to download it."
                    : string.Equals(_cnfLatestTag, CnfActiveTag, StringComparison.OrdinalIgnoreCase) ? $"Up to date ({_cnfLatestTag})."
                    : !CnfIsNewerTag(_cnfLatestTag!, CnfActiveTag) ? $"Up to date. Installed {CnfActiveTag} is newer than the stable release {_cnfLatestTag}."
                    : $"A new release is available ({CnfActiveTag} -> {_cnfLatestTag}). Click Install to update.";
        }
        finally
        {
            _cnfBusy = _cnfChecking = false;
            UpdateCnfState();
            var next = _cnfAfterCheck;
            _cnfAfterCheck = null;
            next?.Invoke();
        }
    }

    private const int DoubleClickMs = 500;
    private (CnfRunner Runner, long At) _cnfLastClick;
    private bool _cnfChecking;
    private Action? _cnfAfterCheck;

    private void CnfCardOriginal_Click(object sender, RoutedEventArgs e) => CnfSelectRunner(CnfRunner.Original);

    private bool _vodkaOnCnf;

    private void CnfCardVodka_Click(object sender, RoutedEventArgs e)
    {
        _cnfAfterCheck = null;
        if (_cnfChecking) { _cnfAfterCheck = () => CnfCardVodka_Click(sender, e); return; }
        if (_vodkaOnCnf) { ClickCheckForUpdates(); return; }
        if (_cnfBusy || _cnfRunning)
        {
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SetVodkaOnCnf(true);
        VersionOpened();
    }

    private void SetVodkaOnCnf(bool on)
    {
        if (CnfVodkaHost == null || CnfDetailScroll == null || LaunchView == null || LaunchDetailPanel == null) return;
        if (on == _vodkaOnCnf)
        {
            if (on) _ = RefreshVersionAsync();
            return;
        }
        _vodkaOnCnf = on;
        if (on)
        {
            VodkaFirstLaunchCard.Visibility = Visibility.Visible;
            VodkaNoteBorder.Visibility = Visibility.Collapsed;
            LaunchView.Children.Remove(LaunchDetailPanel);
            CnfVodkaHost.Content = LaunchDetailPanel;
            CnfVodkaHost.Visibility = Visibility.Visible;
            CnfDetailScroll.Visibility = Visibility.Collapsed;
        }
        else
        {
            CnfVodkaHost.Content = null;
            CnfVodkaHost.Visibility = Visibility.Collapsed;
            CnfDetailScroll.Visibility = Visibility.Visible;
            LaunchView.Children.Add(LaunchDetailPanel);
            Grid.SetColumn(LaunchDetailPanel, 2);
        }
        LaunchSummary.ScrollToTop();
        if (on) _cnfExpanded = false;
        RebuildLaunchList(on ? "vodka" : _config.SelectedRunnerId);
        UpdateRunnerLegendAndButtons(Selected);
        UpdateCnfCards();
        if (on || (_launchCts == null && !Progress.IsIndeterminate)) _ = RefreshVersionAsync();
    }

    private void CnfCardCommunity_Click(object sender, RoutedEventArgs e)
    {
        CnfSelectRunner(CnfRunner.Community);
        SyncCnfPlatformBox();
    }

    private void SyncCnfPlatformBox()
    {
        if (CnfPlatformBox == null) return;
        CnfPlatformBox.Visibility = CnfActive == CnfRunner.Community ? Visibility.Visible : Visibility.Collapsed;
        CnfPlatformBox.IsEnabled = !_cnfBusy && !_cnfRunning;
        ApplyCnfConsoleThumb(animate: false);
        var target = SelectedCommunityPlatform;
        foreach (System.Windows.Controls.ComboBoxItem item in CnfPlatformBox.Items)
        {
            if (string.Equals(item.Content?.ToString(), target, StringComparison.OrdinalIgnoreCase))
            {
                CnfPlatformBox.SelectedItem = item;
                break;
            }
        }
    }

    private void CnfPlatform_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (CnfPlatformBox?.SelectedItem is not System.Windows.Controls.ComboBoxItem item) return;
        var val = item.Content?.ToString() ?? "Windows-Nvidia";
        if (string.Equals(SelectedCommunityPlatform, val, StringComparison.OrdinalIgnoreCase)) return;
        if (_cnfBusy || _cnfRunning) { SyncCnfPlatformBox(); return; }
        _config.CnfCommunityPlatform = val;
        _configService.Save(_config);
        _cnfLatestTag = _cnfLatestUrl = _cnfLatestUpdateUrl = _cnfNote = null;
        _cnfUnreachable = false;
        UpdateCnfState();
    }

    private void CnfCardAmd_Click(object sender, RoutedEventArgs e) => CnfSelectRunner(CnfRunner.Amd);

    private void CnfCardGimzzy_Click(object sender, RoutedEventArgs e) => CnfSelectRunner(CnfRunner.Gimzzy);

    private void HomeRunnerChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string runner }) return;
        if (runner == "minixs")
        {
            LaunchNavButton.IsChecked = true;
            if (RunnerBox.Items.OfType<RunnerProfile>().FirstOrDefault(IsMiniXs) is { } mini)
                RunnerBox.SelectedItem = mini;
            return;
        }
        CnfNavButton.IsChecked = true;
        switch (runner)
        {
            case "vodka": CnfCardVodka_Click(sender, e); break;
            case "community": CnfCardCommunity_Click(sender, e); break;
            case "original": CnfSelectRunner(CnfRunner.Original); break;
            case "amd": CnfSelectRunner(CnfRunner.Amd); break;
            case "gimzzy": CnfSelectRunner(CnfRunner.Gimzzy); break;
        }
    }

    private void UpdateCnfCards(bool activeHasUpdate = false)
    {
        if (CnfCardVodka != null)
        {
            CnfCardVodka.Tag = _vodkaOnCnf ? "Selected" : null;
            var vodkaProfile = _profiles.FirstOrDefault(IsVodka) ?? _launchProfiles.FirstOrDefault(IsVodka);
            var vodkaInstalled = vodkaProfile != null && _runners.IsInstalled(vodkaProfile);
            var vodkaUpdate = vodkaInstalled && vodkaProfile?.HealthState == RunnerHealthState.UpdateAvailable;
            if (CnfCardVodkaTint != null)
            {
                if (vodkaInstalled) CnfCardVodkaTint.SetResourceReference(Border.BackgroundProperty, vodkaUpdate ? "Status.Warning" : "Status.Success");
                else CnfCardVodkaTint.Background = System.Windows.Media.Brushes.Transparent;
            }
            if (CnfCardVodkaTint != null) DimPortrait(CnfCardVodkaTint, vodkaInstalled);
            if (CnfCardVodkaIcon != null)
            {
                CnfCardVodkaIcon.Text = vodkaUpdate ? "\uE895" : vodkaInstalled ? "\uE73E" : "\uE896";
                CnfCardVodkaIcon.SetResourceReference(TextBlock.ForegroundProperty, vodkaInstalled ? "Text.Heading" : "Text.Muted");
            }
        }
        var rows = new (CnfRunner Runner, Button Card, Border Tint, TextBlock Icon)[]
        {
            (CnfRunner.Community, CnfCardCommunity, CnfCardCommunityTint, CnfCardCommunityIcon),
            (CnfRunner.Amd, CnfCardAmd, CnfCardAmdTint, CnfCardAmdIcon),
            (CnfRunner.Gimzzy, CnfCardGimzzy, CnfCardGimzzyTint, CnfCardGimzzyIcon),
            (CnfRunner.Original, CnfCardOriginal, CnfCardOriginalTint, CnfCardOriginalIcon),
        };
        foreach (var (runner, card, tint, icon) in rows)
        {
            card.Tag = _cnfExpanded && CnfActive == runner ? "Selected" : null;
            var installed = CnfFilesPresentIn(CnfFolderFor(runner));
            var update = installed && activeHasUpdate && CnfActive == runner;
            if (installed) tint.SetResourceReference(Border.BackgroundProperty, update ? "Status.Warning" : "Status.Success");
            else tint.Background = System.Windows.Media.Brushes.Transparent;
            DimPortrait(tint, installed);
            icon.Text = update ? "\uE895" : installed ? "\uE73E" : "\uE896";
            icon.SetResourceReference(TextBlock.ForegroundProperty, installed ? "Text.Heading" : "Text.Muted");
        }
    }

    private void CnfGear_Click(object sender, RoutedEventArgs e) => CnfGearMenu.IsOpen = true;

    private void CnfDetail_SizeChanged(object sender, SizeChangedEventArgs e) =>
        CnfSummary.MaxHeight = Math.Max(0, e.NewSize.Height - 116);

    private CnfRunner SavedCnfRunner =>
        Enum.TryParse<CnfRunner>(_config.CnfSelected, out var saved) && Enum.IsDefined(saved) ? saved : CnfRunner.Community;

    private void ShowCnfRunner(CnfRunner runner, bool clearUpdateUrl = true)
    {
        if (!_cnfExpanded || CnfActive != runner) RevealBannerText(CnfBannerText);
        SetVodkaOnCnf(false);
        CnfActive = runner;
        _cnfExpanded = true;
        _cnfNote = null;
        VersionOpened();
        _cnfUnreachable = false;
        _cnfLatestTag = null;
        _cnfLatestUrl = null;
        if (clearUpdateUrl) _cnfLatestUpdateUrl = null;
        CnfDetailPanel.Visibility = Visibility.Visible;
        CnfBannerName.Text = Localizer.T(CnfDisplayName(runner));
        CnfHeaderDescription.Text = Localizer.T(runner switch
        {
            CnfRunner.Community => "Install downloads the nvidia-FULL or amd-FULL release from github.com/larpcity/larp/releases, then runs configure.cmd in the log below. Play runs series-s.cmd or series-x.cmd.",
            CnfRunner.Amd => "Install downloads the zip release from github.com/iceboerg00/larp-amd, then runs configure.cmd in the log below. Play runs series-s.cmd or series-x.cmd.",
            CnfRunner.Gimzzy => "Gimzzy - Based from Larp",
            _ => "Install downloads larp.zip, extracts it and then runs configure.cmd in the log below. Play runs series-s.cmd or series-x.cmd.",
        });
        if (_config.CnfSelected != runner.ToString())
        {
            _config.CnfSelected = runner.ToString();
            _configService.Save(_config);
        }
        RefreshCnfPaths();
        LoadCnfSettings();
        UpdateCnfState();
    }

    private bool EnsureCnfShown()
    {
        var target = _cnfBusy || _cnfRunning ? CnfActive : SavedCnfRunner;
        if (_cnfExpanded && CnfActive == target) return false;
        ShowCnfRunner(target);
        return true;
    }

    private bool CnfCanWorkOn(CnfRunner runner)
    {
        if (!_cnfBusy && !_cnfRunning) return true;
        if (_cnfExpanded && CnfActive == runner) return true;
        LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private bool OpenCnfSection(CnfRunner runner)
    {
        var working = _cnfBusy || _cnfRunning;
        if (working) CnfNavButton.IsChecked = true;
        if (!CnfCanWorkOn(runner)) return false;
        if (!working) ShowCnfRunner(runner, clearUpdateUrl: false);
        CnfNavButton.IsChecked = true;
        return true;
    }

    private void CnfSelectRunner(CnfRunner runner)
    {
        var now = Environment.TickCount64;
        var repeated = _cnfLastClick.Runner == runner && now - _cnfLastClick.At < DoubleClickMs;
        _cnfLastClick = (runner, now);
        _cnfAfterCheck = null;
        if (_cnfExpanded && CnfActive == runner)
        {
            if (!repeated) CnfCheck_Click(this, new RoutedEventArgs());
            return;
        }
        if (_cnfChecking) { _cnfAfterCheck = () => CnfSelectRunner(runner); return; }
        if (_cnfBusy || _cnfRunning)
        {
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShowCnfRunner(runner);
        CnfCheck_Click(this, new RoutedEventArgs());
    }

    private void CnfGameSettings_Click(object sender, RoutedEventArgs e)
    {
        CnfGearMenu.IsOpen = false;
        LoadCnfSettings();
        if (CnfSettingsExpander.Content is not UIElement content) return;
        CnfSettingsExpander.Content = null;

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 8, 0), Content = CnfActive == CnfRunner.Gimzzy ? WithGimzzyResolution(content) : content
        };
        var heading = new TextBlock
        {
            Text = "Game Settings", FontFamily = (System.Windows.Media.FontFamily)FindResource("Font.Display"),
            FontSize = (double)FindResource("Type.Subtitle"), FontWeight = FontWeights.SemiBold, Foreground = Themed("Text.Heading")
        };
        var subtitle = new TextBlock
        {
            Text = CnfDisplayName(CnfActive), FontSize = (double)FindResource("Type.Small"), Foreground = Themed("Text.Muted"),
            Margin = new Thickness(0, 2, 0, 16)
        };
        var close = new Button { Content = "Close", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsCancel = true };

        var win = NewDialog($"{Localizer.T(CnfDisplayName(CnfActive))}: {Localizer.T("Game Settings")}", 980, 800);
        win.MinWidth = 700;
        win.MinHeight = 460;
        var grid = new Grid { Margin = new Thickness(24, 20, 20, 20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(heading);
        Grid.SetRow(subtitle, 1);
        grid.Children.Add(subtitle);
        Grid.SetRow(scroller, 2);
        grid.Children.Add(scroller);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        bar.Children.Add(close);
        Grid.SetRow(bar, 3);
        grid.Children.Add(bar);
        win.Content = grid;

        close.Click += (_, _) => win.Close();
        win.Closed += (_, _) =>
        {
            scroller.Content = null;
            if (content is FrameworkElement { Parent: Panel wrap }) wrap.Children.Remove(content);
            CnfSettingsExpander.Content = content;
        };
        win.ShowDialog();
    }

    private void CnfSetFolder(string folder)
    {
        var value = string.Equals(folder.TrimEnd('\\'), CnfActiveDefaultFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : folder;
        switch (CnfActive)
        {
            case CnfRunner.Community:
                CnfCommunityFolderOverride = value;
                _config.CnfCommunityFolder = value;
                break;
            case CnfRunner.Amd:
                CnfAmdFolderOverride = value;
                _config.CnfAmdFolder = value;
                break;
            case CnfRunner.Gimzzy:
                break;
            default:
                CnfFolderOverride = value;
                _config.CnfFolder = value;
                break;
        }
        _configService.Save(_config);
        RefreshCnfPaths();
        UpdateCnfState();
        LoadCnfSettings();
        _ = RefreshStorageAsync();
        RefreshLocationBars();
    }

    private async void CnfCheckFolder_Click(object sender, RoutedEventArgs e)
    {
        if (CnfActive == CnfRunner.Gimzzy || !CanChangeCnfFolder()) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose the CNF-Larp folder",
            InitialDirectory = Directory.Exists(CnfFolderPath) ? CnfFolderPath : ""
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;

        await AdoptCnfFolder(dlg.FolderName);
    }

    private async Task<bool> AdoptCnfFolder(string folder)
    {
        var looksLikeCnf = File.Exists(Path.Combine(folder, "bin", "larp.exe"))
            || File.Exists(Path.Combine(folder, "series-s.cmd"))
            || File.Exists(Path.Combine(folder, "series-x.cmd"));
        if (!looksLikeCnf && string.Equals(Path.GetFileName(folder.TrimEnd('\\')), "bin", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(folder, "larp.exe")))
        {
            folder = Path.GetDirectoryName(folder.TrimEnd('\\'))!;
            looksLikeCnf = true;
        }
        if (!looksLikeCnf)
        {
            LocBox.Show("This folder does not look like CNF-Larp. Pick the folder that contains bin\\larp.exe, series-s.cmd or series-x.cmd.",
                "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (CnfActive == CnfRunner.Original && !string.Equals(Path.GetFileName(folder.TrimEnd('\\')), "CNF-Larp", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(folder.TrimEnd('\\'))!;
            var renamed = Path.Combine(parent, "CNF-Larp");
            if (Directory.Exists(renamed) || File.Exists(renamed))
            {
                LocBox.Show($"A folder named CNF-Larp already exists in {parent}. Rename or move it first.", "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (LocBox.Show($"Rename this folder and everything in it?\n\n{folder}\n\nNew name:\n{renamed}",
                    "CNF", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
            try { Directory.Move(folder, renamed); }
            catch (Exception ex)
            {
                LocBox.Show("Could not rename the folder to CNF-Larp: " + ex.Message, "CNF", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            folder = renamed;
        }
        if (!folder.Equals(CnfFolderPath, StringComparison.OrdinalIgnoreCase)) CnfActiveTag = "";
        CnfSetFolder(folder);
        if (string.IsNullOrEmpty(CnfActiveTag))
        {
            string buildTag;
            _cnfBusy = true;
            UpdateCnfState();
            try { buildTag = CnfActive == CnfRunner.Community ? await CnfCommunityTagFromBuildFileAsync(folder) : ""; }
            finally { _cnfBusy = false; }
            CnfActiveTag = buildTag.Length > 0 ? buildTag : "manual";
            _configService.Save(_config);
            UpdateCnfState();
        }
        await CnfConfigureAsync();
        return true;
    }

    private static async Task<string> CnfCommunityTagFromBuildFileAsync(string folder)
    {
        string first;
        try { first = File.ReadLines(Path.Combine(folder, "BUILD.txt")).FirstOrDefault() ?? ""; }
        catch { return ""; }
        var m = System.Text.RegularExpressions.Regex.Match(first, @"v?\d+(?:\.\d+)+");
        if (!m.Success) return "";
        var version = m.Value.TrimStart('v', 'V');
        try
        {
            var releases = await GetCommunityApiAsync(CnfRunner.Community, "releases?per_page=30");
            if (releases.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var release in releases.EnumerateArray())
                {
                    var tag = JsonText(release, "tag_name");
                    if (string.Equals(tag.TrimStart('v', 'V'), version, StringComparison.OrdinalIgnoreCase)) return tag;
                }
        }
        catch { }
        return m.Value;
    }

    private async void CnfMoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (CnfActive == CnfRunner.Gimzzy || !CanChangeCnfFolder()) return;
        var source = Path.TrimEndingDirectorySeparator(CnfFolderPath);
        if (!Directory.Exists(source))
        {
            LocBox.Show("CNF is not installed here, so there is nothing to move.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (LocBox.Show("The CNF-Larp folder will be moved to a new place. Moving it can break system settings that point to the old folder, for example shortcuts or links. Continue carefully?",
                "CNF", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to move CNF-Larp" };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;

        var parent = Path.TrimEndingDirectorySeparator(dlg.FolderName);
        if (string.Equals(parent, source, StringComparison.OrdinalIgnoreCase)
            || parent.StartsWith(source + "\\", StringComparison.OrdinalIgnoreCase))
        {
            LocBox.Show("Pick a place outside the CNF-Larp folder.", "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var target = Path.Combine(parent, CnfActiveFolderName);
        if (Directory.Exists(target) || File.Exists(target))
        {
            LocBox.Show($"A folder named {CnfActiveFolderName} already exists in {parent}. Pick another place.", "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var label = Txt(Localizer.T("Preparing the move..."), 13, "Text.Heading");
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 18, Margin = new Thickness(0, 4, 0, 0) };
        var win = NewDialog(Localizer.T("Move CNF folder"), 460, 150);
        win.ResizeMode = ResizeMode.NoResize;
        win.Content = DialogLayout(new UIElement[] { label, bar });
        var template = Localizer.T("Moving CNF-Larp: {0}% ({1} of {2})");
        var progress = new Progress<(long Done, long Total)>(p =>
        {
            var pct = p.Total <= 0 ? 100 : (int)Math.Min(100, p.Done * 100 / p.Total);
            bar.Value = pct;
            label.Text = string.Format(template, pct, RunnerService.FormatBytes(p.Done), RunnerService.FormatBytes(p.Total));
        });

        _cnfBusy = true;
        string? error = null;
        string? leftover = null;
        try
        {
            win.Show();
            var total = await System.Threading.Tasks.Task.Run(() => FolderTransfer.Measure(source));
            await System.Threading.Tasks.Task.Run(() => FolderTransfer.Move(source, target, progress, total));
        }
        catch (FolderTransfer.LeftoverException ex)
        {
            leftover = ex.Message;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _cnfBusy = false;
            win.Close();
        }

        if (error != null)
        {
            LocBox.Show("Could not move CNF-Larp: " + error, "CNF", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        CnfSetFolder(target);
        if (leftover != null)
        {
            LocBox.Show("CNF-Larp was copied to " + target + ", and CNF now uses that folder. " + leftover, "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LocBox.Show($"CNF-Larp was moved to: {target}", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private bool CanChangeCnfFolder()
    {
        if (!_cnfBusy && !_cnfRunning && !_autoSaveBusy && !_mfgBusy && !_wsBusy) return true;
        LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private void ResetCnfFolder(CnfRunner runner)
    {
        if (runner == CnfRunner.Gimzzy || !CanChangeCnfFolder()) return;
        var target = CnfDefaultFolderOf(runner);
        if (LocBox.Show($"Use the default folder for {CnfDisplayName(runner)}?\n\n{target}\n\n" +
                $"All files, including saves and mods, will stay in the old folder.\n\n{CnfFolderFor(runner)}",
                "Folders", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes || !CanChangeCnfFolder()) return;
        ShowCnfRunner(runner);
        CnfActiveTag = "";
        CnfSetFolder(target);
    }

    private void CnfGitHub_Click(object sender, RoutedEventArgs e) =>
        AmericasLauncher.Services.ExternalLink.Open(CnfIsCommunity ? CommunityPageFor(CnfActive) : CnfPage);

    private void CnfInstall_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGamePaths()) return;
        CnfInstallMenu.IsOpen = true;
    }

    private async void CnfInstallLast_Click(object sender, RoutedEventArgs e)
    {
        CnfInstallMenu.IsOpen = false;
        if (_cnfBusy || _cnfRunning) return;
        if (_cnfLatestTag == null || _cnfLatestUrl == null)
        {
            _cnfBusy = true;
            _cnfNote = "Checking for updates...";
            UpdateCnfState();
            bool found;
            try { found = CnfIsCommunity ? await CommunityFetchLatestAsync() : await CnfFetchLatestAsync(); }
            finally { _cnfBusy = false; }
            if (!found)
            {
                _quickSetupCnf = null;
                UpdateCnfState();
                return;
            }
            _cnfNote = null;
        }
        var tag = _cnfLatestTag!;
        var fullUrl = _cnfLatestUrl!;
        if (CnfActive == CnfRunner.Community && _cnfLatestUpdateUrl != null && CommunityCanUpdate(CnfFolderPath, SelectedCommunityPlatform))
        {
            CnfLog($"Updating to {tag} with the UPDATE zip. The files it does not carry are kept.");
            var setup = _quickSetupCnf;
            if (await CnfInstallAsync(tag, _cnfLatestUpdateUrl)) return;
            if (_cnfBusy || _cnfRunning || _cnfRecoveryRequired || _cnfKeptFiles) return;
            _quickSetupCnf = setup;
            CnfLog($"The UPDATE zip could not be installed ({_cnfNote}). Installing the FULL zip instead.");
        }
        await CnfInstallAsync(tag, fullUrl);
    }

    private async void CnfInstallOld_Click(object sender, RoutedEventArgs e)
    {
        CnfInstallMenu.IsOpen = false;
        if (_cnfBusy || _cnfRunning) return;
        _cnfBusy = true;
        _cnfNote = "Loading releases...";
        UpdateCnfState();
        var list = new List<(string Tag, string Url, bool Pre, string Label)>();
        try
        {
            var releases = CnfIsCommunity
                ? await GetCommunityApiAsync(CnfActive, "releases?per_page=30")
                : await GetCnfApiAsync("releases?limit=30");
            if (releases.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var release in releases.EnumerateArray())
                {
                    var tag = JsonText(release, "tag_name");
                    if (tag.Length == 0) continue;
                    var pre = release.TryGetProperty("prerelease", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.True;
                    if (CnfActive == CnfRunner.Community)
                    {
                        foreach (var (build, buildUrl) in CommunityBuilds(release, SelectedCommunityPlatform))
                            list.Add((tag, buildUrl, pre, tag + " " + build));
                        continue;
                    }
                    var url = CnfIsCommunity ? CommunityDownloadUrl(CnfActive, release, SelectedCommunityPlatform) : CnfAssetUrl(release);
                    if (url.Length == 0) continue;
                    list.Add((tag, url, pre, tag));
                }
        }
        catch (Exception ex)
        {
            _cnfNote = CnfReadError("Could not load the CNF releases", ex,
                CnfActive == CnfRunner.Amd ? AmdApi : CnfActive == CnfRunner.Gimzzy ? GimzzyApi : CnfActive == CnfRunner.Community ? CommunityApi : CnfSite);
            _cnfUnreachable = IsNetworkError(ex);
        }
        finally
        {
            _cnfBusy = false;
            if (list.Count > 0) { _cnfNote = null; _cnfUnreachable = false; }
            UpdateCnfState();
        }
        if (list.Count == 0)
        {
            if (_cnfNote == null) LocBox.Show("No releases with a larp.zip were found.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = NewDialog("Install an older version", 520, 560);
        var matchingBuild = CnfActive != CnfRunner.Community || CommunityCanUpdate(CnfFolderPath, SelectedCommunityPlatform);
        var stack = new StackPanel();
        stack.Children.Add(Txt("Only Install \"Update\" if you have a full build!", 13, "Status.Attention"));
        foreach (var (tag, url, pre, baseLabel) in list)
        {
            var updateOnly = CnfActive == CnfRunner.Community && baseLabel.EndsWith(" UPDATE", StringComparison.OrdinalIgnoreCase);
            var isInstalled = matchingBuild && !updateOnly && string.Equals(tag, CnfActiveTag, StringComparison.OrdinalIgnoreCase);
            var label = baseLabel + (pre ? "  (experimental)" : "") + (isInstalled ? "  (installed)" : "");
            var button = new Button
            {
                Content = label,
                IsEnabled = !updateOnly || matchingBuild,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += async (_, _) =>
            {
                win.Close();
                _cnfLatestTag = _cnfLatestUrl = _cnfLatestUpdateUrl = null;
                await CnfInstallAsync(tag, url);
            };
            stack.Children.Add(button);
        }
        var close = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Choose a CNF release to download:", 14, "Text.Heading"), new ScrollViewer { Content = stack, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } }, close);
        win.ShowDialog();
    }

    private void CnfShowBigWarning(string text)
    {
        var win = NewDialog("CNF", 560, 260);
        var message = new TextBlock
        {
            Text = Localizer.T(text),
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = Themed("Status.DangerText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var ok = new Button
        {
            Content = Localizer.T("OK"),
            Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(22, 8, 22, 8),
            IsDefault = true,
            IsCancel = true
        };
        ok.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[] { message }, ok);
        win.ShowDialog();
    }

    private async Task<bool> CnfInstallAsync(string tag, string url)
    {
        if (_cnfBusy || _cnfRunning)
        {
            _cnfNote = $"Install skipped: CNF is busy (busy={_cnfBusy}, running={_cnfRunning}).";
            UpdateCnfState();
            return false;
        }
        var installed = false;
        _cnfKeptFiles = false;
        if (CnfActive != CnfRunner.Gimzzy && CnfFilesPresent
            && !CnfFolderPath.Equals(CnfDefaultFolderOf(CnfActive), StringComparison.OrdinalIgnoreCase)
            && LocBox.Show(Localizer.T("This replaces the runner files in a folder you chose yourself:") + "\n\n" + CnfFolderPath
                    + "\n" + InstallFinder.Describe(CnfFolderPath) + "\n\n" + Localizer.T("Continue?"),
                "CNF", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            _cnfKeptFiles = true;
            _quickSetupCnf = null;
            UpdateCnfState();
            return false;
        }
        _cnfRecoveryRequired = false;
        var zipPath = Path.Combine(Path.GetTempPath(), "cnf-" + Guid.NewGuid().ToString("N") + ".zip");
        var ownsDownload = false;
        var gimzzy = CnfActive == CnfRunner.Gimzzy;
        var dir = CnfFolderPath;
        _cnfBusy = true;
        _cnfNote = "Downloading larp.zip...";
        UpdateCnfState();
        try
        {
            using (var resp = await NvidiaHttp.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                ownsDownload = true;
                await resp.Content.CopyToAsync(fs);
            }
            await DownloadCheck.EnsureFileAsync(NvidiaHttp, url, zipPath);
            await Task.Run(() => RunnerPackage.Install(zipPath, dir, "bin/larp.exe", CnfIsKeptFile,
                gimzzy ? GimzzyRedirectDataFolder : null));
            CnfActiveTag = tag;
            _configService.Save(_config);
            _cnfNote = null;
            installed = true;
            CnfLog($"Installed CNF {tag} into {dir}.");
            QuickSetupCnfConfiguring();
            EndQuickSetupCnf(await CnfConfigureAsync());
        }
        catch (Exception ex)
        {
            _cnfRecoveryRequired = ex is RunnerPackage.RecoveryException;
            _quickSetupCnf = null;
            _cnfNote = "Install failed: " + ex.Message;
        }
        finally
        {
            _cnfBusy = false;
            try { if (ownsDownload) File.Delete(zipPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            UpdateCnfState();
        }
        return installed;
    }

    private static bool CnfIsKeptFile(string relative)
    {
        var r = relative.Replace('\\', '/').TrimStart('/');
        return r.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
            || r.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)
            || r.StartsWith("saves/", StringComparison.OrdinalIgnoreCase)
            || r.StartsWith("saves.", StringComparison.OrdinalIgnoreCase)
            || r.Equals("last-choice.txt", StringComparison.OrdinalIgnoreCase)
            || r.Equals("game-dir.txt", StringComparison.OrdinalIgnoreCase)
            || r.Equals("options.ini", StringComparison.OrdinalIgnoreCase);
    }

    private void CnfErrorFix_Click(object sender, RoutedEventArgs e)
    {
        CnfGearMenu.IsOpen = false;
        AmericasLauncher.Services.ExternalLink.Open("https://larpcity.xyz/wiki/errors.html");
    }

    private void CnfPlayS_Click(object sender, RoutedEventArgs e) => _ = CnfRunAsync("series-s.cmd");

    private void CnfPlay_Click(object sender, RoutedEventArgs e) =>
        _ = CnfRunAsync(CnfActive == CnfRunner.Gimzzy ? "play.cmd" : CnfSelectedIsX() ? "series-x.cmd" : "series-s.cmd");

    private bool CnfSelectedIsX() => CnfActive == CnfRunner.Gimzzy ? ReadGimzzyChoice().Console == 0 : _config.OneClickCnfConsole == "x";

    private void CnfConsoleS_Click(object sender, RoutedEventArgs e) => SetCnfConsole(isX: false);

    private void CnfConsoleX_Click(object sender, RoutedEventArgs e) => SetCnfConsole(isX: true);

    private void SetCnfConsole(bool isX)
    {
        if (CnfActive == CnfRunner.Gimzzy)
        {
            WriteGimzzyChoice(console: isX ? 0 : 1, size: null);
        }
        else
        {
            _config.OneClickCnfConsole = isX ? "x" : "s";
            try { _configService.Save(_config); } catch { }
        }
        ApplyCnfConsoleThumb(animate: true);
    }

    private void ApplyCnfConsoleThumb(bool animate)
    {
        if (CnfConsoleThumbOffset is null) return;
        double target = CnfSelectedIsX() ? 101 : 0;
        if (!animate)
        {
            CnfConsoleThumbOffset.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            CnfConsoleThumbOffset.X = target;
            return;
        }
        var anim = new System.Windows.Media.Animation.DoubleAnimation(target, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
        };
        CnfConsoleThumbOffset.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, anim);
    }

    private void CnfPlayX_Click(object sender, RoutedEventArgs e) => _ = CnfRunAsync("series-x.cmd");

    private async Task<bool> CnfConfigureAsync()
    {
        var runner = CnfActive;
        SetCnfConfigurePending(runner, true);
        var configured = await CnfRunConfigureAsync();
        SetCnfConfigurePending(runner, !configured);
        return configured;
    }

    private bool CnfConfigureIsPending(CnfRunner runner) =>
        _config.CnfConfigurePending.Contains(runner.ToString(), StringComparer.OrdinalIgnoreCase);

    private void SetCnfConfigurePending(CnfRunner runner, bool pending)
    {
        if (CnfConfigureIsPending(runner) == pending) return;
        _config.CnfConfigurePending.RemoveAll(name => string.Equals(name, runner.ToString(), StringComparison.OrdinalIgnoreCase));
        if (pending) _config.CnfConfigurePending.Add(runner.ToString());
        _configService.Save(_config);
    }

    private async Task<bool> CnfRunConfigureAsync()
    {
        var ps1 = Path.Combine(CnfFolderPath, "bin", "configure.ps1");
        if (!File.Exists(ps1))
        {
            CnfLog("bin\\configure.ps1 is not in the CNF folder, so nothing was configured.");
            return true;
        }
        if (string.IsNullOrWhiteSpace(_config.GameFolder) || !Directory.Exists(_config.GameFolder))
        {
            CnfShowBigWarning("Set the Game Folder in Settings first. configure.cmd asks for it as its first question.");
            return false;
        }

        var gameDir = _config.GameFolder.TrimEnd('\\');
        var wrapper = Path.Combine(Path.GetTempPath(), "AmericasLauncher-configure.ps1");
        File.WriteAllText(wrapper,
            "param([string]$ConfigurePath, [string]$GameDir)\r\n" +
            "$ErrorActionPreference = 'Stop'\r\n" +
            "function Read-Host {\r\n" +
            "    param([Parameter(Position = 0)][string]$Prompt, [switch]$AsSecureString)\r\n" +
            "    Write-Host -NoNewline \"$Prompt \"\r\n" +
            "    return [Console]::In.ReadLine()\r\n" +
            "}\r\n" +
            "& $ConfigurePath -GameDir $GameDir\r\n" +
            "if (-not $?) { exit 1 }\r\n");
        var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{wrapper}\" -ConfigurePath \"{ps1}\" -GameDir \"{gameDir}\"";
        var cts = new CancellationTokenSource();
        _cnfCts = cts;
        _cnfRunning = true;
        _cnfConfiguring = true;
        _cnfNote = null;
        UpdateCnfState();
        CnfLog("> configure.cmd");
        string? lastShown = null;
        var configured = false;
        try
        {
            void Line(string line)
            {
                CnfLog(line);
                SetCnfPrompt("");
            }
            void Partial(string text)
            {
                var plain = TerminalText.StripControlSequences(text).Trim();
                if (plain == lastShown) return;
                lastShown = plain;
                SetCnfPrompt(plain);
            }
            var code = await ProcessRunner.RunInteractiveAsync("powershell.exe", args, CnfFolderPath, Line,
                send => { _cnfSend = send; }, cts.Token, partial: Partial);
            CnfLog($"configure finished with code {code}.");
            if (code == 0 && CnfActive == CnfRunner.Gimzzy) await GimzzyChooseCacheAsync();
            configured = code == 0;
        }
        catch (OperationCanceledException)
        {
            CnfLog("configure stopped.");
        }
        catch (Exception ex)
        {
            CnfLog("ERROR: " + ex.Message);
        }
        finally
        {
            _cnfSend = null;
            _cnfCts = null;
            cts.Dispose();
            _cnfRunning = false;
            _cnfConfiguring = false;
            SetCnfPrompt("");
            UpdateCnfState();
            LoadCnfSettings();
        }
        return configured;
    }

    private void SetCnfPrompt(string text) => Dispatcher.BeginInvoke(() =>
    {
        if (CnfPromptText == null) return;
        CnfPromptText.Text = text;
        CnfPromptText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    });

    private async Task CnfRunAsync(string script)
    {
        if (!CnfInstalled || _cnfRunning || _cnfBusy) return;
        var path = Path.Combine(CnfFolderPath, script);
        if (!File.Exists(path))
        {
            LocBox.Show($"{script} is not in the CNF folder. Install CNF again.", "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var cts = new CancellationTokenSource();
        var watch = new CancellationTokenSource();
        _cnfCts = cts;
        _cnfRunning = true;
        var autoStopped = false;
        _cnfNote = null;
        UpdateCnfState();
        DiscordRpcService.GameStarted();
        var playKey = PlayKey(CnfActive);
        PlayTimeStart(playKey, CnfDisplayName(CnfActive));
        CnfLog($"> {script}");
        HideRunProblem();
        var diagnosis = new RunDiagnosis(_config.GameExe);
        int? gameCode = null;
        try
        {
            if (CnfActive == CnfRunner.Community && CnfTitleFolder() is { } title)
                LarpCitySettings.SelectLaunchConsole(Path.Combine(title, "menu_style.ini"), script == "series-s.cmd");
            MatchCnfWindowSetting();
            void Line(string line)
            {
                CnfLog(line);
                var plain = TerminalText.StripControlSequences(line).Trim();
                diagnosis.Watch(plain);
                var exit = System.Text.RegularExpressions.Regex.Match(plain, @"^exit\s+(-?\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (exit.Success && int.TryParse(exit.Groups[1].Value, out var reported)) gameCode = reported;
                var exited = exit.Success || plain.Contains("Press any key", StringComparison.OrdinalIgnoreCase);
                if (!autoStopped && exited)
                {
                    autoStopped = true;
                    cts.Cancel();
                }
            }
            var hdr = CnfActive == CnfRunner.Community ? _config.CommunityHdr : null;
            var displays = hdr == null ? [] : LarpCityDisplay.Connected();
            var selection = LarpCityDisplay.Select(displays, hdr);
            var display = selection.Effective;
            if (selection.FallbackNotice is { } fallback) CnfLog(fallback);
            if (hdr?.Enable == true && selection.HdrNotice is { } notice) CnfLog(notice);
            if (CnfIsCommunity)
                WatchCnfGameExit(CnfFolderPath, watch.Token, selection.Target);
            var code = await ProcessRunner.RunInteractiveAsync("cmd.exe", $@"/d /c .\{script}", CnfFolderPath, Line,
                send => { _cnfSend = send; }, cts.Token,
                environment: WindowEnvironment(hdr?.Environment(display?.Active, display?.WhiteNits, display?.PeakNits)));
            CnfLog(autoStopped ? $"{script} closed: the game has exited, so the window was stopped." : $"{script} finished with code {code}.");
            gameCode ??= code;
        }
        catch (OperationCanceledException)
        {
            CnfLog(autoStopped ? $"{script} closed: the game has exited, so the window was stopped." : $"{script} stopped.");
        }
        catch (Exception ex)
        {
            CnfLog("ERROR: " + ex.Message);
        }
        finally
        {
            _cnfSend = null;
            _cnfCts = null;
            watch.Cancel();
            cts.Dispose();
            _cnfRunning = false;
            UpdateCnfState();
            DiscordRpcService.GameEnded();
            if (PlayTimeStop(playKey) is { } played) CnfLog(played);
            if (gameCode is { } ended) ShowRunProblem(diagnosis.Finish(ended), CnfLog);
            LoadCnfSettings();
            CommandLineGameEnded();
        }
    }

    private void CnfStop_Click(object sender, RoutedEventArgs e) => _cnfCts?.Cancel();

    private static string CnfModsPath => Path.Combine(CnfOriginalFolder, "mods");

    private void RefreshCnfPaths()
    {
        if (CnfSavePathBox == null) return;
        RefreshCnfSavePaths();
        RefreshCnfModsBoxes();
    }

    private static string CnfOriginalFolder =>
        string.IsNullOrWhiteSpace(CnfFolderOverride) ? CnfDefaultFolder : CnfFolderOverride;

    private void RefreshCnfSavePaths()
    {
        SetCnfSaveBox(CnfSavePathBox, CnfSaveOpenButton, CnfSaveNesting, CnfOriginalFolder);
        SetCnfSaveBox(CnfCommunitySavePathBox, CnfCommunitySaveOpenButton, CnfCommunitySaveNesting, CnfCommunityFolder);
        SetCnfSaveBox(CnfAmdSavePathBox, CnfAmdSaveOpenButton, CnfAmdSaveNesting, CnfAmdFolder);
        SetCnfSaveBox(CnfGimzzySavePathBox, CnfGimzzySaveOpenButton, CnfGimzzySaveNesting, GimzzyDataRoot,
            "Not found yet. Start Gimzzy once so its data\\TITLE_ID\\saves folder is created, then press Refresh.");
    }

    private static void SetCnfSaveBox(TextBox? box, Button? open, TextBlock? warning, string folder, string? missing = null)
    {
        if (box == null || open == null) return;
        var saves = FindSavesFolderIn(Path.Combine(folder, "data"));
        box.Text = saves ?? Localizer.T(missing ?? "Not found yet. Start CNF once so its data\\TITLE_ID\\saves folder is created, then press Refresh.");
        box.FlowDirection = saves == null && Localizer.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        open.IsEnabled = saves != null;
        if (warning != null)
            warning.Visibility = saves != null && Directory.Exists(Path.Combine(saves, "saves"))
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void OpenCnfSaves(string folder)
    {
        if (FindSavesFolderIn(Path.Combine(folder, "data")) is string saves) OpenFolder(saves);
    }

    private void CnfSaveOpen_Click(object sender, RoutedEventArgs e) => OpenCnfSaves(CnfOriginalFolder);

    private void CnfCommunitySaveOpen_Click(object sender, RoutedEventArgs e) => OpenCnfSaves(CnfCommunityFolder);

    private void CnfAmdSaveOpen_Click(object sender, RoutedEventArgs e) => OpenCnfSaves(CnfAmdFolder);

    private void CnfGimzzySaveOpen_Click(object sender, RoutedEventArgs e) => OpenCnfSaves(GimzzyDataRoot);

    private void CnfSaveRefresh_Click(object sender, RoutedEventArgs e) => RefreshCnfSavePaths();

    private void CnfModsOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(CnfModsPath)) OpenFolder(CnfModsPath);
    }


    private void CnfInputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        SendCnfInput();
    }

    private void CnfSend_Click(object sender, RoutedEventArgs e) => SendCnfInput();

    private void SendCnfInput()
    {
        var text = CnfInputBox.Text;
        CnfInputBox.Clear();
        CnfLog($"> {text}");
        if (_cnfSend != null) _cnfSend(text);
        else CnfLog("(No script is running, so nothing received this.)");
    }
}
