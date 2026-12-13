// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _rebuildingLaunchList;

    private void LaunchDetailPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LaunchSummary.MaxHeight = Math.Max(0, e.NewSize.Height - 116);
    }

    private readonly Dictionary<string, string> _defaultCustomNames = new(StringComparer.OrdinalIgnoreCase);

    private readonly RunnerProfile _addCustomItem = new() { Id = RunnerProfile.AddCustomItemId, Name = "Add Custom Runner" };

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void MigrateAddedCustomRunners()
    {
        var before = string.Join(",", _config.AddedCustomRunners);
        var added = _config.AddedCustomRunners.Where(IsCustomId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var migrateNames = added.Count == 0;
        foreach (var id in CustomIds)
        {
            if (added.Any(slot => SameId(slot, id))) continue;
            var named = migrateNames && _config.CustomRunnerNames.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n);
            if (!string.IsNullOrWhiteSpace(CustomUrl(id)) || named) added.Add(id);
        }
        _config.AddedCustomRunners = added;
        if (before != string.Join(",", added)) _configService.Save(_config);
    }

    private IEnumerable<RunnerProfile> LaunchRunnerCandidates()
    {
        foreach (var p in _profiles.Where(p => !p.IsCustom && !p.IsPageRunner && (!IsVodka(p) || _vodkaOnCnf)))
            yield return p;
        foreach (var p in PageRunners())
            yield return p;
        foreach (var id in _config.AddedCustomRunners)
            if (_profiles.FirstOrDefault(p => SameId(p.Id, id)) is { } custom)
                yield return custom;
    }

    private void RebuildLaunchList(string? select = null, bool selectFirst = false)
    {
        var wanted = selectFirst ? null : select ?? Selected?.Id ?? _config.SelectedRunnerId;
        _rebuildingLaunchList = true;
        try
        {
            var runners = LaunchRunnerCandidates().ToList();
            foreach (var r in runners) r.IsFavorite = _config.FavoriteRunnerIds.Contains(r.Id, StringComparer.OrdinalIgnoreCase);
            var ordered = runners.Where(r => r.IsFavorite).Concat(runners.Where(r => !r.IsFavorite)).ToList();

            _launchProfiles.Clear();
            _launchProfiles.AddRange(ordered);
            var items = new List<RunnerProfile>(ordered);
            if (_config.AddedCustomRunners.Count < CustomIds.Length) items.Add(_addCustomItem);

            ForgetSeenRunnerTags(items.OfType<RunnerProfile>());
            RunnerBox.ItemsSource = items;
            RunnerBox.SelectedItem = ordered.FirstOrDefault(p => SameId(p.Id, wanted)) ?? ordered.FirstOrDefault();
            UpdateCustomRunnerBlocks();
            SyncPageRunnerStates();
        }
        finally { _rebuildingLaunchList = false; }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Localizer.Apply(RunnerBox));
    }

    private async Task OnRunnerSelectionChangedAsync()
    {
        if (_rebuildingLaunchList) return;
        if (RunnerBox.SelectedItem is RunnerProfile { IsAddItem: true })
        {
            _rebuildingLaunchList = true;
            try { RunnerBox.SelectedItem = _launchProfiles.FirstOrDefault(p => SameId(p.Id, _config.SelectedRunnerId)) ?? _launchProfiles.FirstOrDefault(); }
            finally { _rebuildingLaunchList = false; }
            return;
        }
        if (Selected is { } profile)
        {
            _config.SelectedRunnerId = profile.Id;
            _configService.Save(_config);
        }
        UpdateRunnerLegendAndButtons(Selected);
        await RefreshVersionAsync();
    }


    private System.Windows.Controls.StackPanel CustomBlock(string id) => id.ToLowerInvariant() switch
    {
        "custom2" => CustomRunnerBlock2,
        "custom3" => CustomRunnerBlock3,
        _ => CustomRunnerBlock1
    };

    private string? _customPopupSlot;

    private void UpdateCustomRunnerBlocks(string? only = null)
    {
        only ??= _customPopupSlot;
        var first = true;
        foreach (var id in CustomIds)
        {
            var show = only != null ? SameId(id, only) : _config.AddedCustomRunners.Contains(id, StringComparer.OrdinalIgnoreCase);
            var block = CustomBlock(id);
            block.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) continue;
            block.Margin = new Thickness(0, first ? 0 : 16, 0, 0);
            first = false;
        }
        if (only == null) CustomRunnerCard.Visibility = _config.AddedCustomRunners.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddCustomRunner_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var free = CustomIds.FirstOrDefault(id => !_config.AddedCustomRunners.Contains(id, StringComparer.OrdinalIgnoreCase));
        if (free == null || _profiles.FirstOrDefault(p => SameId(p.Id, free)) is not { } profile) return;

        var previousId = Selected?.Id ?? _config.SelectedRunnerId;
        _config.AddedCustomRunners.Add(free);
        _configService.Save(_config);
        RebuildLaunchList(free);
        _ = OnRunnerSelectionChangedAsync();
        var kept = ShowRunnerSettingsPopup(profile, finishSetup: false, isNew: true);
        if (kept || !string.IsNullOrWhiteSpace(profile.GitUrl)) return;

        var (box, status) = CustomUi(free);
        if (box != null) box.Text = "";
        if (status != null) status.Text = "";
        _config.AddedCustomRunners.RemoveAll(x => SameId(x, free));
        _configService.Save(_config);
        RebuildLaunchList(previousId);
        _ = OnRunnerSelectionChangedAsync();
    }

    private void RemoveCustomRunner(RunnerProfile profile)
    {
        var id = profile.Id;
        SetCustomUrl(id, "");
        _config.InstalledVersions.Remove(id);
        profile.GitUrl = "";
        var (box, status) = CustomUi(id);
        if (box != null) box.Text = "";
        if (status != null) status.Text = "";

        _config.CustomRunnerNames.Remove(id);
        if (_defaultCustomNames.TryGetValue(id, out var defaultName)) profile.Name = defaultName;
        _config.AddedCustomRunners.RemoveAll(x => SameId(x, id));
        _config.FavoriteRunnerIds.RemoveAll(x => SameId(x, id));
        profile.IsFavorite = false;
        profile.HealthState = RunnerHealthState.NotInstalled;
        if (SameId(_config.OneClickRunnerId, id))
        {
            _config.OneClickRunnerId = "";
            _oneClickUpdateReady = false;
        }
        _configService.Save(_config);

        RebuildLaunchList(selectFirst: true);
        UpdateOneClickState();
        _ = OnRunnerSelectionChangedAsync();
    }


    private readonly RunnerProfile _foxHoundItem = new()
    {
        Id = "foxhound", Name = "FoxHound", Author = "  by readmet3xt-lab",
        Notes = "Runs standalone. Install downloads the FoxHound zip and unpacks it; Launch Game starts Foxhound.exe, which has its own settings window (press F1 in the game for its settings)."
    };
    private readonly RunnerProfile _reVIctoryItem = new()
    {
        Id = "revictory", Name = "ReVIctory", Author = "  by ReTerryDavis",
        Notes = "Install downloads victory.exe into your Game Folder (set in Settings). Launch Game starts it; Stop Game ends it."
    };

    private readonly RunnerProfile _miniXsItem = new()
    {
        Id = "minixs", Name = "MiniXS", Author = "  by Androtim", IsNew = true,
        Notes = "Runs MiniXS.exe from %LocalAppData%\\minixs. Install downloads a MiniXS release; Play starts the Game Executable from Settings in Series S or Series X mode. Runtime downloads the files it needs."
    };

    private static bool IsMiniXs(RunnerProfile? p) => SameId(p?.Id, "minixs");
    private static bool IsFoxHound(RunnerProfile? p) => SameId(p?.Id, "foxhound");
    private static bool IsReVIctory(RunnerProfile? p) => SameId(p?.Id, "revictory");

    private IEnumerable<RunnerProfile> PageRunners()
    {
        if (_profiles?.FirstOrDefault(IsNvidiaProfile) is { } darner)
        {
            darner.Author = "  by TrustNo1-Coder";
            yield return darner;
        }
        yield return _foxHoundItem;
        yield return _reVIctoryItem;
        yield return _miniXsItem;
    }

    private bool RunnerInstalled(RunnerProfile p) =>
        p.IsPageRunner ? PageRunnerInstalled(p) : _runners.IsInstalled(p);

    private bool PageRunnerInstalled(RunnerProfile p) =>
        IsNvidiaProfile(p) ? NvidiaInstalled : IsFoxHound(p) ? FoxHoundInstalled : IsMiniXs(p) ? MiniXsService.IsInstalled : ReVIctoryInstalled;

    private bool PageRunnerBusy(RunnerProfile p) =>
        IsNvidiaProfile(p) ? _nvidiaBusy : IsFoxHound(p) ? _foxBusy : IsMiniXs(p) ? (_mxBusy || _mxRunning) : _reviBusy;

    private bool PageRunnerRunning(RunnerProfile p) =>
        IsNvidiaProfile(p) ? _nvidiaRunning : IsMiniXs(p) ? false : !IsFoxHound(p) && _reviRunning;

    private (string Exe, string Tag) PageRunnerFiles(RunnerProfile p) =>
        IsNvidiaProfile(p) ? (NvidiaExe, _config.NvidiaTag)
        : IsFoxHound(p) ? (FoxHoundExe, _config.FoxHoundTag)
        : IsMiniXs(p) ? (MiniXsService.Exe, MiniXsService.LoadState().Tag ?? "")
        : (ReVIctoryExe, _config.ReVIctoryTag);

    private void SyncPageRunnerStates()
    {
        if (_config == null || _profiles == null) return;
        _ = RefreshMiniXsPageAsync();
        foreach (var p in PageRunners())
            p.HealthState = PageRunnerInstalled(p) ? RunnerHealthState.UpToDate : RunnerHealthState.NotInstalled;
        if (Selected is { IsPageRunner: true }) UpdatePageRunnerUi();
    }

    private void UpdatePageRunnerUi()
    {
        ApplyPageRunnerUi();
        if (_launchCts != null && LaunchButton != null)
        {
            LaunchButton.Content = "■  Stop Game";
            LaunchButton.IsEnabled = !_stopRequested;
        }
    }

    private void ApplyPageRunnerUi()
    {
        if (PageRunnerOpenButton == null) return;
        if (!IsMiniXs(Selected))
        {
            MiniXsInstallMenu.IsOpen = false;
            MiniXsCardRows.Visibility = Visibility.Collapsed;
            MiniXsNotesCard.Visibility = Visibility.Collapsed;
            MiniXsConsoleSwitch.Visibility = Visibility.Collapsed;
        }

        var review = _config.ReviewBeforeBuild;
        var fox = IsFoxHound(Selected);
        CustomReleaseButton.Visibility = Visibility.Collapsed;
        RunnerGearButton.Visibility = Selected != null ? Visibility.Visible : Visibility.Collapsed;
        RunnerGearButton.ToolTip = fox ? "Settings"
            : IsReVIctory(Selected) ? "More options"
            : Selected is { IsPageRunner: true } ? "Open its page: settings, updates and the log."
            : "Launch options for this runner";
        LaunchButton.ToolTip = fox && FoxHoundInstalled
            ? "Starts Foxhound.exe. Its settings (resolution, DLSS, folders ...) are in its own window." : null;
        LaunchButton.Style = (Style)FindResource("PatriotRedButton");
        if (Selected is not { IsPageRunner: true } page)
        {
            InstallButton.Visibility = Visibility.Visible;
            VersionText.Visibility = Visibility.Visible;
            if (_launchCts == null) LaunchButton.Content = "▶  Launch Game";
            if (RunnerService.IsChannelRunner(Selected))
            {
                PageRunnerOpenButton.Visibility = Visibility.Collapsed;
                PageRunnerCheckButton.Visibility = Visibility.Collapsed;
                PageRunnerReleasesButton.Visibility = Visibility.Collapsed;
                PageRunnerNoteText.Visibility = Visibility.Collapsed;
                RunnerGithubButton.Visibility = Visibility.Visible;
                VodkaCheckButton.Visibility = Visibility.Visible;
                SyncGitCheckButton();
                var built = Selected is { } current && _runners.IsInstalled(current);
                LaunchButton.IsEnabled = LaunchButtonEnabled(Selected);
                LaunchButton.Style = (Style)FindResource(built ? "PatriotRedButton" : "DockButton");
                PageRunnerEmptyState.Visibility = Visibility.Collapsed;
                PlacePageConsoles();
                SyncActionDock(LaunchActionDock);
                return;
            }
            VodkaCheckButton.Visibility = Visibility.Collapsed;
            UpdateSourceButton.Visibility = review ? Visibility.Visible : Visibility.Collapsed;
            InstallButton.Content = review ? "⚙  Build" : "Install / Update";
            InstallButton.Tag = review ? "\uE90F" : "\uE896";
            InstallButton.ToolTip = review ? "Build the source that is already downloaded. The source is not updated." : null;
            RunnerGithubButton.Visibility = Visibility.Visible;
            PageRunnerOpenButton.Visibility = Visibility.Collapsed;
            PageRunnerCheckButton.Visibility = Visibility.Visible;
            PageRunnerCheckButton.IsEnabled = !Progress.IsIndeterminate && _launchCts == null;
            PageRunnerReleasesButton.Visibility = Visibility.Collapsed;
            PageRunnerNoteText.Visibility = Visibility.Collapsed;
            System.Windows.Data.BindingOperations.ClearBinding(RunnerColorLegendText, TextBlock.TextProperty);
            PageRunnerEmptyState.Visibility = Visibility.Collapsed;
            ApplyCustomReleaseButton();
            PlacePageConsoles();
            SyncActionDock(LaunchActionDock);
            return;
        }

        var installed = PageRunnerInstalled(page);
        var busy = PageRunnerBusy(page);
        var running = PageRunnerRunning(page);
        var (exe, tag) = PageRunnerFiles(page);
        var idle = !busy && !running && _launchCts == null;
        var darner = IsNvidiaProfile(page);

        UpdateSourceButton.Visibility = Visibility.Collapsed;
        RunnerGithubButton.Visibility = Visibility.Collapsed;
        PageRunnerOpenButton.Visibility = darner || IsMiniXs(page) ? Visibility.Visible : Visibility.Collapsed;
        PageRunnerCheckButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        PageRunnerCheckButton.IsEnabled = idle;
        PageRunnerReleasesButton.Visibility = Visibility.Visible;
        PageRunnerNoteText.Visibility = Visibility.Collapsed;
        VodkaCheckButton.Visibility = Visibility.Collapsed;
        var stoppable = running && !IsFoxHound(page);
        LaunchButton.Content = stoppable ? "■  Stop Game" : installed ? "▶  Launch Game" : "Install";
        LaunchButton.IsEnabled = idle || stoppable;
        InstallButton.Content = darner ? "Install / Update" : "Install ▾";
        InstallButton.Tag = "\uE896";
        InstallButton.ToolTip = darner ? null
            : IsFoxHound(page) ? "Install last downloads the newest stable FoxHound. Install old lets you pick any release, experimental ones included."
            : "Install last downloads the newest victory.exe. Install old lets you pick any release.";
        InstallButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.IsEnabled = idle;

        if (darner)
        {
            RunnerColorLegendText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text))
            {
                Source = NvidiaStatusText,
                Converter = new FallbackText(Localizer.T(installed ? "Installed: {0}" : "Not installed yet. Click Install.").Replace("{0}", exe))
            });
        }
        else
        {
            RunnerColorLegendText.Text = IsFoxHound(page) ? FoxHoundStatus : ReVIctoryStatus;
        }
        var hasVersion = installed && !string.IsNullOrWhiteSpace(tag);
        VersionText.Text = hasVersion ? "Emulator version: " + tag : "";
        VersionText.Visibility = hasVersion ? Visibility.Visible : Visibility.Collapsed;
        PageRunnerEmptyText.Text = Localizer.T("Tip: once you are inside the game, press F1 to open the game's own settings menu (DLSS, frame generation, frame rate cap and more).");
        PlacePageConsoles();
        SyncActionDock(LaunchActionDock);
        if (IsMiniXs(page)) MiniXsApplyLaunchUi(installed, idle);
        else RuntimeButton.Visibility = Visibility.Collapsed;
        if (running) SetStatus("Running...", ThemeBrushes.Get("Accent.Light"));
        else if (busy) SetStatus("Working...", ThemeBrushes.Get("Accent.Light"));
        else if (installed) SetStatus("Installed", ThemeBrushes.Get("Status.SuccessVivid"));
        else SetStatus("Not installed", ThemeBrushes.Get("Text.StatusIdle"));
    }

    private void PageRunnerPrimary(RunnerProfile p)
    {
        if (!PageRunnerInstalled(p)) { PageRunnerInstall(p); return; }
        if (IsFoxHound(p)) { FoxHoundOpen_Click(this, new RoutedEventArgs()); return; }
        if (PageRunnerRunning(p))
        {
            if (IsNvidiaProfile(p)) NvidiaStop_Click(this, new RoutedEventArgs());
            else ReVIctoryStop_Click(this, new RoutedEventArgs());
            return;
        }
        if (IsNvidiaProfile(p)) NvidiaFramegen_Click(this, new RoutedEventArgs());
        else if (IsMiniXs(p)) MiniXsPlay_Click(this, new RoutedEventArgs());
        else ReVIctoryPlay_Click(this, new RoutedEventArgs());
    }

    private void PageRunnerInstall(RunnerProfile p)
    {
        if (!RequireGamePaths()) return;
        if (IsNvidiaProfile(p)) NvidiaNavButton.IsChecked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (IsNvidiaProfile(p)) { NvidiaInstall_Click(this, new RoutedEventArgs()); return; }
            if (!ReferenceEquals(Selected, p)) return;
            var menu = IsFoxHound(p) ? FoxHoundInstallMenu : IsMiniXs(p) ? MiniXsInstallMenu : ReVIctoryInstallMenu;
            menu.PlacementTarget = IsMiniXs(p) ? MiniXsInstallButton : InstallButton.IsVisible ? InstallButton : LaunchButton;
            menu.IsOpen = true;
        });
    }

    private void OpenPageRunnerSettings(RunnerProfile p)
    {
        if (IsNvidiaProfile(p)) { NvidiaNavButton.IsChecked = true; return; }
        if (IsFoxHound(p)) { FoxHoundSettings_Click(this, new RoutedEventArgs()); return; }
        RunnerBox.SelectedItem = p;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (IsReVIctory(Selected) && RunnerGearButton.IsVisible) ReVIctoryGearMenu.IsOpen = true;
        });
    }

    private sealed class FallbackText(string fallback) : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
            value is string s && s.Trim().Length > 0 ? s : fallback;
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => System.Windows.Data.Binding.DoNothing;
    }

    private void NvidiaGameSettings_Click(object sender, RoutedEventArgs e)
    {
        LoadNvidiaSettings();
        ShowSettingsDialog(NvSettingsExpander, "Darner", "Game Settings");
    }

    private void FoxHoundSettings_Click(object sender, RoutedEventArgs e)
    {
        LoadFoxSettings();
        ShowSettingsDialog(FoxSettingsExpander, "FoxHound", "Settings");
    }

    private void ShowSettingsDialog(Expander host, string runner, string title)
    {
        if (host.Content is not UIElement content) return;
        host.Content = null;
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 8, 0), Content = content
        };
        var heading = new TextBlock
        {
            Text = title, FontFamily = (System.Windows.Media.FontFamily)FindResource("Font.Display"),
            FontSize = (double)FindResource("Type.Subtitle"), FontWeight = FontWeights.SemiBold, Foreground = Themed("Text.Heading")
        };
        var subtitle = new TextBlock
        {
            Text = runner, FontSize = (double)FindResource("Type.Small"), Foreground = Themed("Text.Muted"), Margin = new Thickness(0, 2, 0, 16)
        };
        var close = new Button { Content = "Close", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsCancel = true };
        var win = NewDialog($"{runner}: {Localizer.T(title)}", 980, 800);
        win.MinWidth = 700;
        win.MinHeight = 460;
        var grid = new Grid { Margin = new Thickness(24, 20, 20, 20) };
        for (var i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        grid.Children.Add(heading);
        Grid.SetRow(subtitle, 1); grid.Children.Add(subtitle);
        Grid.SetRow(scroller, 2); grid.Children.Add(scroller);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        bar.Children.Add(close);
        Grid.SetRow(bar, 3); grid.Children.Add(bar);
        win.Content = grid;
        close.Click += (_, _) => win.Close();
        win.Closed += (_, _) => { scroller.Content = null; host.Content = content; };
        win.ShowDialog();
    }

    private static void SetPagePill(TextBlock pill, System.Windows.Shapes.Ellipse dot, System.Windows.Shapes.Ellipse lineDot,
                                    bool running, bool busy, bool installed)
    {
        var (text, key) = running ? ("Running...", "Accent.Light")
            : busy ? ("Working...", "Accent.Light")
            : installed ? ("Installed", "Status.SuccessVivid")
            : ("Not installed", "Text.StatusIdle");
        pill.Text = text;
        dot.Fill = lineDot.Fill = ThemeBrushes.Get(key);
    }

    private bool _checkingChannel;

    private async void VodkaCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile || !RunnerService.IsChannelRunner(profile)
            || _checkingChannel || Progress.IsIndeterminate || _launchCts != null) return;
        _checkingChannel = true;
        SyncGitCheckButton();
        try
        {
            var dir = RunnerService.SourceDir(profile);
            if (!RunnerService.HasSource(profile))
            {
                Log($"{profile.Name}: install the source before checking for updates.");
                return;
            }
            var state = VodkaSource.ReadState(dir);
            if (state.Channel != VodkaSource.Stable)
            {
                Log($"{profile.Name}: Check for updates looks at the Stable release only. The installed source is not Stable.");
                return;
            }
            var request = ++_refreshCounter;
            var status = await _runners.CheckForUpdateAsync(profile);
            if (request != _refreshCounter || Selected != profile || Progress.IsIndeterminate || _launchCts != null
                || dir != RunnerService.SourceDir(profile) || state != VodkaSource.ReadState(dir)) return;
            if (status is not (UpdateStatus.UpToDate or UpdateStatus.UpdateAvailable))
            {
                if (RunnerInstalled(profile)) SyncCardInstallState(profile, installed: true);
                SetStatus("Could not check for updates", ThemeBrushes.Get("Text.StatusIdle"));
                Log($"{profile.Name}: could not check for updates.");
                return;
            }
            var newer = status == UpdateStatus.UpdateAvailable;
            profile.HealthState = newer || VodkaBuildPending(profile) ? RunnerHealthState.UpdateAvailable
                : RunnerInstalled(profile) ? RunnerHealthState.UpToDate : RunnerHealthState.NotInstalled;
            if (newer) SetStatus("New update available", ThemeBrushes.Get("Status.WarningVivid"));
            else if (VodkaBuildPending(profile)) SetStatus("Source newer than build", ThemeBrushes.Get("Status.WarningVivid"));
            else SetStatus("Up to date", ThemeBrushes.Get("Status.SuccessVivid"));
            Log(newer ? $"{profile.Name}: a newer version is available. Use Update Source to update."
                : $"{profile.Name}: no update.");
            UpdateRunnerLegendAndButtons(profile);
            UpdateCnfCards();
        }
        catch (Exception ex) { Log("ERROR: " + ex.Message); }
        finally
        {
            _checkingChannel = false;
            SyncGitCheckButton();
        }
    }

    private static void SyncActionDock(Border dock)
    {
        var any = dock.Child is Panel panel && panel.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible);
        dock.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PageRunnerCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsPageRunner: false })
        {
            if (!Progress.IsIndeterminate && _launchCts == null)
                _ = Selected is { IsCustom: true } custom ? CheckCustomRunnerAsync(custom) : RefreshVersionAsync();
            return;
        }
        if (Selected is not { IsPageRunner: true } p) return;
        if (IsNvidiaProfile(p)) NvidiaCheck_Click(sender, e);
        else if (IsFoxHound(p)) FoxHoundCheck_Click(sender, e);
        else if (IsMiniXs(p)) MiniXsCheck_Click(sender, e);
        else ReVIctoryCheck_Click(sender, e);
    }

    private void PageRunnerReleases_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { IsPageRunner: true } p) return;
        if (IsFoxHound(p)) { FoxHoundReleases_Click(sender, e); return; }
        if (!IsNvidiaProfile(p)) { ReVIctoryReleases_Click(sender, e); return; }
        NvidiaReleases_Click(sender, e);
    }

    private void NvidiaReleases_Click(object sender, RoutedEventArgs e)
    {
        try { AmericasLauncher.Services.ExternalLink.Open($"{NvidiaSite}/{NvidiaRepo}/releases"); } catch { }
    }


    private Border? _nvidiaConsoleHome;

    private void PlacePageConsoles()
    {
        if (PageRunnerConsoleHost == null || NvidiaConsole == null || ReVIctoryConsoleHost == null) return;
        _nvidiaConsoleHome ??= NvidiaConsole.Parent as Border;
        if (_nvidiaConsoleHome == null) return;

        var page = Selected is { IsPageRunner: true } sp ? sp : null;
        var darnerOnLaunch = LaunchView.Visibility == Visibility.Visible && page != null && IsNvidiaProfile(page);
        var moved = ReferenceEquals(NvidiaConsole.Parent, PageRunnerConsoleHost);
        if (darnerOnLaunch && !moved)
        {
            _nvidiaConsoleHome.Child = null;
            PageRunnerConsoleHost.Child = NvidiaConsole;
        }
        else if (!darnerOnLaunch && moved)
        {
            PageRunnerConsoleHost.Child = null;
            _nvidiaConsoleHome.Child = NvidiaConsole;
        }

        PageRunnerConsoleHost.Visibility = darnerOnLaunch ? Visibility.Visible : Visibility.Collapsed;
        ReVIctoryConsoleHost.Visibility = IsReVIctory(page) ? Visibility.Visible : Visibility.Collapsed;
        PageRunnerEmptyState.Visibility = IsFoxHound(page) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PageRunnerOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p) return;
        if (IsNvidiaProfile(p)) NvidiaNavButton.IsChecked = true;
    }


    private void ToggleFavorite_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button { Tag: RunnerProfile profile }) return;

        var nowFavorite = !_config.FavoriteRunnerIds.Contains(profile.Id, StringComparer.OrdinalIgnoreCase);
        _config.FavoriteRunnerIds.RemoveAll(x => SameId(x, profile.Id));
        if (nowFavorite) _config.FavoriteRunnerIds.Add(profile.Id);
        _configService.Save(_config);

        RebuildLaunchList();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (RunnerBox.ItemContainerGenerator.ContainerFromItem(profile) is not DependencyObject container) return;
            if (FindByName<System.Windows.Controls.Button>(container, "StarButton") is not { } star) return;
            star.Focus();
            if (nowFavorite) PopStar(star);
        });
    }

    private void RunnerBox_CardClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1) return;
        Dispatcher.BeginInvoke(RunnerOpened, System.Windows.Threading.DispatcherPriority.Background);
        for (var d = e.OriginalSource as DependencyObject; d != null && d != RunnerBox;
             d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;
            if (d is System.Windows.Controls.ListBoxItem { DataContext: RunnerProfile { IsAddItem: false } profile })
            {
                var shown = profile == Selected;
                Dispatcher.BeginInvoke(() =>
                {
                    if (Selected == profile && (shown || profile.IsPageRunner)) ClickCheckForUpdates();
                }, System.Windows.Threading.DispatcherPriority.Background);
                return;
            }
        }
    }

    private void ClickCheckForUpdates()
    {
        if (Selected is not { } p) return;
        if (p.IsPageRunner)
        {
            if (!PageRunnerBusy(p)) PageRunnerCheck_Click(this, new RoutedEventArgs());
            return;
        }
        var button = RunnerService.IsChannelRunner(p) ? VodkaCheckButton : PageRunnerCheckButton;
        if (button is { IsEnabled: true, Visibility: Visibility.Visible })
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private string? _revealedRunnerId;

    private static void RevealBannerText(FrameworkElement text)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform(0, 10);
        text.RenderTransform = shift;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(220);
        text.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, time) { EasingFunction = ease });
    }

    private static void PopStar(FrameworkElement star)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var scale = new ScaleTransform(1, 1);
        star.RenderTransformOrigin = new Point(0.5, 0.5);
        star.RenderTransform = scale;
        var pop = new DoubleAnimationUsingKeyFrames();
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && fe.Name == name) return fe;
            if (FindByName<T>(child, name) is { } found) return found;
        }
        return null;
    }
}
