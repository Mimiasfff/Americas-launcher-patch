// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{

    private void ApplyCustomRunnerNames()
    {
        foreach (var p in _profiles.Where(p => p.IsCustom))
            if (_config.CustomRunnerNames.TryGetValue(p.Id, out var name) && !string.IsNullOrWhiteSpace(name))
                p.Name = name;
    }

    private void RenameRunner_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { Tag: RunnerProfile profile } || !profile.IsCustom) return;
        var name = AskText("Rename runner", "Name for this Custom Runner:", profile.Name);
        if (name != null) SetCustomRunnerName(profile, name);
    }

    private void SetCustomRunnerName(RunnerProfile profile, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        if (name.Length > 40) name = name[..40];
        if (name == profile.Name) return;
        profile.Name = name;
        _config.CustomRunnerNames[profile.Id] = name;
        _configService.Save(_config);
        UpdateOneClickState();
    }

    private string? AskText(string title, string label, string initial)
    {
        var box = new TextBox
        {
            Text = initial, Background = Themed("Surface.Field"), Foreground = Themed("Text.Heading"), CaretBrush = Themed("Text.Heading"),
            BorderBrush = Themed("Border.Card"), Padding = new Thickness(10, 8, 10, 8), FontSize = 13, MaxLength = 40
        };
        string? result = null;
        var win = NewDialog(title, 420, 190);
        var ok = new Button { Content = "OK", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        cancel.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[] { Txt(label), box }, ok, cancel);
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return result;
    }

    private static Brush Themed(string key) => ThemeBrushes.Get(key);

    private static TextBlock Txt(string text, double size = 13, string color = "Text.BodyMuted") => new()
    {
        Text = text, FontSize = size, Foreground = Themed(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
    };

    private Window NewDialog(string title, double width, double height)
    {
        var win = new Window
        {
            Title = title, Owner = this, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Themed("Surface.Dialog"), Foreground = Themed("Text.Heading"), ShowInTaskbar = false, ResizeMode = ResizeMode.CanResize
        };
        win.Loaded += (_, _) => Localizer.Apply(win);
        return win;
    }

    private static UIElement DialogLayout(IEnumerable<UIElement> body, params Button[] buttons)
    {
        var stack = new StackPanel();
        foreach (var e in body) stack.Children.Add(e);
        return DialogLayout(stack, buttons);
    }

    private static UIElement DialogLayout(UIElement body, params Button[] buttons)
    {
        var grid = new Grid { Margin = new Thickness(20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(body);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var b in buttons) bar.Children.Add(b);
        Grid.SetRow(bar, 1);
        grid.Children.Add(bar);
        return grid;
    }


    private static CnfRunner? QuickCnfRunner(string id) => id switch
    {
        "cnf:original" => CnfRunner.Original,
        "cnf:community" => CnfRunner.Community,
        "cnf:amd" => CnfRunner.Amd,
        _ => null
    };

    private static string QuickCnfId(CnfRunner r) => r switch
    {
        CnfRunner.Community => "cnf:community",
        CnfRunner.Amd => "cnf:amd",
        _ => "cnf:original"
    };

    private static string QuickCnfName(CnfRunner r) => CnfDisplayName(r);

    private CnfRunner? OneClickCnf => QuickCnfRunner(_config.OneClickRunnerId);

    private bool GameSetupDone => GamePathProblem() == null;

    private void UpdateGameSetupIndicators()
    {
        if (SettingsNavLabel == null || GameSetupCard == null) return;
        if (GameSetupDone)
        {
            SettingsNavLabel.ClearValue(TextBlock.ForegroundProperty);
            GameSetupCard.BorderBrush = Themed("Border.Card");
            GameSetupCard.BorderThickness = new Thickness(1);
        }
        else
        {
            SettingsNavLabel.Foreground = Themed("Status.DangerStrong");
            GameSetupCard.BorderBrush = Themed("Status.DangerStrong");
            GameSetupCard.BorderThickness = new Thickness(2);
        }
    }

    private (string File, DateTime Modified, long Length) _splashFile;
    private System.Windows.Media.Imaging.BitmapImage? _splashImage;
    private ImageSource? _bannerArt;
    private bool _bannerArtApplied;

    private System.Windows.Media.Imaging.BitmapImage? LoadGameSplash(out bool found)
    {
        found = false;
        if (string.IsNullOrWhiteSpace(_config.GameFolder) || !Path.IsPathFullyQualified(_config.GameFolder))
            return _splashImage = null;
        foreach (var name in new[] { "xbs_splash.png", @"game\xbs_splash.png" })
        {
            try
            {
                var file = new FileInfo(Path.Combine(_config.GameFolder, name));
                if (!file.Exists) continue;
                found = true;
                var stamp = (file.FullName, file.LastWriteTimeUtc, file.Length);
                if (_splashImage != null && stamp == _splashFile) return _splashImage;

                using var stream = file.OpenRead();
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                _splashFile = stamp;
                return _splashImage = bmp;
            }
            catch (Exception) {   }
        }
        return _splashImage = null;
    }

    internal static System.Windows.Media.Imaging.BitmapImage? LoadCoverArt() => CoverArt.Value;

    private static readonly Lazy<System.Windows.Media.Imaging.BitmapImage?> CoverArt = new(ReadCoverArt);

    private static System.Windows.Media.Imaging.BitmapImage? ReadCoverArt()
    {
        var assembly = typeof(MainWindow).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.StartsWith("covers/cover.", StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;
        try
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }
    }

    private void UpdateBannerArt(ImageSource? art)
    {
        if (LaunchBannerArt == null || CnfBannerArt == null) return;
        if (_bannerArtApplied && ReferenceEquals(art, _bannerArt)) return;
        _bannerArtApplied = true;
        _bannerArt = art;

        if (LoadCoverArt() is { } cover)
        {
            ApplyKeyArt(cover);
            return;
        }
        if (art == null)
        {
            LaunchBannerArt.ImageSource = CnfBannerArt.ImageSource = NvidiaBannerArt.ImageSource = null;
            LaunchBanner.SetResourceReference(BackgroundProperty, "Surface.Card");
            CnfBanner.SetResourceReference(BackgroundProperty, "Surface.Card");
            NvidiaBanner.SetResourceReference(BackgroundProperty, "Surface.Card");
            return;
        }
        LaunchBanner.Background = LaunchBannerArt;
        CnfBanner.Background = CnfBannerArt;
        PinBannerArt(LaunchBanner, LaunchBannerArt, art, 1400, 0.5, -40, 160);
        PinBannerArt(CnfBanner, CnfBannerArt, art, 1400, 0.5, -40, 160);
        NvidiaBanner.Background = NvidiaBannerArt;
        PinBannerArt(NvidiaBanner, NvidiaBannerArt, art, 1400, 0.5, -40);
    }

    private static void PinBannerArt(FrameworkElement host, System.Windows.Media.ImageBrush brush,
                                     System.Windows.Media.ImageSource src, double baseWidth, double anchorY, double shiftY, double shiftX = 0,
                                     Rect? crop = null)
    {
        var box = crop ?? new Rect(0, 0, 1, 1);
        brush.ImageSource = src;
        brush.Viewbox = box;
        brush.Stretch = System.Windows.Media.Stretch.Fill;
        brush.ViewportUnits = System.Windows.Media.BrushMappingMode.Absolute;
        var ratio = src.Width > 0 ? (src.Height * box.Height) / (src.Width * box.Width) : 9.0 / 16;
        void Place()
        {
            var w = host.ActualWidth; var h = host.ActualHeight;
            if (w <= 0 || h <= 0) return;
            const double bleed = 24;
            var width = Math.Max(Math.Max(baseWidth, w + 2 * Math.Abs(shiftX) + 2 * bleed), (h + 2 * bleed) / ratio);
            var height = width * ratio;
            brush.Viewport = new Rect((w - width) / 2 + shiftX, (h - height) * anchorY + shiftY, width, height);
        }
        if (host.Tag is not Dictionary<System.Windows.Media.ImageBrush, Action> placements)
        {
            placements = new Dictionary<System.Windows.Media.ImageBrush, Action>();
            host.Tag = placements;
            host.SizeChanged += (_, _) => { foreach (var place in placements.Values) place(); };
        }
        placements[brush] = Place;
        Place();
    }

    private void UpdateQuickPlayImage()
    {
        var setupDone = OneClickProfile != null || OneClickCnf != null;
        var cover = LoadCoverArt();
        bool found = false;
        var bmp = cover == null || (GameSetupDone && setupDone) ? LoadGameSplash(out found) : null;
        UpdateBannerArt(cover ?? bmp);
        if (QuickPlayImage == null) return;
        string hint;
        if (!GameSetupDone)
            hint = "Choose the Game Folder and the Game Executable in Settings. The game picture will show here once Quick Play is set up.";
        else if (!setupDone)
            hint = "The game picture will show here after the Quick Play setup.";
        else if (bmp != null)
        {
            QuickPlayImage.Fill = new System.Windows.Media.ImageBrush(bmp);
            QuickPlayImage.SizeChanged -= QuickPlayImage_SizeChanged;
            QuickPlayImage.SizeChanged += QuickPlayImage_SizeChanged;
            ApplyQuickPlayCrop();
            QuickPlayImage.Visibility = Visibility.Visible;
            QuickPlayImageHint.Visibility = Visibility.Collapsed;
            return;
        }
        else hint = found ? "xbs_splash.png could not be read." : "xbs_splash.png was not found in the Game Folder.";
        QuickPlayImage.SizeChanged -= QuickPlayImage_SizeChanged;
        QuickPlayImage.Fill = QuickPlayDefaultArt.Value;
        QuickPlayImage.Visibility = Visibility.Visible;
        QuickPlayImageHint.Text = hint;
        QuickPlayImageHint.Visibility = Visibility.Visible;
    }

    private static readonly Lazy<System.Windows.Media.ImageBrush> QuickPlayDefaultArt = new(() =>
        new System.Windows.Media.ImageBrush(new System.Windows.Media.Imaging.BitmapImage(
            new Uri("pack://application:,,,/AmericasLauncher;component/assets/background.jpg")))
        { Stretch = System.Windows.Media.Stretch.UniformToFill });

    private bool _oneClickUpdateReady;

    private RunnerProfile? OneClickProfile =>
        string.IsNullOrEmpty(_config.OneClickRunnerId) ? null : _profiles.FirstOrDefault(p => p.Id == _config.OneClickRunnerId);

    private void UpdateOneClickState()
    {
        if (OneClickInfoText == null) return;
        var p = OneClickProfile;
        var cnf = OneClickCnf;
        var has = p != null || cnf != null;
        var nvidia = p != null && IsNvidiaProfile(p);
        if (QuickPlayRunnerName != null)
            QuickPlayRunnerName.Text = !has ? "" : cnf is { } rc ? QuickCnfName(rc) : p!.Name;
        OneClickInfoText.Text = has
            ? cnf is { } c
                ? $"Runner: {QuickCnfName(c)}. Check Update, then Play Series S or Series X."
                : $"Runner: {p!.Name}. Check Update, Build, then Play."
            : "Set up once: pick a runner and its settings. After that it is just Check Update, Build and Play.";
        OneClickSetupButton.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        OneClickCheckButton.Visibility = OneClickPlayButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        OneClickBuildButton.Visibility = has && cnf == null ? Visibility.Visible : Visibility.Collapsed;
        OneClickCheckButton.Content = _oneClickUpdateReady ? "Update" : "Check Update";
        OneClickBuildButton.IsEnabled = has && !nvidia;
        OneClickBuildButton.ToolTip = nvidia ? "Darner has nothing to build: Update downloads darner.exe." : null;
        OneClickChangeButton.IsEnabled = p != null;
        OneClickDeleteButton.IsEnabled = has;
        if (!has) OneClickStatusText.Text = "";
        UpdateQuickPlayImage();
        UpdateGameSetupIndicators();
    }

    private void OneClickGear_Click(object sender, RoutedEventArgs e) => OneClickMenu.IsOpen = !OneClickMenu.IsOpen;

    private void OneClickDelete_Click(object sender, RoutedEventArgs e)
    {
        OneClickMenu.IsOpen = false;
        if (OneClickProfile == null && OneClickCnf == null) return;
        if (LocBox.Show("Delete the Quick Play setup? Installed runners and their settings are kept.", "Delete Setup",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _config.OneClickRunnerId = "";
        _configService.Save(_config);
        _oneClickUpdateReady = false;
        UpdateOneClickState();
    }

    private void OneClickChange_Click(object sender, RoutedEventArgs e)
    {
        OneClickMenu.IsOpen = false;
        if (OneClickProfile is { } p) ShowRunnerSettingsPopup(p, finishSetup: false);
    }

    private void OneClickNewSetup_Click(object sender, RoutedEventArgs e)
    {
        OneClickMenu.IsOpen = false;
        if (OneClickProfile != null || OneClickCnf != null)
        {
            if (LocBox.Show("Start a new setup? It replaces the current one.", "New Setup", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
        }

        var items = new List<object> { new CnfListItem() };
        items.AddRange(_profiles.Where(p => !p.IsCustom));
        var list = new ListBox
        {
            ItemsSource = items, DisplayMemberPath = "Name", Background = Themed("Surface.Field"), Foreground = Themed("Text.Heading"),
            BorderBrush = Themed("Border.Card"), FontSize = 13, Height = 260, SelectedIndex = 0
        };
        object? picked = null;
        var win = NewDialog("New Setup", 460, 440);
        var next = new Button { Content = "Next", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        next.Click += (_, _) => { picked = list.SelectedItem; if (picked != null) win.Close(); };
        cancel.Click += (_, _) => win.Close();
        list.MouseDoubleClick += (_, _) => { picked = list.SelectedItem; if (picked != null) win.Close(); };
        win.Content = DialogLayout(new UIElement[] { Txt("1. Choose the runner for Quick Play:", 14, "Text.Heading"), list }, next, cancel);
        win.ShowDialog();
        if (picked is CnfListItem) { PickCnfQuickRunner(); return; }
        if (picked is RunnerProfile profile) ShowRunnerSettingsPopup(profile, finishSetup: true);
    }

    public sealed record CnfListItem
    {
        public string Name => "CNF (Larp)";
    }

    private void PickCnfQuickRunner()
    {
        CnfRunner? chosen = null;
        var win = NewDialog("CNF setup", 460, 300);
        Button Choice(string text, CnfRunner r)
        {
            var b = new Button { Content = text, Style = (Style)FindResource("PatriotBlueButton"), Height = 28, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 0, 0, 8), FontSize = 14 };
            b.Click += (_, _) => { chosen = r; win.Close(); };
            return b;
        }
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        cancel.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[]
        {
            Txt("Which CNF version should Quick Play use?", 14, "Text.Heading"),
            Choice(CnfDisplayName(CnfRunner.Original), CnfRunner.Original),
            Choice(CnfDisplayName(CnfRunner.Community), CnfRunner.Community),
            Choice(CnfDisplayName(CnfRunner.Amd), CnfRunner.Amd),
        }, cancel);
        win.ShowDialog();
        if (chosen is { } r) StartCnfQuickSetup(r);
    }

    private CnfRunner? _quickSetupCnf;

    private void StartCnfQuickSetup(CnfRunner r)
    {
        if (GamePathProblem() is { } problem)
        {
            LocBox.Show(problem, "Quick Play", MessageBoxButton.OK, MessageBoxImage.Information);
            ShowGameSettings();
            return;
        }
        if (!OpenCnfSection(r)) return;
        if (CnfFilesPresent && !CnfConfigureIsPending(r))
        {
            FinishQuickSetupCnf(r);
            return;
        }
        if (_cnfBusy || _cnfRunning)
        {
            LocBox.Show("Wait until CNF has finished.", "Quick Play", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _quickSetupCnf = r;
        if (CnfFilesPresent) ConfigureQuickSetupCnf();
        else CnfInstallLast_Click(this, new RoutedEventArgs());
    }

    private async void ConfigureQuickSetupCnf()
    {
        try
        {
            QuickSetupCnfConfiguring();
            EndQuickSetupCnf(await CnfConfigureAsync());
        }
        catch (Exception ex)
        {
            _quickSetupCnf = null;
            CnfLog("ERROR: " + ex.Message);
        }
    }

    private void EndQuickSetupCnf(bool configured)
    {
        if (_quickSetupCnf is not { } quick) return;
        if (configured) FinishQuickSetupCnf(quick);
        else FailQuickSetupCnf();
    }

    private void FailQuickSetupCnf()
    {
        _quickSetupCnf = null;
        LocBox.Show("The setup was not completed: configure did not finish. Check the log, then choose this CNF version in Quick Play again to run configure again.",
            "Quick Play", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void QuickSetupCnfConfiguring()
    {
        if (_quickSetupCnf != CnfRunner.Original) return;
        Dispatcher.BeginInvoke(new Action(() =>
            LocBox.Show("Please select the required information from the log.", "Quick Play", MessageBoxButton.OK, MessageBoxImage.Information)));
    }

    private void FinishQuickSetupCnf(CnfRunner r)
    {
        _quickSetupCnf = null;
        _config.OneClickRunnerId = QuickCnfId(r);
        _configService.Save(_config);
        _oneClickUpdateReady = false;
        UpdateOneClickState();
        LocBox.Show("Setup completed.", "Quick Play", MessageBoxButton.OK, MessageBoxImage.Information);
        HomeNavButton.IsChecked = true;
    }

    private bool ShowRunnerSettingsPopup(RunnerProfile profile, bool finishSetup, bool isNew = false)
    {
        Expander host;
        string title;
        if (IsNvidiaProfile(profile))
        {
            host = NvSettingsExpander;
            title = "Darner: DLSS settings";
            LoadNvidiaSettings();
        }
        else if (profile.IsCustom)
        {
            host = CustomRunnersExpander;
            title = isNew ? "New Custom Runner" : $"{profile.Name}: settings";
        }
        else
        {
            host = RunnerSettingsExpander;
            title = $"{profile.Name}: Recommended settings & Launch options";
            _launchOptionsTarget = profile;
            LoadLaunchOptionsEditor();
        }

        if (host.Content is not UIElement content) return false;
        host.Content = null;
        if (profile.IsCustom) { _customPopupSlot = profile.Id; UpdateCustomRunnerBlocks(); }
        var restoreCustom = profile.IsCustom ? PrepareCustomBlockForPopup(profile.Id) : null;

        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        var save = new Button
        {
            Content = finishSetup ? "Save and finish setup" : isNew ? "Add runner" : "Save and close", Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 0, 8, 0)
        };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog(title, profile.IsCustom ? 720 : 940, profile.IsCustom ? 300 : 760);
        win.MinWidth = profile.IsCustom ? 560 : 700;
        if (profile.IsCustom) win.SizeToContent = SizeToContent.Height;
        var grid = new Grid { Margin = new Thickness(20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        TextBox? nameBox = null;
        if (profile.IsCustom)
        {
            nameBox = new TextBox { Text = profile.Name, Style = (Style)FindResource("ModernTextBox"), MaxLength = 40, Margin = new Thickness(0, 8, 0, 16) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = "Name", FontSize = (double)FindResource("Type.BodyStrong"), FontWeight = FontWeights.SemiBold, Foreground = Themed("Text.Heading") });
            header.Children.Add(nameBox);
            grid.Children.Add(header);
        }

        Grid.SetRow(scroller, 1);
        grid.Children.Add(scroller);
        var barRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(barRow, 2);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(save);
        bar.Children.Add(cancel);
        barRow.Children.Add(bar);

        var removeRequested = false;
        if (profile.IsCustom && !isNew)
        {
            var remove = new Button { Content = "Remove", Style = (Style)FindResource("QuietDangerButton"), HorizontalAlignment = HorizontalAlignment.Left };
            remove.Click += (_, _) =>
            {
                if (CustomRunnerInUse() || !ConfirmRemoveRunner(win)) return;
                removeRequested = true;
                win.Close();
            };
            barRow.Children.Add(remove);
        }
        grid.Children.Add(barRow);
        win.Content = grid;

        var saved = false;
        save.Click += (_, _) =>
        {
            if (!SaveRunnerSettings(profile)) return;
            if (nameBox != null) SetCustomRunnerName(profile, nameBox.Text);
            saved = true;
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();
        win.Closed += (_, _) =>
        {
            scroller.Content = null;
            host.Content = content;
            if (profile.IsCustom) { _customPopupSlot = null; restoreCustom?.Invoke(); UpdateCustomRunnerBlocks(); }
        };
        if (nameBox != null) win.Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };
        win.ShowDialog();

        if (removeRequested) RemoveCustomRunner(profile);

        if (saved && finishSetup)
        {
            _config.OneClickRunnerId = profile.Id;
            _configService.Save(_config);
            _oneClickUpdateReady = false;
            if (!IsNvidiaProfile(profile) && !IsVodka(profile))
                RunnerBox.SelectedItem = _launchProfiles.FirstOrDefault(p => p.Id == profile.Id);
            UpdateOneClickState();
            OneClickStatusText.Text = "Setup saved. Press Check Update.";
        }
        return saved || removeRequested;
    }

    private Action PrepareCustomBlockForPopup(string id)
    {
        var block = CustomBlock(id);
        if (block.Children.Count < 2 || block.Children[0] is not TextBlock label || block.Children[1] is not Grid row)
            return () => { };
        var oldText = label.Text;
        label.Text = "GitHub repository URL";
        label.FontWeight = FontWeights.SemiBold;
        var hint = new TextBlock
        {
            Text = "Example: https://github.com/Marvisak/VIctory (no .git at the end)", FontSize = (double)FindResource("Type.Small"),
            Foreground = Themed("Text.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), FlowDirection = FlowDirection.LeftToRight
        };
        block.Children.Insert(1, hint);
        var inlineSave = row.Children.OfType<Button>().FirstOrDefault();
        if (inlineSave != null) inlineSave.Visibility = Visibility.Collapsed;
        return () =>
        {
            label.Text = oldText;
            label.FontWeight = FontWeights.Bold;
            block.Children.Remove(hint);
            if (inlineSave != null) inlineSave.Visibility = Visibility.Visible;
        };
    }

    private bool ConfirmRemoveRunner(Window owner)
    {
        var win = NewDialog("Remove", 440, 200);
        win.Owner = owner;
        win.ResizeMode = ResizeMode.NoResize;
        win.SizeToContent = SizeToContent.Height;
        var remove = new Button { Content = "Remove", Style = (Style)FindResource("QuietDangerButton"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true, IsCancel = true };
        var confirmed = false;
        remove.Click += (_, _) => { confirmed = true; win.Close(); };
        cancel.Click += (_, _) => win.Close();
        var question = Txt("Remove this custom runner?", 14, "Text.Heading");
        question.Margin = new Thickness(0, 0, 0, 4);
        var detail = Txt("Its name and URL are cleared. Installed files are kept.", 12, "Text.Muted");
        detail.Margin = new Thickness(0);
        win.Content = DialogLayout(new UIElement[] { question, detail }, remove, cancel);
        win.Loaded += (_, _) => cancel.Focus();
        win.ShowDialog();
        return confirmed;
    }

    private bool SaveRunnerSettings(RunnerProfile profile)
    {
        if (IsNvidiaProfile(profile))
        {
            if (NvSettingsBody.IsEnabled) NvSaveSettings_Click(this, new RoutedEventArgs());
            return true;
        }
        if (profile.IsCustom)
        {
            var (box, _) = CustomUi(profile.Id);
            if (string.IsNullOrWhiteSpace(box?.Text))
            {
                LocBox.Show("Enter the GitHub URL of this Custom Runner first.", "Custom Runner", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            return SaveCustomUrl(profile.Id);
        }
        FlushLaunchOptionsSave();
        return true;
    }


    private async void OneClickCheck_Click(object sender, RoutedEventArgs e)
    {
        if (OneClickCnf is { } cr)
        {
            if (!OpenCnfSection(cr)) return;
            CnfCheck_Click(this, new RoutedEventArgs());
            return;
        }
        if (OneClickProfile is not { } p) return;

        if (_oneClickUpdateReady)
        {
            if (OneClickBusy(p)) return;
            _oneClickUpdateReady = false;
            UpdateOneClickState();
            if (IsNvidiaProfile(p))
            {
                NvidiaNavButton.IsChecked = true;
                NvidiaInstall_Click(this, new RoutedEventArgs());
            }
            else
            {
                if (!ShowLaunchRunner(p)) return;
                if (_config.ReviewBeforeBuild || RunnerService.IsChannelRunner(p)) UpdateSource_Click(this, new RoutedEventArgs());
                else Install_Click(this, new RoutedEventArgs());
            }
            return;
        }

        OneClickCheckButton.IsEnabled = false;
        OneClickStatusText.Text = "Checking...";
        try
        {
            if (IsNvidiaProfile(p))
            {
                if (!NvidiaInstalled) { _oneClickUpdateReady = true; OneClickStatusText.Text = "darner.exe is not downloaded yet. Press Update."; }
                else
                {
                    var latest = (await GetLatestNvidiaAsync()).Tag;
                    if (OneClickProfile != p) return;
                    if (latest.Length == 0) OneClickStatusText.Text = "Could not read the latest release.";
                    else if (!string.Equals(latest, _config.NvidiaTag, StringComparison.OrdinalIgnoreCase))
                    { _oneClickUpdateReady = true; OneClickStatusText.Text = $"A new release is available ({latest}). Press Update."; }
                    else OneClickStatusText.Text = $"Up to date (release {latest}).";
                }
            }
            else if (IsMissingCustomUrl(p))
            {
                OneClickStatusText.Text = "This Custom Runner has no GitHub URL yet. Use the gear > Change Settings.";
            }
            else
            {
                var st = await _runners.CheckForUpdateAsync(p);
                if (OneClickProfile != p) return;
                switch (st)
                {
                    case UpdateStatus.NotChecked: OneClickStatusText.Text = Localizer.T("Installed"); break;
                    case UpdateStatus.UpToDate: OneClickStatusText.Text = "Up to date."; break;
                    case UpdateStatus.UpdateAvailable: _oneClickUpdateReady = true; OneClickStatusText.Text = "A new release is available. Press Update."; break;
                    case UpdateStatus.NotInstalled: _oneClickUpdateReady = true; OneClickStatusText.Text = "Not installed yet. Press Update to download it, then Build."; break;
                    default: OneClickStatusText.Text = "Could not check (offline or git missing)."; break;
                }
            }
        }
        catch (Exception ex)
        {
            if (OneClickProfile == p) OneClickStatusText.Text = "Could not check: " + ex.Message;
        }
        finally
        {
            OneClickCheckButton.IsEnabled = true;
            UpdateOneClickState();
        }
    }

    private bool OneClickBusy(RunnerProfile p)
    {
        var busy = IsNvidiaProfile(p) ? _nvidiaBusy || _nvidiaRunning : Progress.IsIndeterminate || _launchCts != null;
        if (IsVodka(p)) busy |= _cnfBusy || _cnfRunning || _vodkaMoving;
        if (busy) OneClickStatusText.Text = "Something is still running for this runner. Wait until it has finished, or stop the game on its page.";
        return busy;
    }

    private bool ShowLaunchRunner(RunnerProfile profile)
    {
        if (IsVodka(profile))
        {
            if (_cnfBusy || _cnfRunning || _vodkaMoving) return false;
            CnfNavButton.IsChecked = true;
            SetVodkaOnCnf(true);
        }
        else
        {
            LaunchNavButton.IsChecked = true;
            var item = _launchProfiles.FirstOrDefault(x => SameId(x.Id, profile.Id));
            if (item == null) return false;
            RunnerBox.SelectedItem = item;
        }
        return SameId(Selected?.Id, profile.Id);
    }

    private void OneClickBuild_Click(object sender, RoutedEventArgs e)
    {
        if (OneClickProfile is not { } p || IsNvidiaProfile(p)) return;
        if (OneClickBusy(p)) return;
        if (!ShowLaunchRunner(p)) return;
        Install_Click(this, new RoutedEventArgs());
    }

    private void OneClickPlay_Click(object sender, RoutedEventArgs e)
    {
        if (OneClickCnf != null)
        {
            if (_config.OneClickCnfConsole == "s") { PlayOneClickCnf(true); return; }
            if (_config.OneClickCnfConsole == "x") { PlayOneClickCnf(false); return; }
            OneClickPlayMenu.IsOpen = !OneClickPlayMenu.IsOpen;
            return;
        }
        if (OneClickProfile is not { } p) return;
        if (OneClickBusy(p)) return;
        if (IsNvidiaProfile(p))
        {
            NvidiaNavButton.IsChecked = true;
            NvidiaFramegen_Click(this, new RoutedEventArgs());
            return;
        }
        if (!ShowLaunchRunner(p)) return;
        Launch_Click(this, new RoutedEventArgs());
    }

    private void OneClickChangeConsole_Click(object sender, RoutedEventArgs e)
    {
        OneClickMenu.IsOpen = false;
        OneClickPlayMenu.IsOpen = true;
    }

    private void OneClickPlayS_Click(object sender, RoutedEventArgs e)
    {
        _config.OneClickCnfConsole = "s";
        _configService.Save(_config);
        PlayOneClickCnf(true);
    }

    private void OneClickPlayX_Click(object sender, RoutedEventArgs e)
    {
        _config.OneClickCnfConsole = "x";
        _configService.Save(_config);
        PlayOneClickCnf(false);
    }

    private void PlayOneClickCnf(bool seriesS)
    {
        OneClickPlayMenu.IsOpen = false;
        if (OneClickCnf is not { } r) return;
        if (!OpenCnfSection(r)) return;
        if (seriesS) CnfPlayS_Click(this, new RoutedEventArgs());
        else CnfPlayX_Click(this, new RoutedEventArgs());
    }

    private const double QuickPlayShiftDown = 34;
    private const double QuickPlayFrame = 40;

    private void QuickPlayImage_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyQuickPlayCrop();

    private void ApplyQuickPlayCrop()
    {
        if (QuickPlayImage.Fill is not System.Windows.Media.ImageBrush brush || brush.ImageSource is not System.Windows.Media.Imaging.BitmapSource bmp)
            return;
        double w = QuickPlayImage.ActualWidth, h = QuickPlayImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        double frame = QuickPlayFrame * bmp.PixelWidth / 1920.0;
        double imgW = bmp.PixelWidth - 2 * frame, imgH = bmp.PixelHeight - 2 * frame;
        double scale = Math.Max(w / imgW, h / imgH);
        double visW = w / scale, visH = h / scale;
        double x = frame + (imgW - visW) / 2;
        double y = (imgH - visH) / 2 + bmp.PixelHeight * (QuickPlayShiftDown / 576.0);
        y = frame + Math.Clamp(y, 0, Math.Max(0, imgH - visH));

        brush.ViewboxUnits = System.Windows.Media.BrushMappingMode.RelativeToBoundingBox;
        double fullW = bmp.PixelWidth, fullH = bmp.PixelHeight;
        brush.Viewbox = new Rect(x / fullW, y / fullH, visW / fullW, visH / fullH);
        brush.Stretch = System.Windows.Media.Stretch.Fill;
    }
}
