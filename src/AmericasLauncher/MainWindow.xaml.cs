// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using AmericasLauncher.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow : Window
{
    private readonly ConfigService _configService = new();
    private readonly RunnerService _runners = new();
    private readonly LaunchService _launcher = new();
    private readonly LauncherUpdateService _launcherUpdates = new();
    private readonly PortStatusService _portStatus = new();
    private readonly AppConfig _config;
    private readonly List<RunnerProfile> _profiles;
    private readonly List<RunnerProfile> _launchProfiles = new();
    private bool _portLoadedOnce;
    private string? _latestReleaseUrl;
    private LauncherUpdateResult? _latestUpdate;

    private Process? _runningProcess;
    private Task<bool>? _gitAvailability;
    private bool _reportedMissingGit;

    private CancellationTokenSource? _launchCts;
    private RunnerProfile? _launchProfile;
    private bool _runnerBusy;
    private bool _stopRequested;

    public MainWindow()
    {
        InitializeComponent();
        WireProgressSweep();

        Width = Math.Min(1600, SystemParameters.WorkArea.Width);
        Height = Math.Min(900, SystemParameters.WorkArea.Height);
        BuildNvOtherSettings();

        var version = LauncherUpdateService.CurrentVersionString;
        Title = "Americas Launcher";
        TitleBarText.Text = Title;
        SidebarVersionText.Text = $"v{version}";
        LauncherUpdateStatusText.Text = $"Current version: v{version}";

        _config = _configService.Load();
        MiniXsService.BaseFolder = _config.MiniXsFolder;
        MiniXsService.LinkedDir = _config.MiniXsLinkedDir;
        foreach (var (id, exe) in _config.LinkedRunners) RunnerService.Linked[id] = exe;
        ApplySidebarState(animate: false);
        Loaded += (_, _) => StartSidebarGlow();
        _configService.SaveFailed += ConfigSaveFailed;
        CnfFolderOverride = _config.CnfFolder;
        CnfCommunityFolderOverride = _config.CnfCommunityFolder;
        CnfAmdFolderOverride = _config.CnfAmdFolder;
        FoxHoundFolderOverride = _config.FoxHoundFolder;
        _profiles = ConfigService.LoadProfiles();
        foreach (var id in CustomIds)
        {
            var customProfile = _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            var url = CustomUrl(id);
            if (customProfile != null && !string.IsNullOrWhiteSpace(url))
                customProfile.GitUrl = url;
            var (box, _) = CustomUi(id);
            if (box != null) box.Text = url;
        }
        _launchStore = LaunchOptionsStore.Load();
        if (_launchStore.LoadProblem != null) Log("[!] " + _launchStore.LoadProblem);

        foreach (var custom in _profiles.Where(p => p.IsCustom)) _defaultCustomNames[custom.Id] = custom.Name;
        ApplyCustomRunnerNames();
        RunnerService.CustomRunnersRoot = _config.CustomRunnersDir;
        RunnerService.CustomCacheRoot = _config.CustomCacheDir;
        RunnerService.VodkaRoot = _config.VodkaRoot;

        MigrateAddedCustomRunners();
        RebuildLaunchList();
        GameFolderBox.Text = _config.GameFolder;
        GameExeBox.Text = _config.GameExe;
        AutoUpdateToggle.IsChecked = _config.AutoUpdate;
        LimitStartupChecksToggle.IsChecked = _config.LimitStartupChecks;
        DiscordRpcToggle.IsChecked = _config.DiscordRpcEnabled;

        _languageInit = true;
        Localizer.SetLanguage(_config.Language);
        LanguageBox.SelectedValue = Localizer.Language;
        _languageInit = false;

        UiScaleSlider.Value = Math.Clamp(_config.UiScale, 50, 100);
        StartMaximizedToggle.IsChecked = _config.StartMaximized;
        ApplyUiScale(UiScaleSlider.Value);
        Loaded += (_, _) => ClampWindowToScreen();
        Localizer.Apply(this);
        AutoUpdateToggle.Content = _config.AutoUpdate ? "Auto Update: ON" : "Auto Update: OFF";
        DiscordRpcToggle.Content = _config.DiscordRpcEnabled ? "Discord RPC · GTA VI: ON" : "Discord RPC · GTA VI: OFF";
        DiscordRpcService.SetEnabled(_config.DiscordRpcEnabled);
        ReviewBeforeBuildToggle.IsChecked = _config.ReviewBeforeBuild;
        ApplyReviewBeforeBuild();
        ShowPreLaunchTipsToggle.IsChecked = _config.ShowPreLaunchTips;
        SteamShowGameNameToggle.IsChecked = _config.SteamShowGameName;
        SteamGameNameBox.Text = _config.SteamGameName;
        SteamUpdateLabels();
        ApplyShowPreLaunchTips();
        ControllerNavToggle.IsChecked = _config.EnableControllerNavigation;
        ApplyControllerNav();
        InitControllerNavigation();
        UpdateMissingPathsBanner();
        UpdateCustomDirBoxes();
        EnsureLogTimer();


        Loaded += (_, _) => { LoadReleaseNotes(); UpdateOneClickState(); Localizer.ApplyAll(); };
        ReadCommandLine();
        Loaded += async (_, _) => await AutoCheckUpdateAsync();

        Loaded += async (_, _) => await CheckAllRunnersHealthAsync();
        Loaded += async (_, _) => await FindGameOnFirstStartAsync();
        Loaded += (_, _) => UpdateTitleSection(HomeNavButton);
        Loaded += (_, _) => UpdatePlayTimeViews();
        Loaded += (_, _) => StartSaveBackupTimers();
        UpdateRunnerLegendAndButtons(Selected);

        InitNewTags();

        RunnerBox.PreviewMouseLeftButtonDown += RunnerBox_CardClicked;
        RunnerBox.SelectionChanged += async (_, _) =>
        {
            if (Selected?.Id is { } shown && shown != _revealedRunnerId)
            {
                _revealedRunnerId = shown;
                RevealBannerText(LaunchBannerText);
            }
            await OnRunnerSelectionChangedAsync();
        };
        Loaded += async (_, _) => await RefreshVersionAsync();
        Closing += (_, _) => FlushLaunchOptionsSave();
        Closing += (_, _) => PlayTimeCheckpoint();
        Closed += (_, _) => StopPlayTracking();
        StateChanged += (_, _) => UpdateWindowCaption();
        if (_config.StartMaximized)
        {
            WindowState = WindowState.Maximized;
            UpdateWindowCaption();
        }
    }

    private void UpdateWindowCaption()
    {
        var isMax = WindowState == WindowState.Maximized;
        RootGrid.Margin = isMax ? new Thickness(7) : new Thickness(0);
        MaxRestoreIcon.Data = Geometry.Parse(isMax ? "M0,2 H7 V9 H0 Z M2,2 V0 H9 V7 H7" : "M0,0 H9 V9 H0 Z");
    }

    private void StartMaximized_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = StartMaximizedToggle.IsChecked == true;
        if (_config.StartMaximized == enabled) return;
        _config.StartMaximized = enabled;
        _configService.Save(_config);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private RunnerProfile? Selected => RunnerBox.SelectedItem as RunnerProfile;

    private readonly ConcurrentQueue<string> _logQueue = new();
    private readonly ConcurrentQueue<string> _nvidiaLogQueue = new();
    private DispatcherTimer? _logTimer;

    private void Log(string msg) => _logQueue.Enqueue(msg);

    private void EnsureLogTimer()
    {
        if (_logTimer != null) return;
        _logTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _logTimer.Tick += (_, _) =>
        {
            var idle = _logQueue.IsEmpty && _nvidiaLogQueue.IsEmpty && _reviLogQueue.IsEmpty && _cnfLogQueue.IsEmpty;
            var rate = TimeSpan.FromMilliseconds(idle ? 250 : 50);
            if (_logTimer!.Interval != rate) _logTimer.Interval = rate;
            FlushLog(_logQueue, LogBox);
            FlushLog(_nvidiaLogQueue, NvidiaLogBox);
            FlushLog(_reviLogQueue, ReVIctoryLogBox);
            FlushLog(_cnfLogQueue, CnfLogBox);
        };
        _logTimer.Start();
        Closed += (_, _) => { _logTimer!.Stop(); DiscordRpcService.Shutdown(); };
    }

    private static void FlushLog(ConcurrentQueue<string> queue, AnsiLogBox log)
    {
        if (queue.IsEmpty) return;
        var lines = new List<string>();
        while (lines.Count < 80 && queue.TryDequeue(out var line))
            lines.Add(line);
        log.AppendLines(lines);
    }

    private int _refreshCounter;

    private void SetStatus(string text, Brush color)
    {
        StatusText.Text = text;
        StatusText.Foreground = ThemeBrushes.Get("Text.Heading");
        StatusDot.Fill = color;
        StatusDot.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private string? GamePathProblem() => GamePaths.Problem(_config.GameFolder, _config.GameExe);

    private void GamePath_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => box.ScrollToHorizontalOffset(double.MaxValue));
    }

    private void UpdateMissingPathsBanner()
    {
        if (MissingPathsBanner == null || GamePathHint == null) return;
        var problem = GamePathProblem();
        MissingPathsText.Text = GamePathHint.Text = problem ?? "";
        MissingPathsBanner.Visibility = GamePathHint.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowGameSettings()
    {
        UpdateMissingPathsBanner();
        UpdateGameSetupIndicators();
        SettingsNavButton.IsChecked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => GameSetupCard.BringIntoView());
    }

    private bool RequireGamePaths()
    {
        if (GamePathProblem() is not { } msg) return true;
        UpdateMissingPathsBanner();
        SetStatus(msg, ThemeBrushes.Get("Status.Danger"));
        var win = NewDialog("Settings", 500, 210);
        var open = new Button { Content = "Open Settings", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        open.Click += (_, _) => { win.Close(); ShowGameSettings(); };
        cancel.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[] { Txt(msg, 14, "Text.Heading") }, open, cancel);
        win.ShowDialog();
        return false;
    }

    private string SelectedGpu => "both";

    private static readonly string[] CustomIds = { "custom", "custom2", "custom3" };

    private static bool IsCustomId(string? id) =>
        CustomIds.Any(c => string.Equals(c, id, StringComparison.OrdinalIgnoreCase));

    private string CustomUrl(string id)
    {
        var configured = id.ToLowerInvariant() switch
        {
            "custom2" => _config.CustomRunner2GitUrl,
            "custom3" => _config.CustomRunner3GitUrl,
            _ => _config.CustomRunnerGitUrl
        };
        return !string.IsNullOrWhiteSpace(configured) ? configured
            : _profiles?.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))?.GitUrl ?? "";
    }

    private void SetCustomUrl(string id, string url)
    {
        switch (id.ToLowerInvariant())
        {
            case "custom2": _config.CustomRunner2GitUrl = url; break;
            case "custom3": _config.CustomRunner3GitUrl = url; break;
            default: _config.CustomRunnerGitUrl = url; break;
        }
    }

    private (System.Windows.Controls.TextBox? Box, System.Windows.Controls.TextBlock? Status) CustomUi(string id) => id.ToLowerInvariant() switch
    {
        "custom2" => (CustomRunner2UrlBox, CustomRunner2UrlStatusText),
        "custom3" => (CustomRunner3UrlBox, CustomRunner3UrlStatusText),
        _ => (CustomRunnerUrlBox, CustomRunnerUrlStatusText)
    };

    private void CustomRunnerUrlSave_Click(object sender, RoutedEventArgs e) =>
        SaveCustomUrl((sender as FrameworkElement)?.Tag as string ?? "custom");

    private bool SaveCustomUrl(string id)
    {
        var (box, status) = CustomUi(id);
        var url = (box?.Text ?? "").Trim().TrimEnd('/');
        if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            url = url[..^4];

        if (url != CustomUrl(id))
        {
            if (CustomRunnerInUse()) return false;
            _config.InstalledVersions.Remove(id);
        }
        SetCustomUrl(id, url);
        _configService.Save(_config);

        var custom = _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (custom != null && custom.GitUrl != url)
        {
            custom.GitUrl = url;
            custom.HealthState = RunnerHealthState.NotInstalled;
        }

        if (status != null)
        {
            status.Text = string.IsNullOrWhiteSpace(url)
                ? "Cleared. This Custom Runner's buttons are disabled until a GitHub URL is set."
                : $"Saved: {url}";
            status.Foreground = string.IsNullOrWhiteSpace(url) ? ThemeBrushes.Get("Status.WarningVivid") : ThemeBrushes.Get("Status.SuccessVivid");
        }

        UpdateRunnerLegendAndButtons(Selected);

        if (custom != null) _ = CheckAllRunnersHealthAsync();
        if (custom != null && Selected == custom) _ = RefreshVersionAsync();
        return true;
    }

    private bool CustomRunnerInUse()
    {
        if (!Progress.IsIndeterminate && _launchCts == null) return false;
        LocBox.Show("Wait for the current operation or game to finish before changing a Custom Runner.",
            "Custom Runner", MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    private void UpdateCustomDirBoxes()
    {
        if (CustomRunnersDirBox != null)
            CustomRunnersDirBox.Text = string.IsNullOrWhiteSpace(_config.CustomRunnersDir) ? Paths.Root : _config.CustomRunnersDir;
        if (CustomCacheDirBox != null)
            CustomCacheDirBox.Text = string.IsNullOrWhiteSpace(_config.CustomCacheDir) ? RunnerService.PipelineCacheDir : _config.CustomCacheDir;
    }

    private static string GetFolderDialogInitialDirectory(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            try
            {
                var fullPath = Path.GetFullPath(candidate);
                if (Directory.Exists(fullPath)) return fullPath;

                var parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent)) return parent;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(userProfile) ? userProfile : AppContext.BaseDirectory;
    }
    private void BrowseCustomRunnersDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = Localizer.T("Select Custom Runners Directory"),
            InitialDirectory = GetFolderDialogInitialDirectory(CustomRunnersDirBox?.Text)
        };
        if (dlg.ShowDialog() == true)
        {
            _config.CustomRunnersDir = dlg.FolderName;
            RunnerService.CustomRunnersRoot = dlg.FolderName;
            _configService.Save(_config);
            UpdateCustomDirBoxes();
            RefreshStorage_Click(this, new RoutedEventArgs());
            _ = CheckAllRunnersHealthAsync();
            _ = RefreshVersionAsync();
        }
    }

    private void ResetCustomRunnersDir_Click(object sender, RoutedEventArgs e)
    {
        _config.CustomRunnersDir = "";
        RunnerService.CustomRunnersRoot = "";
        _configService.Save(_config);
        UpdateCustomDirBoxes();
        RefreshStorage_Click(this, new RoutedEventArgs());
        _ = CheckAllRunnersHealthAsync();
        _ = RefreshVersionAsync();
    }

    private void BrowseCustomCacheDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = Localizer.T("Select Custom Pipeline / Shader Cache Directory"),
            InitialDirectory = GetFolderDialogInitialDirectory(CustomCacheDirBox?.Text)
        };
        if (dlg.ShowDialog() == true)
        {
            _config.CustomCacheDir = dlg.FolderName;
            RunnerService.CustomCacheRoot = dlg.FolderName;
            _configService.Save(_config);
            UpdateCustomDirBoxes();
            RefreshStorage_Click(this, new RoutedEventArgs());
        }
    }

    private void ResetCustomCacheDir_Click(object sender, RoutedEventArgs e)
    {
        _config.CustomCacheDir = "";
        RunnerService.CustomCacheRoot = "";
        _configService.Save(_config);
        UpdateCustomDirBoxes();
        RefreshStorage_Click(this, new RoutedEventArgs());
    }

    private static void DeleteKeepingSavesAndMods(string dir) => RunnerCleanup.RemoveBuild(dir);

    private async void CoolStart_Click(object sender, RoutedEventArgs e)
    {
        if (!CanResetStorage()) return;
        try
        {
            var targets = CoolStartTargets();
            if (targets.Count == 0)
            {
                LocBox.Show("No default builds or caches to remove. Custom folders are kept.", "Cool Start",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!ConfirmCoolStart(targets.Keys) || !CanResetStorage()) return;
            _storageDeleting = true;
            IsEnabled = false;
            try
            {
                foreach (var (path, forget) in targets)
                {
                    if (!CanResetDirectory(path)) continue;
                    await Task.Run(() => DeleteKeepingSavesAndMods(path));
                    forget();
                    _configService.Save(_config);
                }
            }
            finally
            {
                _storageDeleting = false;
                IsEnabled = true;
                RefreshLocationBars();
                RefreshCnfPaths();
                UpdateCnfState();
                UpdateFoxHoundState();
                LoadLaunchOptionsEditor();
                _ = RefreshStorageAsync();
                _ = CheckAllRunnersHealthAsync();
                _ = RefreshVersionAsync();
            }
            LocBox.Show("Cool Start finished. Your save exports, data, mods and custom folders were kept.",
                "Cool Start", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Cool Start failed: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string ConsoleModeFor(RunnerProfile profile) =>
        CommandLineConsoleFor(profile) ?? (IsVodka(profile) ? (_config.ConsoleMode.GetValueOrDefault("vodka") == "x" ? "x" : "s") : "off");

    private RadioButton? _titleNav;

    private void UpdateTitleSection(RadioButton? nav)
    {
        if (nav == null || TitleSectionText == null) return;
        _titleNav = nav;
        var row = nav.Content as Panel;
        var names = row?.Children.OfType<StackPanel>().FirstOrDefault() ?? row;
        var label = nav.Content is TextBlock only
            ? only.Text
            : names?.Children.OfType<TextBlock>().LastOrDefault(t => !Equals(t.Tag, "Monogram") && t.Text != "New")?.Text;
        TitleSectionText.Text = string.IsNullOrWhiteSpace(label) ? "" : " - " + label;
    }

    private void SetUpdateIndicator(bool available)
    {
        var v = available ? Visibility.Visible : Visibility.Collapsed;
        TitleUpdateText.Visibility = v;
        SettingsUpdateDot.Visibility = v;
    }


    private static bool IsNvidiaProfile(RunnerProfile p) => string.Equals(p.Id, "nvidia", StringComparison.OrdinalIgnoreCase);

    private const string NvidiaSite = "https://git.gtahub.st";
    private const string NvidiaRepo = "TrustNo1/Darner";

    private static readonly (string Tag, string Url)[] NvidiaBundledVersions =
    {
        ("v2026.12.02.03-test", "https://fluxerusercontent.com/attachments/1577726860270252033/1577946068081967106/darner.v2026.12.02.03-test.exe?ex=6b12684b&is=6b1116cb&hm=75a25f5bbe40b3c149227a6da0a6f65ba9b86e64341d61d67762530418d35949"),
        ("v2026.12.02.02", "https://fluxerusercontent.com/attachments/1577726860270252033/1577849534250221570/darner.exe?ex=6b120e63&is=6b10bce3&hm=f2d77843c1c20f774ebf99328861a0fe63fa9b736fe962e91cb0ec1a67468a43"),
        ("v2026.12.02.01", "https://fluxerusercontent.com/attachments/1577726860270252033/1577736132261576705/darner.exe?ex=6b11a4c6&is=6b105346&hm=9b58ddccadfeb75327e40f28155650c1e674093461dfc9018423ca5d6406398f"),
    };

    private static readonly System.Net.Http.HttpClient NvidiaHttp = CreateHttp(TimeSpan.FromMinutes(15));

    private static readonly System.Net.Http.HttpClient ApiHttp = CreateHttp(TimeSpan.FromSeconds(20));

    private static System.Net.Http.HttpClient CreateHttp(TimeSpan timeout)
    {
        var client = new System.Net.Http.HttpClient(new GitHubRateLimitHandler()) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AmericasLauncher");
        return client;
    }

    private string NvidiaExe => string.IsNullOrWhiteSpace(_config.NvidiaFolder) ? "" : Path.Combine(_config.NvidiaFolder, "darner.exe");

    private bool NvidiaInstalled => NvidiaExe != "" && File.Exists(NvidiaExe);

    private bool _nvidiaBusy;
    private bool _nvidiaRunning;
    private bool _preloadOnce;
    private CancellationTokenSource? _nvidiaCts;
    private Action<string>? _nvidiaSend;

    private void UpdateNvidiaState()
    {
        if (NvidiaStatusText == null) return;
        var installed = NvidiaInstalled;
        if (!_nvidiaBusy)
            NvidiaStatusText.Text = installed
                ? $"Installed: {NvidiaExe}" + (string.IsNullOrEmpty(_config.NvidiaTag) ? "" : $" (release {_config.NvidiaTag})")
                : "Not installed yet. Click Install.";
        NvidiaInstallButton.IsEnabled = !_nvidiaBusy && !_nvidiaRunning;
        NvidiaCheckButton.IsEnabled = !_nvidiaBusy && installed;
        NvidiaFramegenButton.IsEnabled = !_nvidiaBusy && !_nvidiaRunning && installed;
        NvidiaStopButton.IsEnabled = _nvidiaRunning;
        NvidiaPreloadButton.IsEnabled = !_nvidiaBusy && !_nvidiaRunning && installed;
        SetPagePill(NvidiaPill, NvidiaPillDot, NvidiaLineDot, _nvidiaRunning, _nvidiaBusy, installed);
        SyncPageRunnerStates();
    }

    private void NvidiaLog(string msg) => _nvidiaLogQueue.Enqueue(msg);

    private static async Task<System.Text.Json.JsonElement> GetNvidiaApiAsync(string path)
    {
        using var resp = await ApiHttp.GetAsync($"{NvidiaSite}/api/v1/repos/{NvidiaRepo}/{path}");
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string DarnerAssetUrl(System.Text.Json.JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != System.Text.Json.JsonValueKind.Array) return "";
        var fallback = "";
        foreach (var asset in assets.EnumerateArray())
        {
            var name = JsonText(asset, "name");
            var url = JsonText(asset, "browser_download_url");
            if (string.Equals(name, "darner.exe", StringComparison.OrdinalIgnoreCase)) return url;
            if (fallback.Length == 0 && name.StartsWith("darner", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) fallback = url;
        }
        return fallback;
    }

    private static async Task<(string Tag, string Url)> GetLatestNvidiaAsync()
    {
        var release = await GetNvidiaApiAsync("releases/latest");
        var tag = JsonText(release, "tag_name");
        var url = DarnerAssetUrl(release);
        if (tag.Length == 0 || url.Length == 0)
            throw new InvalidOperationException("the latest release has no darner.exe.");
        return (tag, url);
    }

    private static async Task<(List<(string Tag, string Url)> Versions, string? Warning)> GetNvidiaLinksAsync()
    {
        var list = new List<(string Tag, string Url)>(NvidiaBundledVersions);
        string? warning = null;
        var seen = new HashSet<string>(list.Select(v => v.Tag), StringComparer.OrdinalIgnoreCase);
        try
        {
            var releases = await GetNvidiaApiAsync("releases?limit=50");
            if (releases.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var release in releases.EnumerateArray())
                {
                    var tag = JsonText(release, "tag_name");
                    var url = DarnerAssetUrl(release);
                    if (tag.Length == 0 || url.Length == 0 || !seen.Add(tag)) continue;
                    list.Add((tag, url));
                }
        }
        catch (Exception ex)
        {
            warning = ex.Message;
        }
        return (list, warning);
    }

    private void NvidiaInstall_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGamePaths()) return;
        NvidiaInstallMenu.IsOpen = true;
    }

    private void NvidiaGear_Click(object sender, RoutedEventArgs e) => NvidiaGearMenu.IsOpen = true;

    private void NvidiaDeleteExe_Click(object sender, RoutedEventArgs e)
    {
        NvidiaGearMenu.IsOpen = false;
        if (_nvidiaBusy || _nvidiaRunning)
        {
            LocBox.Show("Stop the game before deleting darner.exe.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var exe = NvidiaExe;
        if (exe == "" || !File.Exists(exe))
        {
            LocBox.Show("There is no darner.exe to delete yet. Install the runner first.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!StorageIdle() || !ConfirmRemoval("Delete only darner.exe? Other files are kept.", exe)
            || !StorageIdle() || exe != NvidiaExe || !CanDeleteRunnerExe(exe)) return;
        try
        {
            File.Delete(exe);
            _config.NvidiaTag = "";
            _configService.Save(_config);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not delete darner.exe: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        UpdateNvidiaState();
    }

    private void NvidiaDeleteAll_Click(object sender, RoutedEventArgs e)
    {
        NvidiaGearMenu.IsOpen = false;
        if (_nvidiaBusy || _nvidiaRunning)
        {
            LocBox.Show("Stop the game before deleting darner.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var localDarner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "darner");
        var exe = NvidiaExe;
        if (exe == "" && !Directory.Exists(localDarner))
        {
            LocBox.Show("There is nothing to delete yet. Install the runner first.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            if (!ConfirmRunnerRemoval("Darner", exe, localDarner, out var preserve) || exe != NvidiaExe) return;
            if (exe != "" && File.Exists(exe)) File.Delete(exe);
            if (preserve && Directory.Exists(localDarner)) DeleteKeepingSavesAndMods(localDarner);
            else RunnerService.DeleteDirectorySafe(localDarner);
            _config.NvidiaTag = "";
            _config.NvidiaFolder = "";
            if (!preserve) _config.AutoSaveInstalled.Remove(AutoSaveDarner);
            _configService.Save(_config);
            RebuildAutoSaveList();
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not delete everything about darner: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        UpdateNvidiaState();
        LoadNvidiaSettings();
    }

    private async void NvidiaInstallLast_Click(object sender, RoutedEventArgs e)
    {
        NvidiaInstallMenu.IsOpen = false;
        await NvidiaInstallAsync(null, null);
    }

    private async void NvidiaInstallOld_Click(object sender, RoutedEventArgs e)
    {
        NvidiaInstallMenu.IsOpen = false;
        await ShowNvidiaOldReleasesAsync();
    }

    private bool IsRunnerDestination(string target)
    {
        var full = Path.GetFullPath(target);
        return !new[] { _config.GameExe, Environment.ProcessPath }.Any(path =>
            !string.IsNullOrWhiteSpace(path) && full.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
    }

    private async Task NvidiaInstallAsync(string? releaseTag, string? downloadUrl)
    {
        if (_nvidiaBusy || _nvidiaRunning) return;

        string folder;
        if (!string.IsNullOrWhiteSpace(_config.NvidiaFolder) && Directory.Exists(_config.NvidiaFolder))
        {
            folder = _config.NvidiaFolder;
        }
        else
        {
            LocBox.Show(
                "darner.exe must be downloaded into the folder where your game files and the game's exe are " +
                "(the folder that contains game_scarlett_master.exe).\n\nNext, choose that folder.",
                "Darner", MessageBoxButton.OK, MessageBoxImage.Information);

            var dlg = new OpenFolderDialog
            {
                Title = Localizer.T("Choose the folder with your game files and exe"),
                InitialDirectory = Directory.Exists(_config.GameFolder) ? _config.GameFolder : ""
            };
            if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;
            folder = dlg.FolderName;
        }

        var target = Path.Combine(folder, "darner.exe");
        var previous = (_config.NvidiaFolder, _config.NvidiaTag);
        string? failure = null;
        _nvidiaBusy = true;
        UpdateNvidiaState();
        NvidiaStatusText.Text = "Downloading darner.exe...";
        NvidiaLog(releaseTag == null
            ? $"Downloading the newest darner.exe from {NvidiaSite}/{NvidiaRepo}/releases ..."
            : $"Downloading darner.exe of release {releaseTag} from {NvidiaSite}/{NvidiaRepo}/releases ...");
        try
        {
            var tag = releaseTag ?? "";
            string exeUrl;
            if (releaseTag == null)
            {
                var latest = await GetLatestNvidiaAsync();
                tag = latest.Tag;
                exeUrl = latest.Url;
            }
            else
            {
                exeUrl = downloadUrl ?? $"{NvidiaSite}/{NvidiaRepo}/releases/download/{tag}/darner.exe";
            }
            var lastShown = DateTime.MinValue;
            await RunnerExecutable.InstallAsync(NvidiaHttp, exeUrl, target,
                () => previous == (_config.NvidiaFolder, _config.NvidiaTag)
                    && !_nvidiaRunning && IsRunnerDestination(target),
                () =>
                {
                    (_config.NvidiaFolder, _config.NvidiaTag) = (folder, tag);
                    try { _configService.SaveOrThrow(_config); }
                    catch
                    {
                        (_config.NvidiaFolder, _config.NvidiaTag) = previous;
                        throw;
                    }
                },
                (done, total) =>
                {
                    if (DateTime.UtcNow - lastShown <= TimeSpan.FromMilliseconds(300)) return;
                    lastShown = DateTime.UtcNow;
                    NvidiaStatusText.Text = total > 0
                        ? $"Downloading darner.exe... {done * 100 / total}%"
                        : $"Downloading darner.exe... {done / 1048576} MB";
                }, verify: file => DownloadCheck.EnsureAsync(NvidiaHttp, exeUrl, file));
            NvidiaLog($"Downloaded: {target}" + (tag.Length > 0 ? $" (release {tag})" : ""));
        }
        catch (Exception ex)
        {
            failure = "Install failed: " + ex.Message;
            NvidiaLog(failure);
        }
        finally
        {
            _nvidiaBusy = false;
            UpdateNvidiaState();
            if (failure != null) NvidiaStatusText.Text = failure;
        }
    }

    private void NvidiaChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        NvidiaGearMenu.IsOpen = false;
        if (_nvidiaBusy || _nvidiaRunning)
        {
            LocBox.Show("Wait until darner has finished.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new OpenFolderDialog
        {
            Title = Localizer.T("Choose the folder with your game files and exe"),
            InitialDirectory = Directory.Exists(_config.NvidiaFolder) ? _config.NvidiaFolder
                : Directory.Exists(_config.GameFolder) ? _config.GameFolder : ""
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;

        _config.NvidiaFolder = dlg.FolderName;
        _configService.Save(_config);
        if (!File.Exists(NvidiaExe))
            LocBox.Show("No darner.exe is in that folder yet. Click Install to download it there.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
        UpdateNvidiaState();
    }

    private async void NvidiaCheckManual_Click(object sender, RoutedEventArgs e)
    {
        NvidiaGearMenu.IsOpen = false;
        if (_nvidiaBusy || _nvidiaRunning)
        {
            LocBox.Show("Wait until darner has finished.", "Darner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Choose the darner.exe you added yourself"),
            Filter = "darner.exe|darner.exe",
            InitialDirectory = Directory.Exists(_config.NvidiaFolder) ? _config.NvidiaFolder : ""
        };
        if (dlg.ShowDialog(this) != true) return;

        var path = dlg.FileName;
        if (!string.Equals(Path.GetFileName(path), "darner.exe", StringComparison.OrdinalIgnoreCase))
        {
            LocBox.Show("The file must be darner.exe.", "Darner", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _nvidiaBusy = true;
        UpdateNvidiaState();
        NvidiaStatusText.Text = "Checking darner.exe against all releases...";
        string tag = "unknown";
        string? problem = null;
        try
        {
            using (var fs = File.OpenRead(path))
            {
                var hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs)).ToLowerInvariant();
                tag = await FindNvidiaReleaseByHashAsync(hash) ?? "unknown";
            }
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }
        finally
        {
            _nvidiaBusy = false;
        }
        if (problem != null)
        {
            LocBox.Show("Could not check the release page: " + problem, "Darner", MessageBoxButton.OK, MessageBoxImage.Warning);
            tag = "unknown";
        }

        _config.NvidiaFolder = Path.GetDirectoryName(path)!;
        _config.NvidiaTag = tag;
        _configService.Save(_config);
        if (!File.Exists(Path.Combine(_config.NvidiaFolder, "game_scarlett_master.exe")))
            LocBox.Show("darner.exe is set. Note: game_scarlett_master.exe was not found in that folder; darner must be in the game's folder.",
                "Darner", MessageBoxButton.OK, MessageBoxImage.Warning);
        UpdateNvidiaState();
    }

    private static async Task<string?> FindNvidiaReleaseByHashAsync(string sha256)
    {
        for (var page = 1; page <= 50; page++)
        {
            var releases = await GetNvidiaApiAsync($"releases?limit=50&page={page}");
            if (releases.ValueKind != System.Text.Json.JsonValueKind.Array) break;
            var count = 0;
            foreach (var release in releases.EnumerateArray())
            {
                count++;
                var tag = JsonText(release, "tag_name");
                if (tag.Length == 0) continue;
                if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var digest = JsonText(asset, "digest");
                        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(digest[7..], sha256, StringComparison.OrdinalIgnoreCase))
                            return tag;
                    }
                if (JsonText(release, "body").Contains(sha256, StringComparison.OrdinalIgnoreCase)) return tag;
            }
            if (count < 50) break;
        }
        return null;
    }

    private async void NvidiaCheck_Click(object sender, RoutedEventArgs e)
    {
        _nvidiaBusy = true;
        UpdateNvidiaState();
        NvidiaStatusText.Text = "Checking for updates...";
        string message;
        try
        {
            var latest = (await GetLatestNvidiaAsync()).Tag;
            if (latest.Length == 0) message = "Could not read the latest release.";
            else if (string.IsNullOrEmpty(_config.NvidiaTag)) message = $"Latest release: {latest}. The installed version is unknown: click Install to update.";
            else if (string.Equals(_config.NvidiaTag, "unknown", StringComparison.OrdinalIgnoreCase)) message = $"The installed version is unknown. Latest release: {latest}. Click Install to get it.";
            else if (string.Equals(latest, _config.NvidiaTag, StringComparison.OrdinalIgnoreCase)) message = $"Up to date (release {latest}).";
            else message = $"An update is available ({_config.NvidiaTag} -> {latest}). Click Install to update.";
        }
        catch
        {
            message = "Could not check (offline?).";
        }
        _nvidiaBusy = false;
        UpdateNvidiaState();
        NvidiaStatusText.Text = message;
    }

    private async void NvidiaFramegen_Click(object sender, RoutedEventArgs e)
    {
        if (!NvidiaInstalled || _nvidiaRunning) return;
        var exe = NvidiaExe;
        var cts = new CancellationTokenSource();
        _nvidiaCts = cts;
        _nvidiaRunning = true;
        UpdateNvidiaState();
        DiscordRpcService.GameStarted();
        PlayTimeStart("nvidia", "Darner");
        NvidiaLog($"> {exe}");
        HideRunProblem();
        var diagnosis = new RunDiagnosis(Path.Combine(Path.GetDirectoryName(exe)!, "game_scarlett_master.exe"));
        var preload = _preloadOnce;
        _preloadOnce = false;
        if (preload)
        {
            NvidiaLog("Preloading shaders first (DARNER_PRELOAD=1). This can take a while.");
        }
        try
        {
            var code = await ProcessRunner.RunInteractiveAsync(
                exe, "", Path.GetDirectoryName(exe), line => { NvidiaLog(line); diagnosis.Watch(line); },
                send => { _nvidiaSend = send; },
                cts.Token,
                preload ? new Dictionary<string, string?> { ["DARNER_PRELOAD"] = "1", ["VICTORY_PRELOAD"] = "1" } : null);
            NvidiaLog($"darner.exe exited with code {code}.");
            ShowRunProblem(diagnosis.Finish(code), NvidiaLog);
        }
        catch (OperationCanceledException)
        {
            NvidiaLog("Stopped.");
        }
        catch (Exception ex)
        {
            NvidiaLog("ERROR: " + ex.Message);
        }
        finally
        {
            _nvidiaSend = null;
            _nvidiaCts = null;
            cts.Dispose();
            _nvidiaRunning = false;
            UpdateNvidiaState();
            DiscordRpcService.GameEnded();
            if (PlayTimeStop("nvidia") is { } played) NvidiaLog(played);
            LoadNvidiaSettings();
        }
    }

    private void NvidiaStop_Click(object sender, RoutedEventArgs e) => _nvidiaCts?.Cancel();

    private void NvidiaInputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        SendNvidiaInput();
    }

    private void NvidiaInputSend_Click(object sender, RoutedEventArgs e) => SendNvidiaInput();

    private void SendNvidiaInput()
    {
        var text = NvidiaInputBox.Text;
        NvidiaInputBox.Clear();
        NvidiaLog($"> {text}");
        if (_nvidiaSend != null) _nvidiaSend(text);
        else NvidiaLog("(darner.exe is not running, so nothing received this.)");
    }


    private static readonly (string Size, string Mode)[] NvSeriesSModes =
        { ("720", "quality"), ("626", "balanced"), ("540", "performance"), ("360", "ultraperformance") };

    private bool _nvLoading;
    private bool _nvDirty;

    private static string NvSettingsPath()
    {
        string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        if (Env("DARNER_MENU_FILE") is { } file) return file;
        var home = Env("DARNER_HOME") ?? Env("VICTORY_HOME")
            ?? Path.Combine(Env("LOCALAPPDATA") ?? "", "darner");
        return Path.Combine(home, "darner-settings.txt");
    }

    private string _nvFileStamp = "";
    private DispatcherTimer? _nvWatchTimer;

    private static string NvSettingsStamp()
    {
        var path = NvSettingsPath();
        return File.Exists(path) ? path + "|" + File.GetLastWriteTimeUtc(path).Ticks : "";
    }

    private void NvWatchSettingsFile()
    {
        if (_nvWatchTimer != null) return;
        _nvWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _nvWatchTimer.Tick += (_, _) =>
        {
            if (NvidiaNavButton.IsChecked != true || _nvLoading || _nvDirty) return;
            if (NvSettingsStamp() != _nvFileStamp) LoadNvidiaSettings();
        };
        _nvWatchTimer.Start();
    }

    private static Dictionary<string, string> NvReadSettings()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var path = NvSettingsPath();
            if (!File.Exists(path)) return d;
            foreach (var line in File.ReadAllLines(path))
            {
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                var key = line[..i].Trim();
                if (key.StartsWith("DARNER_", StringComparison.Ordinal)) d[key] = line[(i + 1)..].Trim();
            }
        }
        catch {   }
        return d;
    }

    private static string NvSelectedTag(System.Windows.Controls.ComboBox box) =>
        (box.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "";

    private static void NvSelectTag(System.Windows.Controls.ComboBox box, string tag, string fallback)
    {
        foreach (var o in box.Items)
            if (o is System.Windows.Controls.ComboBoxItem it && string.Equals(it.Tag as string, tag, StringComparison.Ordinal))
            {
                box.SelectedItem = it;
                return;
            }
        if (tag != fallback) NvSelectTag(box, fallback, fallback);
    }

    private static string NvSizeForMode(string mode) =>
        NvSeriesSModes.FirstOrDefault(m => m.Mode == mode).Size ?? "720";

    private void LoadNvidiaSettings()
    {
        if (NvDlssBox == null) return;
        NvWatchSettingsFile();
        _nvFileStamp = NvSettingsStamp();
        var exists = File.Exists(NvSettingsPath());
        NvSettingsBody.IsEnabled = exists;
        NvSettingsLockText.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
        if (!exists) { NvSettingsStatus.Text = ""; return; }
        if (_nvDirty) return;
        var d = NvReadSettings();
        string Get(string key, string def) => d.TryGetValue(key, out var v) ? v : def;

        _nvLoading = true;
        try
        {
            var dlss = Get("DARNER_MENU_DLSS", "quality");
            NvSelectTag(NvDlssBox, dlss, "quality");
            NvSelectTag(NvXInputBox, dlss, "quality");
            var fg = Get("DARNER_MENU_FRAMEGEN", "0");
            NvSelectTag(NvFramegenBox, fg == "1" ? "2" : fg, "0");
            NvSelectTag(NvFgTypeBox, Get("DARNER_MENU_FG_TYPE", "auto"), "auto");
            NvSelectTag(NvFpsBox, Get("DARNER_MENU_FPS", "1000"), "1000");
            NvSelectTag(NvReflexBox, Get("DARNER_REFLEX", ""), "");
            NvSelectTag(NvConsoleBox, Get("DARNER_MENU_CONSOLE", "series-x"), "series-x");
            NvSelectTag(NvXResBox, Get("DARNER_MENU_RES", "1440"), "1440");
            NvSelectTag(NvAspectBox, Get("DARNER_ASPECT", ""), "");
            NvSelectTag(NvSResBox, dlss, "quality");
            NvSelectTag(NvSOutBox, Get("DARNER_MENU_S_OUT", ""), "");
            NvSelectTag(NvModelBox, Get("DARNER_DLSS_PRESET", ""), "");
            NvSelectTag(NvTexQualityBox, Get("DARNER_TEXTURE_QUALITY", "full"), "full");
            NvMfgCheck.IsChecked = Get("DARNER_MFG_UNLOCKER", "") == "1";
            NvFpsLineCheck.IsChecked = Get("DARNER_FPS_LINE", "1") != "0";
            NvPanelCheck.IsChecked = Get("DARNER_PANEL", "0") == "1";
            NvFullscreenCheck.IsChecked = Get("DARNER_FULLSCREEN", "") == "1";
            NvMouseCheck.IsChecked = Get("DARNER_MOUSE_CAPTURE", "") == "1";
            NvMnkCheck.IsChecked = Get("DARNER_MNK", "") == "1";
            LoadNvOther(d);
            NvUpdatePictureRows();
            UpdateUpscaleInfo();
        }
        finally { _nvLoading = false; }
        NvSettingsStatus.Text = "Loaded from " + NvSettingsPath();
    }

    private void NvSettingsExpander_Expanded(object sender, RoutedEventArgs e) => LoadNvidiaSettings();

    private void NvKeybinds_Click(object sender, RoutedEventArgs e)
    {
        new KeybindsWindow(Path.GetDirectoryName(NvSettingsPath()) ?? "") { Owner = this }.ShowDialog();
    }


    private readonly Dictionary<string, FrameworkElement> _nvOtherControls = new();

    private void BuildNvOtherSettings()
    {
        var gray = ThemeBrushes.Get("Text.Muted");
        foreach (var group in NvOtherSettings.All.GroupBy(d => d.Group))
        {
            NvOtherPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = group.Key,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeBrushes.Get("Text.Primary"),
                Margin = new Thickness(0, 8, 0, 8)
            });
            var wrap = new System.Windows.Controls.WrapPanel();
            foreach (var def in group) wrap.Children.Add(BuildNvOtherRow(def, gray));
            NvOtherPanel.Children.Add(wrap);
        }
    }

    private static bool NvIsSwitch(NvOtherSetting def) =>
        !def.IsText && def.Values.Length == 2 &&
        def.Values.Any(v => v.Label == "On") && def.Values.Any(v => v.Label == "Off");

    private FrameworkElement BuildNvOtherRow(NvOtherSetting def, Brush labelBrush)
    {
        if (NvIsSwitch(def))
        {
            var box = new System.Windows.Controls.CheckBox
            {
                Content = def.Label,
                ToolTip = def.Hint,
                Width = 270,
                Margin = new Thickness(0, 0, 24, 10),
                FontSize = 13
            };
            box.Checked += NvSetting_Changed;
            box.Unchecked += NvSetting_Changed;
            _nvOtherControls[def.Key] = box;
            return box;
        }

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(0, 0, 24, 12), Width = 270 };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = def.Label.ToUpperInvariant(),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = labelBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
            ToolTip = def.Hint
        });

        if (def.IsText)
        {
            var text = new System.Windows.Controls.TextBox
            {
                Width = 260,
                FlowDirection = FlowDirection.LeftToRight,
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = def.Hint,
                FontSize = 13
            };
            if (TryFindResource("ModernTextBox") is Style textStyle) text.Style = textStyle;
            text.TextChanged += (_, _) => { if (!_nvLoading && IsLoaded) _nvDirty = true; };
            _nvOtherControls[def.Key] = text;
            panel.Children.Add(text);
            return panel;
        }

        var combo = new System.Windows.Controls.ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = def.Hint };
        if (TryFindResource("ModernComboBox") is Style comboStyle) combo.Style = comboStyle;
        foreach (var (value, label) in def.Values)
            combo.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = value, Content = label });
        combo.SelectedIndex = 0;
        combo.SelectionChanged += NvSetting_Changed;
        _nvOtherControls[def.Key] = combo;
        panel.Children.Add(combo);
        return panel;
    }

    private void LoadNvOther(Dictionary<string, string> file)
    {
        foreach (var def in NvOtherSettings.All)
        {
            if (!_nvOtherControls.TryGetValue(def.Key, out var control)) continue;
            var value = file.TryGetValue(def.Key, out var v) ? v : def.Default;
            if (def.Key == "DARNER_WATER_LIGHT" && value != "0") value = "";
            if (def.Key == "DARNER_SHADOW_LIFT" && value == "") value = "0";

            switch (control)
            {
                case System.Windows.Controls.CheckBox box:
                    box.IsChecked = value == def.Values.First(x => x.Label == "On").Value;
                    break;
                case System.Windows.Controls.TextBox text:
                    text.Text = value;
                    break;
                case System.Windows.Controls.ComboBox combo:
                    NvSelectTag(combo, value, def.Default);
                    break;
            }
        }
    }

    private IEnumerable<(string Key, string Value, string Default)> NvOtherWanted()
    {
        foreach (var def in NvOtherSettings.All)
        {
            if (!_nvOtherControls.TryGetValue(def.Key, out var control)) continue;
            string value = control switch
            {
                System.Windows.Controls.CheckBox box =>
                    def.Values.First(x => x.Label == (box.IsChecked == true ? "On" : "Off")).Value,
                System.Windows.Controls.TextBox text =>
                    text.Text.Replace("\r", "").Replace("\n", "").Trim(),
                System.Windows.Controls.ComboBox combo => NvSelectedTag(combo),
                _ => def.Default
            };
            yield return (def.Key, value, def.Default);
        }
    }

    private void NvUpdatePictureRows()
    {
        var s = NvSelectedTag(NvConsoleBox) == "series-s";
        NvSResRow.Visibility = s ? Visibility.Visible : Visibility.Collapsed;
        NvSOutRow.Visibility = s ? Visibility.Visible : Visibility.Collapsed;
        NvXInputRow.Visibility = s ? Visibility.Collapsed : Visibility.Visible;
        NvXResRow.Visibility = s ? Visibility.Collapsed : Visibility.Visible;
        NvAspectRow.Visibility = s ? Visibility.Collapsed : Visibility.Visible;
    }

    private void NvSetting_Changed(object sender, RoutedEventArgs e)
    {
        UpdateUpscaleInfo();
        if (!_nvLoading && IsLoaded) _nvDirty = true;
    }

    private void NvDlss_Changed(object sender, RoutedEventArgs e)
    {
        UpdateUpscaleInfo();
        if (_nvLoading || !IsLoaded) return;
        _nvDirty = true;
        var dlss = NvSelectedTag(NvDlssBox);
        _nvLoading = true;
        try
        {
            NvSelectTag(NvXInputBox, dlss, "quality");
            if (NvSelectedTag(NvConsoleBox) == "series-s")
                NvSelectTag(NvSResBox, dlss, "quality");
        }
        finally { _nvLoading = false; }
        UpdateUpscaleInfo();
    }

    private void NvXInput_Changed(object sender, RoutedEventArgs e)
    {
        if (_nvLoading || !IsLoaded) return;
        _nvDirty = true;
        if (NvSelectedTag(NvConsoleBox) == "series-s") return;
        _nvLoading = true;
        try { NvSelectTag(NvDlssBox, NvSelectedTag(NvXInputBox), "quality"); }
        finally { _nvLoading = false; }
        UpdateUpscaleInfo();
    }

    private void NvSRes_Changed(object sender, RoutedEventArgs e)
    {
        UpdateUpscaleInfo();
        if (_nvLoading || !IsLoaded) return;
        _nvDirty = true;
        if (NvSelectedTag(NvConsoleBox) != "series-s") return;
        _nvLoading = true;
        try { NvSelectTag(NvDlssBox, NvSelectedTag(NvSResBox), "quality"); }
        finally { _nvLoading = false; }
        UpdateUpscaleInfo();
    }

    private void NvConsole_Changed(object sender, RoutedEventArgs e)
    {
        UpdateUpscaleInfo();
        if (_nvLoading || !IsLoaded) return;
        _nvDirty = true;
        NvUpdatePictureRows();
    }

    private void NvSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlss = NvSelectedTag(NvDlssBox);
            var series = NvSelectedTag(NvConsoleBox);
            var wanted = new List<(string Key, string Value, string Default)>
            {
                ("DARNER_MENU_DLSS", dlss, "quality"),
                ("DARNER_MENU_FRAMEGEN", NvSelectedTag(NvFramegenBox), "0"),
                ("DARNER_MENU_FG_TYPE", NvSelectedTag(NvFgTypeBox), "auto"),
                ("DARNER_MFG_UNLOCKER", NvMfgCheck.IsChecked == true ? "1" : "", ""),
                ("DARNER_MENU_FPS", NvSelectedTag(NvFpsBox), "1000"),
                ("DARNER_REFLEX", NvSelectedTag(NvReflexBox), ""),
                ("DARNER_FPS_LINE", NvFpsLineCheck.IsChecked == true ? "1" : "0", "1"),
                ("DARNER_PANEL", NvPanelCheck.IsChecked == true ? "1" : "0", "0"),
                ("DARNER_FULLSCREEN", NvFullscreenCheck.IsChecked == true ? "1" : "", ""),
                ("DARNER_MOUSE_CAPTURE", NvMouseCheck.IsChecked == true ? "1" : "", ""),
                ("DARNER_MNK", NvMnkCheck.IsChecked == true ? "1" : "", ""),
                ("DARNER_MENU_CONSOLE", series, "series-x"),
                ("DARNER_DLSS_PRESET", NvSelectedTag(NvModelBox), ""),
                ("DARNER_TEXTURE_QUALITY", NvSelectedTag(NvTexQualityBox), "full")
            };
            if (series == "series-s")
            {
                wanted.Add(("DARNER_MENU_S_RES", NvSizeForMode(dlss), NvSizeForMode(dlss)));
                wanted.Add(("DARNER_MENU_S_OUT", NvSelectedTag(NvSOutBox), ""));
            }
            else
            {
                wanted.Add(("DARNER_MENU_RES", NvSelectedTag(NvXResBox), "1440"));
                wanted.Add(("DARNER_ASPECT", NvSelectedTag(NvAspectBox), ""));
            }

            wanted.AddRange(NvOtherWanted());

            var path = NvWriteSettings(wanted);
            _nvDirty = false;
            NvSettingsStatus.Text = "Saved. Applies at the next start of darner.exe.";
            NvidiaLog("Settings saved to " + path);
        }
        catch (Exception ex)
        {
            NvSettingsStatus.Text = "Could not save: " + ex.Message;
        }
    }

    private static string NvWriteSettings(IEnumerable<(string Key, string Value, string Default)> wanted)
    {
        var path = NvSettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();

        foreach (var (key, value, def) in wanted)
        {
            var found = false;
            for (var i = 0; i < lines.Count; i++)
            {
                var eq = lines[i].IndexOf('=');
                if (eq <= 0 || lines[i][..eq].Trim() != key) continue;
                lines[i] = key + "=" + value;
                found = true;
            }
            if (!found && value != def) lines.Add(key + "=" + value);
        }
        if (lines.Count == 0 || !lines.Any(l => l.Trim().Length > 0))
            lines.Insert(0, "# Saved by the F1 menu; applied over the play settings at every start (an empty value: unset).");

        File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n", new System.Text.UTF8Encoding(false));
        return path;
    }


    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        UpdateTitleSection(sender as RadioButton);
        _ = Dispatcher.BeginInvoke(PlacePageConsoles);
        if (LaunchView == null || ReleaseNotesView == null || PortStatusView == null || SettingsView == null || NvidiaView == null || CnfView == null || HomeView == null || SaveView == null || ModsView == null) return;
        FlushLaunchOptionsSave();
        HomeView.Visibility = HomeNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (HomeNavButton.IsChecked == true) UpdateOneClickState();
        ReleaseNotesView.Visibility = ReleaseNotesNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (ReleaseNotesNavButton.IsChecked == true) { LoadReleaseNotes(); _ = FetchAvailableReleaseAsync(); }
        SaveView.Visibility = SaveNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (SaveNavButton.IsChecked == true) { RefreshSavePage(); RefreshVictorySavePage(); RefreshVodkaSavePage(); _ = RefreshAutoSaveListAsync(); }
        ModsView.Visibility = ModsNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SaveBackupView.Visibility = SaveBackupNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (SaveBackupNavButton.IsChecked == true) _ = RefreshSaveBackupPageAsync();
        if (ModsNavButton.IsChecked != true && PortwatchHost?.Content is Controls.PortwatchBrowser browser) browser.Close();
        RuntimeView.Visibility = RuntimeNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (RuntimeNavButton.IsChecked == true) _ = RefreshRuntimePageAsync();
        if (ModsNavButton.IsChecked == true) { RefreshModsPage(); RefreshVictoryModsPage(); }
        if (SaveNavButton.IsChecked == true || ModsNavButton.IsChecked == true) RefreshCnfPaths();
        LaunchView.Visibility = LaunchNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (LaunchNavButton.IsChecked == true) SyncPageRunnerStates();
        NvidiaView.Visibility = NvidiaNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NvidiaNavButton.IsChecked == true) { UpdateNvidiaState(); LoadNvidiaSettings(); }
        CnfView.Visibility = CnfNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (CnfNavButton.IsChecked != true) SetVodkaOnCnf(false);
        if (CnfNavButton.IsChecked == true && !EnsureCnfShown()) { UpdateCnfState(); LoadCnfSettings(); }
        PortStatusView.Visibility = PortStatusNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = SettingsNavButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (Localizer.Translating) Localizer.ApplyAll();

        if (PortStatusNavButton.IsChecked == true && !_portLoadedOnce)
        {
            _portLoadedOnce = true;
            await LoadPortStatusAsync();
        }

        if (SettingsNavButton.IsChecked == true)
        {
            UpdateMissingPathsBanner();
            UpdateGameSetupIndicators();
            LoadLaunchOptionsEditor();
            await RefreshStorageAsync();
        }
    }

    private readonly LaunchOptionsStore _launchStore;
    private RunnerProfile? _launchOptionsRunner;
    private RunnerProfile? _launchOptionsTarget;
    private readonly System.Collections.ObjectModel.ObservableCollection<EnvVarRow> _envRows = new();
    private bool _loadingLaunchOptions;
    private DispatcherTimer? _launchOptionsSaveTimer;

    private void LoadLaunchOptionsEditor()
    {
        FlushLaunchOptionsSave();
        LaunchEnvRows.ItemsSource = _envRows;

        var installed = _launchProfiles.Where(p => !p.IsPageRunner && RunnerInstalled(p)).ToList();
        if (!_vodkaOnCnf && _profiles.FirstOrDefault(IsVodka) is { } vodka && RunnerInstalled(vodka))
            installed.Add(vodka);
        var requested = _launchOptionsTarget;
        _launchOptionsTarget = null;
        if (requested is { IsPageRunner: false } && installed.All(p => p.Id != requested.Id))
            installed.Add(requested);
        var target = installed.FirstOrDefault(p => p.Id == requested?.Id)
                     ?? installed.FirstOrDefault(p => p.Id == _launchOptionsRunner?.Id)
                     ?? installed.FirstOrDefault(p => p.Id == Selected?.Id)
                     ?? installed.FirstOrDefault();

        _loadingLaunchOptions = true;
        LaunchOptionsRunnerBox.ItemsSource = installed;
        LaunchOptionsRunnerBox.SelectedItem = target;
        _loadingLaunchOptions = false;

        var enabled = target != null;
        LaunchOptionsRunnerBox.IsEnabled = LaunchOptionsArgsBox.IsEnabled = enabled;
        AddEnvRowButton.IsEnabled = PasteEnvListButton.IsEnabled = RemoveAllEnvRowsButton.IsEnabled = enabled;

        if (target == null)
        {
            _launchOptionsRunner = null;
            _loadingLaunchOptions = true;
            ClearEnvRows();
            LaunchOptionsArgsBox.Text = "";
            _loadingLaunchOptions = false;
            UpdateEnvRowsEmptyText();
            SetLaunchOptionsStatus("No runners are installed yet. Install one on the Launch page first.", ThemeBrushes.Get("Text.StatusIdle"));
            return;
        }

        ShowLaunchOptions(target);
    }

    private void ShowLaunchOptions(RunnerProfile profile)
    {
        _launchOptionsRunner = profile;
        var options = _launchStore.Get(profile.Id);

        _loadingLaunchOptions = true;
        ClearEnvRows();
        if (options != null)
            foreach (var (name, value) in options.Env) AddEnvRow(name, value);
        LaunchOptionsArgsBox.Text = options?.ExtraArgs ?? "";
        _loadingLaunchOptions = false;

        UpdateEnvRowsEmptyText();
        if (_launchStore.LoadProblem is { } problem)
            SetLaunchOptionsStatus(problem, ThemeBrushes.Get("Status.WarningVivid"));
        else
            SetLaunchOptionsStatus(DescribeLaunchOptions(options), ThemeBrushes.Get("Text.StatusIdle"));
    }

    private void OpenRunnerSettings_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: RunnerProfile profile }) return;
        e.Handled = true;
        OpenRunnerSettings(profile);
    }

    private void RunnerGear_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } profile) OpenRunnerSettings(profile);
    }

    private void OpenRunnerSettings(RunnerProfile profile)
    {
        if (IsCustomId(profile.Id))
        {
            ShowRunnerSettingsPopup(profile, finishSetup: false);
            return;
        }
        if (profile.IsPageRunner)
        {
            OpenPageRunnerSettings(profile);
            return;
        }

        if (!RunnerInstalled(profile))
        {
            Log($"{profile.Name} is not installed yet. Install it to give it launch options.");
            return;
        }

        FlushLaunchOptionsSave();
        _launchOptionsTarget = profile;

        if (SettingsNavButton.IsChecked == true) LoadLaunchOptionsEditor();
        else SettingsNavButton.IsChecked = true;
        RunnerSettingsExpander.IsExpanded = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => LaunchOptionsCard.BringIntoView());
    }

    private void LaunchOptionsRunner_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingLaunchOptions || LaunchOptionsRunnerBox.SelectedItem is not RunnerProfile profile) return;
        if (profile.Id == _launchOptionsRunner?.Id) return;
        FlushLaunchOptionsSave();
        ShowLaunchOptions(profile);
    }

    private EnvVarRow AddEnvRow(string name = "", string value = "")
    {
        var row = new EnvVarRow { Name = name, Value = value };
        row.PropertyChanged += EnvRow_PropertyChanged;
        _envRows.Add(row);
        UpdateEnvRowsEmptyText();
        return row;
    }

    private void ClearEnvRows()
    {
        foreach (var row in _envRows) row.PropertyChanged -= EnvRow_PropertyChanged;
        _envRows.Clear();
    }

    private void UpdateEnvRowsEmptyText()
    {
        var empty = _envRows.Count == 0;
        LaunchEnvEmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        LaunchEnvHeader.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void EnvRow_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvVarRow.Name) or nameof(EnvVarRow.Value)) ScheduleLaunchOptionsSave();
    }

    private void LaunchOptionsArgs_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        ScheduleLaunchOptionsSave();

    private void AddEnvRow_Click(object sender, RoutedEventArgs e) => AddEnvRow();

    private void RemoveEnvRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: EnvVarRow row }) return;
        row.PropertyChanged -= EnvRow_PropertyChanged;
        _envRows.Remove(row);
        UpdateEnvRowsEmptyText();
        ScheduleLaunchOptionsSave();
    }

    private void RemoveAllEnvRows_Click(object sender, RoutedEventArgs e)
    {
        if (_launchOptionsRunner is not { } profile || _envRows.Count == 0) return;
        var answer = LocBox.Show(this, $"Remove all {_envRows.Count} environment variable(s) for {profile.Name}?",
            "Remove all variables", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        ClearEnvRows();
        UpdateEnvRowsEmptyText();
        ScheduleLaunchOptionsSave();
    }

    private void PasteEnvList_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.GetText(); }
        catch { text = ""; }

        var env = LaunchOptionsService.ParseEnv(text, out var errors);
        if (env.Count == 0)
        {
            SetLaunchOptionsStatus("Nothing to paste: copy lines like NAME=value first.", ThemeBrushes.Get("Status.DangerMuted"));
            return;
        }

        foreach (var blank in _envRows.Where(r => r.Name.Trim() == "" && r.Value.Trim() == "").ToList())
        {
            blank.PropertyChanged -= EnvRow_PropertyChanged;
            _envRows.Remove(blank);
        }

        foreach (var (name, value) in env)
        {
            var existing = _envRows.FirstOrDefault(r => string.Equals(r.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) existing.Value = value;
            else AddEnvRow(name, value);
        }

        UpdateEnvRowsEmptyText();
        FlushLaunchOptionsSave(force: true);
        if (errors.Count > 0)
            SetLaunchOptionsStatus(LaunchOptionsStatusText.Text + $" Skipped {errors.Count} line(s). {errors[0]}", ThemeBrushes.Get("Status.WarningVivid"));
    }

    private void CopyEnvList_Click(object sender, RoutedEventArgs e)
    {
        var rows = _envRows.Where(r => r.Name.Trim() != "").ToList();
        var args = LaunchOptionsArgsBox.Text.Trim();
        if (rows.Count == 0 && args == "")
        {
            SetLaunchOptionsStatus("Nothing to copy yet.", ThemeBrushes.Get("Text.StatusIdle"));
            return;
        }

        var sb = new System.Text.StringBuilder();
        if (_launchOptionsRunner != null) sb.Append("# ").Append(_launchOptionsRunner.Name).AppendLine(" launch options");
        if (args != "") sb.Append("# Extra arguments: ").AppendLine(args);
        foreach (var row in rows) sb.Append(row.Name.Trim()).Append('=').AppendLine(row.Value);

        try
        {
            Clipboard.SetText(sb.ToString());
            SetLaunchOptionsStatus($"Copied {rows.Count} variable(s) to the clipboard.", ThemeBrushes.Get("Status.SuccessVivid"));
        }
        catch (Exception ex)
        {
            SetLaunchOptionsStatus("Could not copy: " + ex.Message, ThemeBrushes.Get("Status.DangerMuted"));
        }
    }

    private void ScheduleLaunchOptionsSave()
    {
        if (_loadingLaunchOptions || _launchOptionsRunner == null) return;
        if (_launchOptionsSaveTimer == null)
        {
            _launchOptionsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _launchOptionsSaveTimer.Tick += (_, _) => FlushLaunchOptionsSave(force: true);
        }
        _launchOptionsSaveTimer.Stop();
        _launchOptionsSaveTimer.Start();
    }

    private void FlushLaunchOptionsSave(bool force = false)
    {
        var pending = _launchOptionsSaveTimer?.IsEnabled == true;
        _launchOptionsSaveTimer?.Stop();
        if (pending || force) SaveLaunchOptions();
    }

    private void SaveLaunchOptions()
    {
        if (_launchOptionsRunner is not { } profile) return;

        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var problems = 0;
        string? firstProblem = null;
        for (var i = 0; i < _envRows.Count; i++)
        {
            var row = _envRows[i];
            var name = row.Name.Trim();
            var value = row.Value;

            if (name == "" && value.Trim() == "") { row.Error = null; continue; }
            if (name == "") row.Error = "Add a name.";
            else if (!LaunchOptionsService.IsValidName(name)) row.Error = "A name cannot contain =.";
            else if (env.ContainsKey(name)) row.Error = "This name is already in a row above.";
            else if (LaunchOptionsService.CheckValue(value) is { } valueProblem) row.Error = valueProblem;
            else { env[name] = value; row.Error = null; continue; }

            problems++;
            firstProblem ??= $"Row {i + 1}: {row.Error}";
        }

        var options = new RunnerLaunchOptions { Env = env, ExtraArgs = LaunchOptionsArgsBox.Text.Trim() };
        _launchStore.Set(profile.Id, options);
        if (_launchStore.Save() is { } saveError)
        {
            SetLaunchOptionsStatus("Not saved: " + saveError, ThemeBrushes.Get("Status.DangerMuted"));
            return;
        }

        var saved = "Saved. " + DescribeLaunchOptions(options);
        if (_launchStore.TakeNotice() is { } notice)
            SetLaunchOptionsStatus($"{saved} {notice}", ThemeBrushes.Get("Status.WarningVivid"));
        else if (problems > 0)
            SetLaunchOptionsStatus($"{saved} {problems} row(s) skipped. {firstProblem}", ThemeBrushes.Get("Status.WarningVivid"));
        else
            SetLaunchOptionsStatus(saved, ThemeBrushes.Get("Status.SuccessVivid"));
    }

    private static string DescribeLaunchOptions(RunnerLaunchOptions? options)
    {
        if (options is not { IsEmpty: false }) return "No launch options. It starts normally.";
        var text = $"{options.Env.Count} variable(s)";
        if (!string.IsNullOrWhiteSpace(options.ExtraArgs)) text += $", arguments: {options.ExtraArgs.Trim()}";
        return text + ".";
    }

    private void SetLaunchOptionsStatus(string text, Brush color)
    {
        LaunchOptionsStatusText.Text = text;
        LaunchOptionsStatusText.Foreground = color;
    }

    private sealed record RunnerStorageItem(RunnerProfile? Profile, string Name, string SizeText, bool CanDelete, string Location = "");

    private async void RefreshStorage_Click(object sender, RoutedEventArgs e) => await RefreshStorageAsync();

    private async Task RefreshStorageAsync()
    {
        var cacheDir = RunnerService.PipelineCacheDir;
        PipelineCachePathText.Text = cacheDir;
        PipelineCacheLoadingText.Visibility = Visibility.Visible;
        DarnerCacheLoadingText.Visibility = Visibility.Visible;
        CnfOriginalCacheLoadingText.Visibility = Visibility.Visible;
        CnfCacheLoadingText.Visibility = Visibility.Visible;
        CnfAmdCacheLoadingText.Visibility = Visibility.Visible;
        RunnerStorageLoadingText.Visibility = Visibility.Visible;

        var (cacheBytes, items) = await Task.Run(() =>
        {
            var cBytes = RunnerService.GetDirectorySize(cacheDir);
            var list = _profiles.Where(p => !p.IsCustom).Select(StorageItemFor).ToList();
            list.Add(CnfStorageItem(CnfDisplayName(CnfRunner.Original), CnfOriginalFolder));
            list.Add(CnfStorageItem(CnfDisplayName(CnfRunner.Community), CnfCommunityFolder));
            list.Add(CnfStorageItem(CnfDisplayName(CnfRunner.Amd), CnfAmdFolder));
            list.Add(CnfStorageItem(CnfDisplayName(CnfRunner.Gimzzy), CnfGimzzyFolder));
            list.AddRange(_profiles.Where(p => p.IsCustom && !string.IsNullOrWhiteSpace(p.GitUrl)).Select(StorageItemFor));
            return (cBytes, list);
        });

        PipelineCacheSizeText.Text = Directory.Exists(cacheDir) ? RunnerService.FormatBytes(cacheBytes) : "0 B";
        DeletePipelineCacheButton.IsEnabled = Directory.Exists(cacheDir);
        PipelineCacheLoadingText.Visibility = Visibility.Collapsed;

        var vodkaCache = VodkaCacheDir();
        var vodkaCacheBytes = await Task.Run(() => RunnerService.GetDirectorySize(vodkaCache));
        VodkaCachePathText.Text = vodkaCache;
        VodkaCacheSizeText.Text = Directory.Exists(vodkaCache) ? RunnerService.FormatBytes(vodkaCacheBytes) : "0 B";
        DeleteVodkaCacheButton.IsEnabled = Directory.Exists(vodkaCache);
        RunnerStorageList.ItemsSource = items;
        RunnerStorageLoadingText.Visibility = Visibility.Collapsed;

        var darnerCache = DarnerCacheDir;
        var darnerBytes = await Task.Run(() => RunnerService.GetDirectorySize(darnerCache));
        DarnerCachePathText.Text = darnerCache;
        DarnerCacheSizeText.Text = Directory.Exists(darnerCache) ? RunnerService.FormatBytes(darnerBytes) : "0 B";
        DeleteDarnerCacheButton.IsEnabled = Directory.Exists(darnerCache);
        DarnerCacheLoadingText.Visibility = Visibility.Collapsed;

        await RefreshCacheRowAsync(CnfOriginalFolder, CnfOriginalCachePathText, CnfOriginalCacheSizeText, DeleteCnfOriginalCacheButton, CnfOriginalCacheLoadingText);
        await RefreshCacheRowAsync(CnfCommunityFolder, CnfCachePathText, CnfCacheSizeText, DeleteCnfCacheButton, CnfCacheLoadingText);
        await RefreshCacheRowAsync(CnfAmdFolder, CnfAmdCachePathText, CnfAmdCacheSizeText, DeleteCnfAmdCacheButton, CnfAmdCacheLoadingText);
    }

    private static RunnerStorageItem StorageItemFor(RunnerProfile p)
    {
        var dir = RunnerService.SourceDir(p);
        var release = RunnerService.ReleaseDir(p);
        var dirs = new[] { dir, release }.Where(Directory.Exists).ToList();
        var exists = dirs.Count > 0;
        return new RunnerStorageItem(p, p.Name, exists ? RunnerService.FormatBytes(dirs.Sum(RunnerService.GetDirectorySize)) : "Not installed", exists,
            Directory.Exists(dir) || !Directory.Exists(release) ? dir : release);
    }

    private static RunnerStorageItem CnfStorageItem(string name, string folder)
    {
        var exists = CnfFilesPresentIn(folder);
        return new RunnerStorageItem(null, name,
            exists ? RunnerService.FormatBytes(RunnerService.GetDirectorySize(folder)) : "Not installed",
            exists, folder);
    }

    private static async Task RefreshCacheRowAsync(string folder, System.Windows.Controls.TextBlock pathText, System.Windows.Controls.TextBlock sizeText, System.Windows.Controls.Button deleteButton, System.Windows.Controls.TextBlock loadingText)
    {
        var cache = Path.Combine(folder, "cache");
        var bytes = await Task.Run(() => RunnerService.GetDirectorySize(cache));
        pathText.Text = cache;
        sizeText.Text = Directory.Exists(cache) ? RunnerService.FormatBytes(bytes) : "0 B";
        deleteButton.IsEnabled = Directory.Exists(cache);
        loadingText.Visibility = Visibility.Collapsed;
    }

    private async void DeleteCnfCache_Click(object sender, RoutedEventArgs e) => await DeleteCnfCacheAsync(CnfCommunityFolder, CnfDisplayName(CnfRunner.Community));
    private async void DeleteCnfOriginalCache_Click(object sender, RoutedEventArgs e) => await DeleteCnfCacheAsync(CnfOriginalFolder, CnfDisplayName(CnfRunner.Original));
    private async void DeleteCnfAmdCache_Click(object sender, RoutedEventArgs e) => await DeleteCnfCacheAsync(CnfAmdFolder, CnfDisplayName(CnfRunner.Amd));

    private Task DeleteCnfCacheAsync(string folder, string name) => DeleteCacheAsync(Path.Combine(folder, "cache"), name);

    private static string DarnerCacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "darner", "cache");

    private async void DeleteDarnerCache_Click(object sender, RoutedEventArgs e) => await DeleteCacheAsync(DarnerCacheDir, "Darner");

    private async void DeleteVodkaCache_Click(object sender, RoutedEventArgs e) => await DeleteCacheAsync(VodkaCacheDir(), "Vodka");

    private async void DeletePipelineCache_Click(object sender, RoutedEventArgs e) =>
        await DeleteCacheAsync(RunnerService.PipelineCacheDir, "pipeline / shader");

    private async void DeleteRunner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: RunnerStorageItem item }) return;
        if (item.Profile is null)
        {
            await DeleteCnfFolderAsync(item);
            return;
        }
        var profile = item.Profile;
        try
        {
            var dir = RunnerService.SourceDir(profile);
            var release = RunnerService.ReleaseDir(profile);
            if (string.IsNullOrWhiteSpace(profile.Id) || profile.Id is "." or ".."
                || profile.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            if (!dir.Equals(item.Location, StringComparison.OrdinalIgnoreCase) && !release.Equals(item.Location, StringComparison.OrdinalIgnoreCase))
            { await RefreshStorageAsync(); return; }
            var removed = false;
            if (Directory.Exists(dir))
                removed |= await RemoveStorageFolderAsync(dir,
                    $"Delete {profile.Name}'s source and builds? Clearing the checkbox also removes saves, backups and mods.", offerKeep: true);
            if (Directory.Exists(release))
                removed |= await RemoveStorageFolderAsync(release,
                    $"Delete {profile.Name}'s installed release? Clearing the checkbox also removes saves, backups and mods.", offerKeep: true);
            if (!removed) return;
            _config.InstalledVersions.Remove(profile.Id);
            _configService.Save(_config);

            SyncCardInstallState(profile, installed: false);
            LoadLaunchOptionsEditor();

            await RefreshStorageAsync();
            await RefreshVersionAsync();
            await CheckAllRunnersHealthAsync();
        }
        catch (Exception ex)
        {
            LocBox.Show($"Failed to delete {profile.Name}: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteCnfFolderAsync(RunnerStorageItem item)
    {
        var folder = item.Location;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        var matches = new[] { CnfOriginalFolder, CnfCommunityFolder, CnfAmdFolder, CnfGimzzyFolder }
            .Count(path => AtOrUnder(path, folder) || AtOrUnder(folder, path));
        if (matches > 1)
        {
            LocBox.Show("Several runners use this folder. Check the folder shown under each runner's Play button before deleting it.",
                "Delete", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (matches == 0 || !CnfFilesPresentIn(folder)
            || !new[] { CnfOriginalFolder, CnfCommunityFolder, CnfAmdFolder, CnfGimzzyFolder }
                .Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            await RefreshStorageAsync();
            return;
        }
        try
        {
            var target = CnfRemovalTarget(folder, item.Name);
            if (target != null)
            {
                if (!StorageIdle() || !CanRemoveDirectory(folder) || !CanDeleteRunnerExe(target)
                    || !ConfirmRemoval(Localizer.T(@"Remove only bin\larp.exe? Other files in this custom folder are kept."), target)
                    || !StorageIdle() || !CanRemoveDirectory(folder)
                    || !CanDeleteRunnerExe(target) || target != CnfRemovalTarget(folder, item.Name)) return;
                File.Delete(target);
            }
            else if (!await RemoveStorageFolderAsync(folder,
                        $"Delete {item.Name}? Clearing the checkbox also deletes saves, settings and mods in this folder.", offerKeep: true)) return;
            ForgetCnfInstall(folder);
            _configService.Save(_config);
            await RefreshStorageAsync();
            RefreshCnfPaths();
            UpdateCnfState();
        }
        catch (Exception ex)
        {
            LocBox.Show($"Failed to delete {item.Name}: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void GithubPageButton_Click(object sender, RoutedEventArgs e) =>
        AmericasLauncher.Services.ExternalLink.Open("https://github.com/isaac-btw/AmericasLauncher");

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        AmericasLauncher.Services.ExternalLink.Open(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private async void PortRefresh_Click(object sender, RoutedEventArgs e) => await LoadPortStatusAsync();

    private async Task LoadPortStatusAsync()
    {
        PortRefreshButton.IsEnabled = false;
        PortUpdatedText.Text = "Loading...";
        try
        {
            var report = await _portStatus.FetchAsync();
            var leader = report.Leader;
            PortUpdatedText.Text = string.IsNullOrWhiteSpace(report.UpdatedAt) ? "Updated" : $"Updated: {report.UpdatedAt}";
            PortLeaderNameText.Text = leader?.Name ?? "-";
            PortOverallScoreText.Text = leader == null ? "--%" : leader.ScoreText;
            PortOverallProgressBar.Value = leader?.Score ?? 0;
            PortTop3Text.Text = $"Top 3 avg: {report.Top3Average:0.0}% · Reached: {leader?.Reached ?? "-"}";
            PortRaceList.ItemsSource = report.Race;
        }
        catch (Exception ex)
        {
            PortUpdatedText.Text = "Failed to load: " + ex.Message;
        }
        finally
        {
            PortRefreshButton.IsEnabled = true;
        }
    }

    private void PortReport_Click(object sender, RoutedEventArgs e) => OpenSite(PortStatusService.SiteUrl);

    private void PortRepo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string url } && url.Length > 0) OpenSite(url);
    }

    private static void OpenSite(string url)
    {
        try { AmericasLauncher.Services.ExternalLink.Open(url); }
        catch (Exception ex) { LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private int _launcherCheckGeneration;

    private void RememberLauncherCheck(LauncherUpdateResult? result)
    {
        if (!_config.LimitStartupChecks) return;
        var check = result is { HasRelease: true } && Version.TryParse(result.LatestVersion?.TrimStart('v', 'V'), out _)
            ? new LauncherCheck(DateTimeOffset.UtcNow, LauncherUpdateService.CurrentVersionString, result.IsUpdateAvailable)
            : null;
        if (_config.LastLauncherCheck == check) return;
        _config.LastLauncherCheck = check;
        _configService.Save(_config);
    }

    private async void CheckLauncherUpdate_Click(object sender, RoutedEventArgs e)
    {
        _launcherCheckGeneration++;
        CheckLauncherUpdateButton.IsEnabled = false;
        OpenReleaseButton.Visibility = Visibility.Collapsed;
        LauncherUpdateStatusText.Text = "Checking for updates...";
        LauncherUpdateStatusText.Foreground = ThemeBrushes.Get("Text.StatusNeutral");

        try
        {
            var res = await _launcherUpdates.CheckForUpdateAsync();
            RememberLauncherCheck(res);
            SetUpdateIndicator(res.IsUpdateAvailable);
            LauncherUpdateStatusText.Text = res.Message;
            LauncherUpdateStatusText.Foreground = res.IsUpdateAvailable
                ? ThemeBrushes.Get("Status.WarningVivid")
                : res.HasRelease ? ThemeBrushes.Get("Status.SuccessVivid") : ThemeBrushes.Get("Text.StatusNeutral");

            _latestReleaseUrl = res.ReleaseUrl;
            _latestUpdate = res.IsUpdateAvailable ? res : null;
            ShowAvailableRelease();
            OpenReleaseButton.Content = CanInstall(res) ? "Update Now" : "Open Release";
            OpenReleaseButton.Visibility = res.IsUpdateAvailable &&
                (!string.IsNullOrWhiteSpace(res.DownloadUrl) || !string.IsNullOrWhiteSpace(res.ReleaseUrl))
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            RememberLauncherCheck(null);
            LauncherUpdateStatusText.Text = "Could not check for updates: " + ex.Message;
            LauncherUpdateStatusText.Foreground = ThemeBrushes.Get("Status.Danger");
        }
        finally
        {
            CheckLauncherUpdateButton.IsEnabled = true;
        }
    }

    private async void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdate is { } update && CanInstall(update))
        {
            if (_launcherUpdating) return;
            _launcherUpdating = true;
            CheckLauncherUpdateButton.IsEnabled = false;
            OpenReleaseButton.IsEnabled = false;
            try
            {
                await _launcherUpdates.DownloadAndApplyUpdateAsync(
                    update,
                    msg => Dispatcher.Invoke(() => LauncherUpdateStatusText.Text = msg),
                    beforeInstall: () => WaitUntilLauncherIdleAsync(() => LauncherUpdateStatusText.Text = UpdateWaitingText));
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                LauncherUpdateService.LogProblem($"manual update to {update.LatestVersion} failed: " + ex);
                LauncherUpdateStatusText.Text = "Update failed: " + ex.Message;
                LauncherUpdateStatusText.Foreground = ThemeBrushes.Get("Status.Danger");
                CheckLauncherUpdateButton.IsEnabled = true;
                OpenReleaseButton.IsEnabled = true;
                EndLauncherUpdate();
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(_latestReleaseUrl))
            AmericasLauncher.Services.ExternalLink.Open(_latestReleaseUrl);
    }

    private static bool CanInstall(LauncherUpdateResult res) =>
        res.IsUpdateAvailable && !string.IsNullOrWhiteSpace(res.DownloadUrl) && LauncherUpdateService.CanSelfUpdate;

    private bool _launcherUpdating;
    private bool _updateLockedWindow;

    private int _runtimeDownloads;

    private void EndLauncherUpdate()
    {
        _launcherUpdating = false;
        if (!_updateLockedWindow) return;
        _updateLockedWindow = false;
        IsEnabled = true;
    }

    private const string UpdateWaitingText = "The update is ready. It installs when the running install or game has finished.";

    private bool LauncherBusy =>
        _runnerBusy || _launchCts != null
        || _nvidiaBusy || _nvidiaRunning
        || _cnfBusy || _cnfRunning
        || _reviBusy || _reviRunning
        || _mxBusy || _mxRunning || _menyooBusy || _vodkaMoving
        || _storageDeleting || _runtimeDownloads > 0
        || _foxBusy || _wsBusy || _mfgBusy || _autoSaveBusy;

    private Task WaitUntilLauncherIdleAsync(Action onWaiting) => Dispatcher.InvokeAsync(async () =>
    {
        var told = false;
        while (LauncherBusy || PortwatchHost.Content != null || !IsEnabled || OwnedWindows.Cast<Window>().Any(w => w.IsVisible))
        {
            if (!told)
            {
                told = true;
                onWaiting();
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        _updateLockedWindow = true;
        IsEnabled = false;
    }).Task.Unwrap();

    private async Task AutoCheckUpdateAsync()
    {
        if (_config.LimitStartupChecks && _config.LastLauncherCheck is { } check
            && check.CanReuse(DateTimeOffset.UtcNow, LauncherUpdateService.CurrentVersionString, _config.AutoUpdate))
        {
            SetUpdateIndicator(check.UpdateAvailable);
            return;
        }
        var generation = ++_launcherCheckGeneration;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            if (generation != _launcherCheckGeneration) return;
            try
            {
                var res = await _launcherUpdates.CheckForUpdateAsync();
                if (generation != _launcherCheckGeneration) return;
                RememberLauncherCheck(res);
                SetUpdateIndicator(res.IsUpdateAvailable);
                _latestReleaseUrl = res.ReleaseUrl;
                _latestUpdate = res.IsUpdateAvailable ? res : null;
                ShowAvailableRelease();
                if (_config.AutoUpdate && res.IsUpdateAvailable && LauncherUpdateService.CanSelfUpdate && !StartedToPlay)
                {
                    if (string.IsNullOrWhiteSpace(res.DownloadUrl))
                    {
                        LauncherUpdateStatusText.Text = $"Update {res.LatestVersion} found, but its download is not ready yet.";
                        LauncherUpdateService.LogProblem($"auto update: {res.LatestVersion} has no zip asset yet");
                        return;
                    }
                    if (_launcherUpdating) return;
                    _launcherUpdating = true;
                    AutoUpdateBannerText.Text = $"Updating to {res.LatestVersion}... the launcher restarts by itself.";
                    AutoUpdateBanner.Visibility = Visibility.Visible;
                    try
                    {
                        await _launcherUpdates.DownloadAndApplyUpdateAsync(res, msg => Dispatcher.Invoke(() =>
                        {
                            AutoUpdateBannerText.Text = $"Updating to {res.LatestVersion}: {msg}";
                            LauncherUpdateStatusText.Text = msg;
                        }), beforeInstall: () => WaitUntilLauncherIdleAsync(() =>
                        {
                            AutoUpdateBannerText.Text = $"Updating to {res.LatestVersion}: {UpdateWaitingText}";
                            LauncherUpdateStatusText.Text = UpdateWaitingText;
                        }));
                    }
                    catch
                    {
                        AutoUpdateBanner.Visibility = Visibility.Collapsed;
                        EndLauncherUpdate();
                        throw;
                    }
                    Application.Current.Shutdown();
                }
                return;
            }
            catch (Exception ex)
            {
                if (generation != _launcherCheckGeneration) return;
                RememberLauncherCheck(null);
                LauncherUpdateService.LogProblem($"startup update check failed (attempt {attempt}): " + ex.Message);
                if (attempt == 2) { LauncherUpdateStatusText.Text = "Auto Update failed: " + ex.Message; return; }
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    private void DownloadGameNav_Click(object sender, RoutedEventArgs e)
    {
        DownloadGameNavButton.IsChecked = false;
        try { AmericasLauncher.Services.ExternalLink.Open("https://gtahub.st/a/ddls"); }
        catch (Exception ex) { LocBox.Show(ex.Message, "Game", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Quit_Click(object sender, RoutedEventArgs e)
    {
        if (LocBox.Show("Quit Americas Launcher?", "Quit", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Application.Current.Shutdown();
    }

    private void Coffee_Click(object sender, RoutedEventArgs e)
    {
        try { AmericasLauncher.Services.ExternalLink.Open("https://buymeacoffee.com/americaslauncher"); }
        catch (Exception ex) { LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Discord_Click(object sender, RoutedEventArgs e)
    {
        try { AmericasLauncher.Services.ExternalLink.Open("https://discord.gg/NSMRVUbHmJ"); }
        catch (Exception ex) { LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Discussions_Click(object sender, RoutedEventArgs e)
    {
        try { AmericasLauncher.Services.ExternalLink.Open("https://github.com/isaac-btw/AmericasLauncher/discussions"); }
        catch (Exception ex) { LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private bool _languageInit;

    private void UiScale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || UiScaleSlider == null) return;
        var pct = Math.Round(e.NewValue / 5) * 5;
        _config.UiScale = pct;
        _configService.Save(_config);
        ApplyUiScale(pct);
    }

    private void ApplyUiScale(double pct)
    {
        if (UiScaleText != null) UiScaleText.Text = $"{pct:0}%";
        if (RootGrid != null) RootGrid.LayoutTransform = new System.Windows.Media.ScaleTransform(pct / 100, pct / 100);
    }

    private void ClampWindowToScreen()
    {
        var area = SystemParameters.WorkArea;
        if (Width > area.Width) Width = area.Width;
        if (Height > area.Height) Height = area.Height;
    }

    private void Language_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_languageInit || !IsLoaded || LanguageBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string language }) return;
        _config.Language = language;
        _configService.Save(_config);
        Localizer.SetLanguage(language);
        UpdateTitleSection(_titleNav);
        UpdatePlayTimeViews();
        if (!CnfSaveOpenButton.IsEnabled)
        {
            CnfSavePathBox.Text = Localizer.T("Not found yet. Start CNF once so its data\\TITLE_ID\\saves folder is created, then press Refresh.");
            CnfSavePathBox.FlowDirection = Localizer.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }

    private void LimitStartupChecks_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = LimitStartupChecksToggle.IsChecked == true;
        if (_config.LimitStartupChecks == enabled) return;
        _config.LimitStartupChecks = enabled;
        _config.LastLauncherCheck = null;
        _configService.Save(_config);
    }

    private void AutoUpdate_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = AutoUpdateToggle.IsChecked == true;
        AutoUpdateToggle.Content = enabled ? "Auto Update: ON" : "Auto Update: OFF";
        if (_config.AutoUpdate == enabled) return;
        _config.AutoUpdate = enabled;
        _configService.Save(_config);
    }

    private const FileAttributes ConfigBlockingAttributes = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
    private bool _configSaveWarned;

    private void ConfigSaveFailed(Exception error)
    {
        Log("[!!] Settings could not be saved: " + error.Message);
        if (_configSaveWarned) return;
        _configSaveWarned = true;
        Dispatcher.BeginInvoke(() => ShowConfigSaveProblem(error));
    }

    private void ShowConfigSaveProblem(Exception error)
    {
        var file = new FileInfo(Paths.ConfigFile);
        if (file.Exists && (file.Attributes & ConfigBlockingAttributes) != 0)
        {
            if (LocBox.Show(this,
                    $"Americas Launcher cannot save your settings because this file is marked read-only, hidden or system:\n\n{file.FullName}\n\nClear those flags and save again?",
                    "Settings not saved", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                file.Attributes &= ~ConfigBlockingAttributes;
                _configSaveWarned = false;
                _configService.Save(_config);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { error = ex; }
        }

        if (LocBox.Show(this,
                $"Americas Launcher cannot save your settings to:\n\n{Paths.ConfigFile}\n\n{error.Message}\n\nAnother program may be blocking the file: antivirus (Windows Security > Ransomware protection > Controlled folder access) or a sync tool. Allow AmericasLauncher.exe there, or make sure your account can edit that folder. Changes made now last until the launcher closes.\n\nOpen the folder?",
                "Settings not saved", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            OpenFolder(Paths.Root);
    }

    private void DiscordRpc_Changed(object sender, RoutedEventArgs e)
    {
        if (_config is null) return;
        var enabled = DiscordRpcToggle.IsChecked == true;
        DiscordRpcToggle.Content = enabled ? "Discord RPC · GTA VI: ON" : "Discord RPC · GTA VI: OFF";
        if (_config.DiscordRpcEnabled == enabled)
        {
            DiscordRpcService.SetEnabled(enabled);
            return;
        }
        _config.DiscordRpcEnabled = enabled;
        _configService.Save(_config);
        DiscordRpcService.SetEnabled(enabled);
    }

    private void ReviewBeforeBuild_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = ReviewBeforeBuildToggle.IsChecked == true;
        if (_config.ReviewBeforeBuild == enabled) return;
        _config.ReviewBeforeBuild = enabled;
        _configService.Save(_config);
        ApplyReviewBeforeBuild();
        _ = RefreshVersionAsync();
    }

    private void ShowPreLaunchTips_Changed(object sender, RoutedEventArgs e)
    {
        if (_config is null) return;
        var enabled = ShowPreLaunchTipsToggle.IsChecked == true;
        if (_config.ShowPreLaunchTips == enabled) return;
        _config.ShowPreLaunchTips = enabled;
        _configService.Save(_config);
        ApplyShowPreLaunchTips();
    }

    private void ApplyShowPreLaunchTips()
    {
        ShowPreLaunchTipsToggle.Content = _config.ShowPreLaunchTips ? "Show Pre-launch Tips: ON" : "Show Pre-launch Tips: OFF";
    }

    private void ApplyReviewBeforeBuild()
    {
        var review = _config.ReviewBeforeBuild;
        ReviewBeforeBuildToggle.Content = review ? "Review Before Build: ON" : "Review Before Build: OFF";
        ApplyActionButtons(Selected);
        UpdateRunnerLegendAndButtons(Selected);
    }

    private sealed record RunnerLink(string Name, string Description, string Url);

    private List<RunnerLink> BuildRunnerLinks()
    {
        var links = new List<RunnerLink>();
        foreach (var p in _profiles.Where(p => p.IsCustom))
        {
            var url = (p.GitUrl ?? "").Trim();
            links.Add(new RunnerLink(p.Name, url.Length == 0 ? "No GitHub URL set yet. Set it in Custom Runners above." : url, url));
        }
        foreach (var (name, url) in new[]
        {
            ("Darner", "https://git.gtahub.st/TrustNo1/Darner"),
            ("FoxHound", FoxHoundPage),
            ("ReVIctory", "https://github.com/ReTerryDavis/ReVIctory"),
            ("CNF", CnfPage),
            ("VIctory - SandBar", "https://github.com/SandBar-developer/VIctory-SandBar"),
        })
            links.Add(new RunnerLink(name, url, url));
        return links;
    }

    private void RunnersExpander_Expanded(object sender, RoutedEventArgs e) =>
        RunnersDirectoryList.ItemsSource = BuildRunnerLinks();

    private void OpenRunnerGithub_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: RunnerLink link }) return;
        var url = link.Url.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            LocBox.Show("No GitHub URL is set for this runner yet.", "Runners", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            url = url[..^4];
        try
        {
            AmericasLauncher.Services.ExternalLink.Open(url);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SyncCardInstallState(RunnerProfile profile, bool installed, bool updateAvailable = false, bool checkedUpstream = false)
    {
        var before = profile.HealthState;
        if (!installed)
            profile.HealthState = before == RunnerHealthState.Broken ? before : RunnerHealthState.NotInstalled;
        else if (updateAvailable) profile.HealthState = RunnerHealthState.UpdateAvailable;
        else if (checkedUpstream) profile.HealthState = RunnerHealthState.UpToDate;
        else if (before is not (RunnerHealthState.UpdateAvailable or RunnerHealthState.Broken))
            profile.HealthState = RunnerHealthState.Installed;

        if (profile.HealthState != before && Selected?.Id == profile.Id) UpdateRunnerLegendAndButtons(profile);
    }

    private async Task<bool> CanCheckRunnerUpdatesAsync()
    {
        if (_gitAvailability is null || _gitAvailability.IsCompleted)
            _gitAvailability = DependencyService.IsCommandAvailableAsync("git.exe");

        var available = await _gitAvailability;
        if (!available && !_reportedMissingGit)
            Log("[!] Git is unavailable. Install Git or add it to PATH, then reopen AmericasLauncher to check for runner updates.");

        _reportedMissingGit = !available;
        return available;
    }

    private async Task RefreshVersionAsync()
    {
        var ticket = ++_refreshCounter;
        UpdatePlayTimeViews();

        if (Selected is not { } profile)
        {
            VersionText.Text = "Emulator version: -";
            SetStatus("", ThemeBrushes.Get("Text.StatusNone"));
            return;
        }
        if (profile.IsPageRunner)
        {
            UpdatePageRunnerUi();
            return;
        }

        VersionText.Text = "";
        SetStatus("", ThemeBrushes.Get("Text.StatusNone"));
        if (profile.IsCustom) _ = LoadCustomReleasesAsync(profile);

        try
        {
            if (await RefreshReleaseVersionAsync(profile, ticket)) return;

            var gitAvailable = await CanCheckRunnerUpdatesAsync();
            if (ticket != _refreshCounter) return;
            if (profile.IsCustom && !IsMissingCustomUrl(profile))
            {
                var problem = await RunnerService.CustomSourceProblemAsync(profile);
                if (ticket != _refreshCounter) return;
                if (problem != null)
                {
                    VersionText.Text = "Check the Custom Runner URL and source folder";
                    SetStatus("Source unavailable", ThemeBrushes.Get("Status.WarningVivid"));
                    SyncCardInstallState(profile, installed: false);
                    Log("[!!] " + problem);
                    return;
                }
            }
            if (!gitAvailable)
            {
                SyncCardInstallState(profile, RunnerInstalled(profile));
                VersionText.Text = RunnerInstalled(profile)
                    ? "Emulator version: " + (BuiltVersion(profile) ?? "unknown")
                    : "Emulator version: not installed";
                SetStatus("Git is unavailable", ThemeBrushes.Get("Text.StatusIdle"));
                return;
            }

            if (!RunnerInstalled(profile))
            {
                var source = await _runners.GetSourceVersionAsync(profile);
                if (ticket != _refreshCounter) return;
                if (source != "")
                {
                    VersionText.Text = $"Source: {source} · not built yet";
                    SetStatus("Downloaded, not built", ThemeBrushes.Get("Status.WarningVivid"));
                }
                else
                {
                    VersionText.Text = "Emulator version: not installed";
                    SetStatus("Not installed", ThemeBrushes.Get("Text.StatusIdle"));
                }
                SyncCardInstallState(profile, installed: false);
                return;
            }

            var version = await _runners.GetInstalledVersionAsync(profile);
            if (ticket != _refreshCounter) return;
            var built = BuiltVersion(profile);
            var needsBuild = built != null && version != "" && !string.Equals(built, version, StringComparison.OrdinalIgnoreCase);
            VersionText.Text = needsBuild
                ? $"Source: {version} · built: {built}"
                : "Emulator version: " + (version == "" ? "unknown" : version);
            SetStatus("Checking for updates...", ThemeBrushes.Get("Text.StatusIdle"));

            var status = await _runners.CheckForUpdateAsync(profile);
            if (ticket != _refreshCounter) return;
            SyncCardInstallState(profile, installed: true,
                updateAvailable: status == UpdateStatus.UpdateAvailable || needsBuild,
                checkedUpstream: status is UpdateStatus.UpToDate or UpdateStatus.UpdateAvailable);

            switch (status)
            {
                case UpdateStatus.NotChecked when !needsBuild:
                    SetStatus(Localizer.T("Installed"), ThemeBrushes.Get("Text.StatusIdle"));
                    break;
                case UpdateStatus.NotChecked:
                case UpdateStatus.UpToDate when needsBuild:
                    SetStatus("Source newer than build", ThemeBrushes.Get("Status.WarningVivid"));
                    break;
                case UpdateStatus.UpToDate:
                    SetStatus("Up to date", ThemeBrushes.Get("Status.SuccessVivid"));
                    break;
                case UpdateStatus.UpdateAvailable:
                    SetStatus("New update available", ThemeBrushes.Get("Status.WarningVivid"));
                    break;
                default:
                    SetStatus("Could not check for updates", ThemeBrushes.Get("Text.StatusIdle"));
                    break;
            }
        }
        catch
        {
            if (ticket != _refreshCounter) return;
            SyncCardInstallState(profile, RunnerInstalled(profile));
            SetStatus("Could not check for updates", ThemeBrushes.Get("Text.StatusIdle"));
        }
    }

    private string? BuiltVersion(RunnerProfile profile) =>
        _config.InstalledVersions.TryGetValue(profile.Id, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    private bool IsMissingCustomUrl(RunnerProfile? profile) =>
        profile != null &&
        IsCustomId(profile.Id) &&
        string.IsNullOrWhiteSpace(CustomUrl(profile.Id));

    private void SetBusy(bool busy)
    {
        _runnerBusy = busy;
        ApplyRunnerButtons();
    }

    private void SyncGitCheckButton()
    {
        if (VodkaCheckButton != null)
            VodkaCheckButton.IsEnabled = !_checkingChannel && !Progress.IsIndeterminate && _launchCts == null;
        if (PageRunnerCheckButton != null && Selected is { IsPageRunner: false } p && !RunnerService.IsChannelRunner(p))
            PageRunnerCheckButton.IsEnabled = !Progress.IsIndeterminate && _launchCts == null;
        SyncCustomReleaseButton();
    }

    private void SetLaunchUi(bool active)
    {
        LaunchButton.Content = active ? "■  Stop Game" : "▶  Launch Game";
        if (active) _stopRequested = false;
        ApplyRunnerButtons();
    }

    private void ApplyRunnerButtons()
    {
        var profile = Selected;
        var idle = !_runnerBusy && _launchCts == null;
        RunnerBox.IsEnabled = idle;
        RuntimeButton.IsEnabled = idle;
        Progress.IsIndeterminate = !idle;
        if (profile is { IsPageRunner: true })
        {
            UpdatePageRunnerUi();
            return;
        }
        var canInstall = idle && profile != null && profile.HealthState != RunnerHealthState.Broken && !IsMissingCustomUrl(profile);
        UpdateSourceButton.IsEnabled = canInstall;
        InstallButton.IsEnabled = canInstall;
        LaunchButton.IsEnabled = LaunchButtonEnabled(profile);
        SyncGitCheckButton();
    }

    private bool LaunchButtonEnabled(RunnerProfile? profile)
    {
        if (_launchCts != null) return !_stopRequested;
        if (_runnerBusy || IsMissingCustomUrl(profile)) return false;
        return !RunnerService.IsChannelRunner(profile) || (profile != null && _runners.IsInstalled(profile));
    }

    private void EndLaunch(CancellationTokenSource cts)
    {
        if (!ReferenceEquals(_launchCts, cts)) return;
        _launchCts = null;
        if (_launchProfile?.Id is { } playKey && PlayTimeStop(playKey) is { } played) Log(played);
        _launchProfile = null;
        _stopRequested = false;
        _runningProcess = null;
        SetLogInputSender(null);
        cts.Dispose();
        SetLaunchUi(false);
        UpdateRunnerLegendAndButtons(Selected);
        DiscordRpcService.GameEnded();
        CommandLineGameEnded();
    }

    private string PlayTimeBuildName(RunnerProfile profile)
    {
        if (string.Equals(profile.Id, "nvidia", StringComparison.OrdinalIgnoreCase))
            return "Darner";
        if (profile.IsCustom
            && (!_config.CustomRunnerNames.TryGetValue(profile.Id, out var customName) || string.IsNullOrWhiteSpace(customName))
            && RepoNameFromUrl(profile.GitUrl) is { } repoName)
            return repoName;
        return string.IsNullOrWhiteSpace(profile.Name) ? profile.Id : profile.Name;
    }

    private static string? RepoNameFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        var path = Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ? uri.AbsolutePath : trimmed;
        path = path.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];
        var sep = path.LastIndexOfAny(['/', ':']);
        var name = sep >= 0 ? path[(sep + 1)..] : path;
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private void StopGame()
    {
        var cts = _launchCts;
        var profile = _launchProfile;
        if (cts == null) return;

        Log("Stopping...");
        _stopRequested = true;
        ApplyRunnerButtons();

        try { cts.Cancel(); } catch (ObjectDisposedException) { }

        try { _runningProcess?.Kill(entireProcessTree: true); }
        catch {   }

        if (profile != null)
        {
            var killed = RunnerService.KillRunnerProcesses(profile);
            if (killed > 0) Log($"Closed {killed} background {profile.Name} process(es).");
        }

        Log("Stopped.");
        EndLaunch(cts);
    }

    private int _healthRequest;

    private async Task CheckAllRunnersHealthAsync()
    {
        var request = ++_healthRequest;
        SyncPageRunnerStates();
        if (!await CanCheckRunnerUpdatesAsync()) return;

        var tasks = _launchProfiles.Where(p => !p.IsPageRunner).Select(async p =>
        {
            var url = p.GitUrl;
            var before = p.HealthState;
            var dir = RunnerService.SourceDir(p);
            var state = await _runners.CheckHealthAsync(p);
            if (state is RunnerHealthState.UpToDate or RunnerHealthState.Installed && !RunnerService.UsesRelease(p) && BuiltVersion(p) is { } built)
            {
                var source = await _runners.GetSourceVersionAsync(p);
                if (source != "" && !string.Equals(source, built, StringComparison.OrdinalIgnoreCase))
                    state = RunnerHealthState.UpdateAvailable;
            }
            Dispatcher.Invoke(() =>
            {
                if (p.GitUrl != url) return;
                if (request != _healthRequest || dir != RunnerService.SourceDir(p) || before != p.HealthState) return;
                if (state == RunnerHealthState.Installed && before == RunnerHealthState.UpdateAvailable) return;
                p.HealthState = state;
                if (Selected?.Id == p.Id)
                    UpdateRunnerLegendAndButtons(p);
            });
        });
        await Task.WhenAll(tasks);
    }

    private void UpdateRunnerLegendAndButtons(RunnerProfile? profile)
    {
        ApplyRunnerLegendAndButtons(profile);
        HideLinkedActions(profile);
        RefreshLocationBars();
    }

    private void ApplyRunnerLegendAndButtons(RunnerProfile? profile)
    {
        ApplyActionButtons(profile);
        if (profile == null)
        {
            RunnerColorLegendText.Text = "Please select a runner";
            ApplyRunnerButtons();
            UpdatePageRunnerUi();
            return;
        }
        if (profile.IsPageRunner)
        {
            UpdatePageRunnerUi();
            return;
        }

        var review = _config.ReviewBeforeBuild;
        var release = profile.IsCustom && RunnerService.UsesRelease(profile);
        var canRelease = CustomHasReleases(profile);
        RunnerColorLegendText.Text = profile.HealthState switch
        {
            RunnerHealthState.Installed => Localizer.T("Installed"),
            RunnerHealthState.UpToDate => "Green: Runner is installed and up to date.",
            RunnerHealthState.UpdateAvailable when release => "Yellow: A newer release is available (Update Release).",
            RunnerHealthState.NotInstalled when canRelease => review
                ? "Black: Not installed. Install Release, or Update Source then Build."
                : "Black: Not installed. Install Release, or Install / Update to build it.",
            RunnerHealthState.Broken => "Red: Runner repository was deleted or is no longer working.",
            RunnerHealthState.UpdateAvailable => review
                ? "Yellow: New source upstream (Update Source), or downloaded but not built yet (Build)."
                : "Yellow: Runner is installed, but an update is available.",
            _ => review ? "Black: Runner is not built yet." : "Black: Runner is not installed yet."
        };

        ApplyRunnerButtons();
        UpdatePageRunnerUi();
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Localizer.T("Select the game folder") };
        if (dlg.ShowDialog(this) != true) return;
        var exe = GamePaths.Problem(dlg.FolderName, _config.GameExe) == null ? _config.GameExe
            : GameFinder.ExeIn(dlg.FolderName) ?? _config.GameExe;
        SaveGamePaths(dlg.FolderName, exe);
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Localizer.T("Select the game exe (game_scarlett_master.exe)"),
            Filter = Localizer.T("Game executable (*.exe)") + "|*.exe"
        };
        if (Directory.Exists(_config.GameFolder)) dlg.InitialDirectory = _config.GameFolder;
        if (dlg.ShowDialog(this) == true) UseGameExecutable(dlg.FileName);
    }

    private void UseGameExecutable(string exe)
    {
        if (!GamePaths.GameExeExists(exe) || Path.GetDirectoryName(exe) is not { } parent)
        {
            SetStatus(GamePaths.ChooseGameExe, ThemeBrushes.Get("Status.Danger"));
            return;
        }
        if (GamePaths.Is32BitProgram(exe))
        {
            LocBox.Show(GamePaths.NotThe64BitGame, "AmericasLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var folder = _config.GameFolder;
        if (string.IsNullOrWhiteSpace(folder)) folder = parent;
        else if (!Directory.Exists(folder) || !GamePaths.InsideGameFolder(folder, exe))
        {
            var win = NewDialog("Change game folder", 560, 320);
            var change = new Button { Content = "Change game folder", Style = (Style)FindResource("PatriotBlueButton"), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), IsCancel = true, IsDefault = true };
            change.Click += (_, _) => win.DialogResult = true;
            cancel.Click += (_, _) => win.DialogResult = false;
            var details = new StackPanel();
            details.Children.Add(Txt("Use the folder containing this .exe as your new Game Folder?", 14, "Text.Heading"));
            foreach (var (label, path) in new[] { ("Game Folder", folder), ("Game Executable", exe) })
            {
                details.Children.Add(Txt(label, 13, "Text.Heading"));
                var value = Txt(path);
                value.FlowDirection = FlowDirection.LeftToRight;
                details.Children.Add(value);
            }
            win.Content = DialogLayout(new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, change, cancel);
            win.Loaded += (_, _) => cancel.Focus();
            if (win.ShowDialog() != true || !GamePaths.GameExeExists(exe)) return;
            folder = parent;
        }
        SaveGamePaths(folder, exe);
    }

    private void SaveGamePaths(string folder, string exe)
    {
        GameFolderBox.Text = _config.GameFolder = folder;
        GameExeBox.Text = _config.GameExe = exe;
        _configService.Save(_config);
        UpdateOneClickState();
        UpdateMissingPathsBanner();
    }

    private async void UpdateSource_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile || profile.IsPageRunner) return;
        if (RunnerService.IsChannelRunner(profile)) { VodkaSourceMenu.IsOpen = true; return; }
        SetBusy(true);
        try
        {
            var ok = await _runners.UpdateSourceAsync(profile, Log);
            _config.SelectedRunnerId = profile.Id;
            _configService.Save(_config);
            if (!ok) Log("Source update did not finish. Check the messages above.");

            await RefreshVersionAsync();
            await CheckAllRunnersHealthAsync();
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile) return;
        if (profile.IsPageRunner) { PageRunnerInstall(profile); return; }
        if (!RequireGamePaths()) return;
        if (RunnerService.LinkedExe(profile) != null) return;
        if (RunnerService.IsChannelRunner(profile))
        {
            if (!RunnerService.HasSource(profile))
            {
                Log($"Install {profile.Name}'s source first: pick 'Install Stable' in the 'Install Source' menu, then click 'Build'.");
                VodkaSourceMenu.IsOpen = true;
                return;
            }
            if (!VodkaBuildPending(profile) && _runners.IsInstalled(profile)) return;
        }
        SetBusy(true);
        try
        {
            var ok = _config.ReviewBeforeBuild || RunnerService.IsChannelRunner(profile)
                ? await _runners.BuildAsync(profile, _config, Log)
                : await _runners.InstallOrUpdateAsync(profile, _config, Log);
            _config.SelectedRunnerId = profile.Id;
            _configService.Save(_config);
            if (ok && RunnerService.IsChannelRunner(profile)) VodkaSource.MarkBuilt(RunnerService.SourceDir(profile));

            if (ok)
            {
                if (!profile.IsCustom) Log("Done. You can launch the game now.");
                if (!string.IsNullOrWhiteSpace(profile.Notes)) Log("NOTE: " + profile.Notes);
            }
            else
            {
                Log("Setup did not finish. Check the messages above.");
            }

            await RefreshVersionAsync();
            await CheckAllRunnersHealthAsync();
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            if (RunnerService.IsChannelRunner(profile)) UpdateRunnerLegendAndButtons(Selected);
            UpdateCnfCards();
        }
    }

    private bool ConfirmBeforeLaunch()
    {
        if (!_config.ShowPreLaunchTips || _argGameStarted) return true;

        var tips =
            "Before the game starts:\n\n" +
            "• The Pipeline option no longer exists. The game already collects its cache while you play. " +
            "By the second or third time you play, the pipelines are built.\n\n" +
            "• The Xbox Series S / X option does not work with some runners. If you get a black screen or a crash, " +
            "try the other Xbox Series version.\n\n" +
            "• Using each runner's recommended settings is advised. You can see the recommended settings and what " +
            "they do in Settings.";

        var dontShowAgain = new CheckBox
        {
            Content = Localizer.T("Don't show this again"),
            Foreground = Themed("Text.BodyMuted"),
            Margin = new Thickness(0, 6, 0, 0)
        };
        var launch = new Button
        {
            Content = Localizer.T("Launch"), Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(22, 8, 22, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0)
        };
        var cancel = new Button
        {
            Content = Localizer.T("Cancel"), Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 8, 18, 8), IsCancel = true
        };

        var win = NewDialog(Localizer.T("Before you launch"), 560, 420);
        var start = false;
        launch.Click += (_, _) => { start = true; win.Close(); };
        cancel.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[] { Txt(Localizer.T(tips)), dontShowAgain }, launch, cancel);
        win.ShowDialog();

        if (start && dontShowAgain.IsChecked == true)
        {
            _config.ShowPreLaunchTips = false;
            _configService.Save(_config);
            ShowPreLaunchTipsToggle.IsChecked = false;
            ApplyShowPreLaunchTips();
        }
        return start;
    }

    private async void Launch_Click(object sender, RoutedEventArgs e) => await LaunchSelectedAsync();

    private async Task LaunchSelectedAsync()
    {
        if (_launchCts != null)
        {
            StopGame();
            return;
        }
        if (_vodkaMoving) return;

        if (Selected is not { } profile) return;
        if (profile.IsPageRunner) { PageRunnerPrimary(profile); return; }
        FlushLaunchOptionsSave();

        if (profile.IsCustom && !RunnerService.UsesRelease(profile))
        {
            var problem = await RunnerService.CustomSourceProblemAsync(profile);
            if (Selected != profile || _launchCts != null || Progress.IsIndeterminate) return;
            if (problem != null) { Log("[!!] " + problem); return; }
        }
        if (!RunnerInstalled(profile))
        {
            if (RunnerService.IsChannelRunner(profile) && !RunnerService.HasSource(profile))
            {
                Log($"{profile.Name} is not installed yet. Pick 'Install Stable' in the 'Install Source' menu, then click 'Build'.");
                VodkaSourceMenu.IsOpen = true;
                return;
            }
            if (CustomHasReleases(profile))
            {
                Log(_config.ReviewBeforeBuild
                    ? "Click 'Install Release' first (a ready-made build from GitHub), or 'Update Source', then 'Build'."
                    : "Click 'Install Release' first (a ready-made build from GitHub), or 'Install / Update' to build it.");
                CustomRelease_Click(this, new RoutedEventArgs());
                return;
            }
            Log(RunnerService.IsChannelRunner(profile) ? $"{profile.Name}'s source is downloaded but not built. Click 'Build' first."
                : _config.ReviewBeforeBuild ? "Click 'Update Source', then 'Build' first." : "Click 'Install / Update' first.");
            return;
        }
        if (GamePathProblem() is { } pathProblem)
        {
            Log(pathProblem);
            ShowGameSettings();
            return;
        }

        var exe = Path.GetFullPath(_config.GameExe);

        if (IsVodka(profile) && !await EnsureVodkaD3D12Async(profile)) return;

        if (!ConfirmBeforeLaunch()) return;

        var cts = new CancellationTokenSource();
        HideRunProblem();
        _launchCts = cts;
        _launchProfile = profile;
        DiscordRpcService.GameStarted();
        PlayTimeStart(profile.Id, PlayTimeBuildName(profile));
        SetLaunchUi(true);

        try
        {
            if (string.Equals(profile.Id, "victory-bogdy", StringComparison.OrdinalIgnoreCase))
            {
                var sourceDir = RunnerService.RunDir(profile);
                var playScript = Path.Combine(sourceDir, "scripts", "PLAY_AMD.ps1");
                if (File.Exists(playScript))
                {
                    Log("=== Running scripts\\PLAY_AMD.ps1 ===");
                    var code = await ProcessRunner.RunAsync(
                        "pwsh.exe", BogdyBuild.PlayArguments(playScript, RunnerService.ExePath(profile), exe),
                        sourceDir, Log, cts.Token);
                    Log($"PLAY_AMD.ps1 exited with code {code}.");
                    ShowRunProblem(new RunDiagnosis(exe).Finish(code), Log);
                    EndLaunch(cts);
                    return;
                }
            }

            var options = WindowOptions(_launchStore.Get(profile.Id));
            var process = await _launcher.Launch(
                profile, _config.GameFolder, exe, Log,
                onExited: () =>
                {
                    try { Dispatcher.Invoke(() => EndLaunch(cts)); }
                    catch {   }
                },
                ct: cts.Token,
                options: options,
                consoleMode: ConsoleModeFor(profile),
                resolution: ResolutionFor(profile),
                gpu: SelectedGpu,
                useRecommended: _config.UseRecommended,
                onProblem: problem => ShowRunProblem(problem, Log));

            if (!ReferenceEquals(_launchCts, cts))
            {
                try { process.Kill(entireProcessTree: true); } catch {   }
                return;
            }

            _runningProcess = process;
            SetLogInputSender(text =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.StandardInput.WriteLine(text);
                        process.StandardInput.Flush();
                    }
                }
                catch {   }
            });
            Log("Started.");
        }
        catch (OperationCanceledException)
        {
            EndLaunch(cts);
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_launchCts, cts)) Log("ERROR: " + ex.Message);
            EndLaunch(cts);
        }
    }

    private Action<string>? _sendLogInput;

    private void SetLogInputSender(Action<string>? sender)
    {
        _sendLogInput = sender;
        Dispatcher.Invoke(() =>
        {
            if (sender != null)
                LogInputBox?.Focus();
        });
    }

    private void LogInputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            e.Handled = true;
            SendCurrentLogInput();
        }
    }

    private void LogInputSend_Click(object sender, RoutedEventArgs e) => SendCurrentLogInput();

    private void SendCurrentLogInput()
    {
        if (LogInputBox == null) return;
        var text = LogInputBox.Text;
        LogInputBox.Clear();
        Log($"> {text}");
        if (_sendLogInput != null) _sendLogInput(text);
        else Log("(Nothing is running that can receive this.)");
    }

    private void RunnerGithub_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile) return;
        var url = (profile.GitUrl ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            LocBox.Show("No GitHub URL is set for this runner yet.", "GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            url = url[..^4];
        try
        {
            AmericasLauncher.Services.ExternalLink.Open(url);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

}
