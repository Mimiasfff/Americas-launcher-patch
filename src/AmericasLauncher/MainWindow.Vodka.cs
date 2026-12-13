// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private sealed record VodkaRuntime(string Key, string Label, string Marker);

    private static readonly VodkaRuntime[] VodkaRuntimes =
    [
        new("D3D12", "Direct3D 12 Agility SDK 1.620.2", @"D3D12\D3D12Core.dll"),
        new("SDL3", "SDL3 3.4.20", "SDL3.dll"),
        new("DLSS", "NVIDIA DLSS 310.9.16", @"dlss\nvngx_dlss.dll"),
        new("DLSSRR", "NVIDIA DLSS Ray Reconstruction 310.9.16 (optional)", @"dlss\nvngx_dlssd.dll"),
        new("DLSSINT8", "DLSS INT8 Accelerator 0.4.3-bugfix2 (optional)", @"dlss-int8\dlssg_sm86.dll"),
        new("Streamline", "NVIDIA Streamline 2.14.16", @"streamline\sl.interposer.dll"),
        new("MFG", "Universal MFG-Unlocker 1.7.3", @"mfg\MFGUnlocker.dll"),
        new("FSR", "AMD FidelityFX SDK 2.4.0", @"fsr\amd_fidelityfx_loader_dx12.dll"),
        new("XeSS", "Intel XeSS SDK 3.0.2", @"xess\libxess.dll"),
    ];

    private static bool IsVodka(RunnerProfile? profile) => profile?.Id == "vodka";

    private void ApplyActionButtons(RunnerProfile? profile)
    {
        VodkaConsolePanel.Visibility = IsVodka(profile) ? Visibility.Visible : Visibility.Collapsed;
        UpdateRuntimeButtonColor(profile);
        if (IsVodka(profile))
        {
            VodkaSeriesSButton.IsChecked = ConsoleModeFor(profile!) != "x";
            VodkaSeriesXButton.IsChecked = ConsoleModeFor(profile!) == "x";
            var saved = _config.Resolution.GetValueOrDefault("vodka", "default");
            VodkaResolutionBox.SelectedItem = VodkaResolutionBox.Items.Cast<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, saved, StringComparison.OrdinalIgnoreCase))
                ?? VodkaResolutionBox.Items[0];
            RuntimeButton.Visibility = Visibility.Visible;
            VodkaNoteBorder.Visibility = Visibility.Collapsed;
            VodkaFirstLaunchCard.Visibility = Visibility.Visible;
            ApplyVodkaSourceButtons(profile!);
            return;
        }

        if (RunnerService.IsChannelRunner(profile))
        {
            RuntimeButton.Visibility = Visibility.Collapsed;
            VodkaNoteBorder.Visibility = Visibility.Collapsed;
            VodkaFirstLaunchCard.Visibility = Visibility.Collapsed;
            ApplyVodkaSourceButtons(profile!);
            return;
        }

        var review = _config.ReviewBeforeBuild;
        RuntimeButton.Visibility = Visibility.Collapsed;
        VodkaNoteBorder.Visibility = Visibility.Collapsed;
        VodkaFirstLaunchCard.Visibility = Visibility.Collapsed;
        UpdateSourceButton.Visibility = review ? Visibility.Visible : Visibility.Collapsed;
        UpdateSourceButton.Content = "↻  Update Source";
        UpdateSourceButton.ToolTip = "Download or update the runner's source with git. Nothing is built or run.";
        InstallButton.Content = review ? "⚙  Build" : "Install / Update";
        InstallButton.ClearValue(OpacityProperty);
        InstallButton.ClearValue(Control.BackgroundProperty);
        InstallButton.ClearValue(Control.ForegroundProperty);
        VodkaBuildDot.Visibility = Visibility.Collapsed;
        InstallButton.ToolTip = review ? "Build the source that is already downloaded. The source is not updated." : null;
    }

    private void ApplyVodkaSourceButtons(RunnerProfile profile)
    {
        var dir = RunnerService.SourceDir(profile);
        var has = RunnerService.HasSource(profile);
        var state = VodkaSource.ReadState(dir);
        var pending = VodkaBuildPending(profile) || (has && !_runners.IsInstalled(profile));

        UpdateSourceButton.Visibility = Visibility.Visible;
        UpdateSourceButton.Content = has ? "Update Source ▾" : "Install Source ▾";
        UpdateSourceButton.ToolTip = has
            ? (state.Channel == VodkaSource.Experimental
                ? "Installed: Experimental (latest commit). Update to the latest Stable or Experimental."
                : $"Installed: Stable {state.Tag}. Update to the latest Stable or Experimental.")
            : "Download the source: Stable (latest release) or Experimental (latest commit). Nothing is built.";
        VodkaSourceStableButton.Content = has ? "Update Stable" : "Install Stable";
        VodkaSourceVersionButton.Content = "Select Version";

        InstallButton.Content = "⚙  Build";
        InstallButton.Tag = "\uE90F";
        VodkaBuildDot.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.ToolTip = !has ? "Install the source first."
            : pending ? (IsVodka(profile) ? "New source is downloaded. Build it to get vodka.exe." : "New source is downloaded. Click Build.")
            : "Already built. Update the source to build a newer version.";
        InstallButton.Opacity = pending ? 1 : 0.6;
        if (pending)
        {
            InstallButton.Background = Themed("Accent.Blue");
            InstallButton.Foreground = Themed("Text.OnAccent");
        }
        else
        {
            InstallButton.ClearValue(Control.BackgroundProperty);
            InstallButton.ClearValue(Control.ForegroundProperty);
        }
    }

    private static bool VodkaBuildPending(RunnerProfile profile)
    {
        if (!RunnerService.HasSource(profile)) return false;
        var state = VodkaSource.ReadState(RunnerService.SourceDir(profile));
        return state.Head != "" && state.Head != state.Built;
    }

    private async void VodkaSource_Click(object sender, RoutedEventArgs e)
    {
        VodkaSourceMenu.IsOpen = false;
        if (Selected is not { } profile) return;
        await RunVodkaSourceAsync(profile, VodkaSource.Stable, null);
    }

    private async void VodkaSourceVersion_Click(object sender, RoutedEventArgs e)
    {
        VodkaSourceMenu.IsOpen = false;
        if (Selected is not { } profile) return;
        IReadOnlyList<VodkaSource.ReleaseTag> tags;
        try
        {
            tags = await VodkaSource.ReleaseTagsAsync(profile.GitUrl);
        }
        catch (Exception ex)
        {
            Log("[!!] Could not read the releases from GitHub: " + ex.Message);
            return;
        }
        if (Selected != profile || Progress.IsIndeterminate || _launchCts != null) return;
        if (tags.Count == 0)
        {
            Log($"[!!] {profile.Name} has no published release yet.");
            return;
        }
        var picked = PickVodkaVersion(tags, VodkaSource.ReadState(RunnerService.SourceDir(profile)).Tag);
        if (picked is null) return;
        await RunVodkaSourceAsync(profile, VodkaSource.Version, picked);
    }

    private string? PickVodkaVersion(IReadOnlyList<VodkaSource.ReleaseTag> tags, string current)
    {
        string? result = null;
        var list = new ListBox
        {
            MinHeight = 200, MaxHeight = 360, Margin = new Thickness(0, 0, 0, 12),
            Background = Themed("Surface.Input"), Foreground = Themed("Text.Body"), BorderBrush = Themed("Border.Input")
        };
        foreach (var t in tags)
        {
            var text = t.Tag + (t.PreRelease ? "   (pre-release)" : "   (release)")
                       + (string.Equals(t.Tag, current, StringComparison.OrdinalIgnoreCase) ? "   • installed" : "");
            list.Items.Add(new ListBoxItem { Content = text, Tag = t.Tag });
        }
        list.SelectedIndex = 0;

        var select = new Button { Content = "Select", Padding = new Thickness(20, 6, 20, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(20, 6, 20, 6), IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(select);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = "Pick a release. Its commit is downloaded and built. Pre-releases are included.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Foreground = Themed("Text.BodyMuted")
        });
        panel.Children.Add(list);
        panel.Children.Add(buttons);

        var win = new Window
        {
            Title = "Select Version", Owner = this, Width = 420, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Themed("Surface.Card"), Content = panel
        };
        select.Click += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string tag })
            {
                result = tag;
                win.DialogResult = true;
            }
        };
        return win.ShowDialog() == true ? result : null;
    }

    private async Task RunVodkaSourceAsync(RunnerProfile profile, string channel, string? version)
    {
        if (Selected != profile || !RunnerService.IsChannelRunner(profile) || Progress.IsIndeterminate || _launchCts != null) return;
        var state = VodkaSource.ReadState(RunnerService.SourceDir(profile));
        if (channel == VodkaSource.Version && RunnerService.HasSource(profile)
            && state.Channel == VodkaSource.Version
            && string.Equals(state.Tag, version, StringComparison.OrdinalIgnoreCase))
        {
            Log($"No update: {version} is already the selected version.");
            return;
        }
        SetBusy(true);
        try
        {
            var ok = await _runners.UpdateVodkaSourceAsync(profile, channel, Log, version: version);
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
            UpdateRunnerLegendAndButtons(Selected);
            UpdateCnfCards();
        }
    }

    private string ResolutionFor(RunnerProfile profile) =>
        IsVodka(profile) ? _config.Resolution.GetValueOrDefault("vodka", "default") : "default";

    private void VodkaResolution_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (VodkaResolutionBox.SelectedItem is not ComboBoxItem item || item.Tag is not string value) return;
        if (_config is null) return;
        if (_config.Resolution.GetValueOrDefault("vodka", "default") == value) return;
        _config.Resolution["vodka"] = value;
        _configService.Save(_config);
        Log($"Vodka resolution: {(value == "default" ? "the game's saved setting" : value)}. It applies from the next launch.");
    }

    private void VodkaConsole_Click(object sender, RoutedEventArgs e)
    {
        var mode = ReferenceEquals(sender, VodkaSeriesXButton) ? "x" : "s";
        _config.ConsoleMode["vodka"] = mode;
        _configService.Save(_config);
        Log($"Vodka console: {(mode == "x" ? "Xbox Series X" : "Xbox Series S")}. It applies from the next launch.");
    }

    private void UpdateRuntimeButtonColor(RunnerProfile? profile)
    {
        var dir = profile != null && IsVodka(profile) ? VodkaOutputDir(profile) : null;
        var anyInstalled = dir != null && VodkaRuntimes.Any(r => File.Exists(Path.Combine(dir, r.Marker)));
        if (anyInstalled)
        {
            RuntimeButton.ClearValue(Control.BackgroundProperty);
            RuntimeButton.ClearValue(Control.ForegroundProperty);
            RuntimeButton.ClearValue(Control.BorderBrushProperty);
            return;
        }
        RuntimeButton.Background = Themed("Badge.AttentionSurface");
        RuntimeButton.Foreground = Themed("Status.AttentionStrong");
        RuntimeButton.BorderBrush = Themed("Accent.Gold");
    }

    private void Runtime_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } mini && IsMiniXs(mini)) { ShowMiniXsRuntimeDialog(); return; }
        if (Selected is not { } profile || !IsVodka(profile)) return;
        ShowVodkaRuntimeDialog(profile);
    }

    private static string? VodkaOutputDir(RunnerProfile profile)
    {
        var exe = RunnerService.ExePath(profile);
        if (File.Exists(exe)) return Path.GetDirectoryName(exe);
        var source = RunnerService.SourceDir(profile);
        if (!Directory.Exists(source)) return null;
        var dir = Path.Combine(source, "target", "release");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string? VodkaProfileExe(RunnerProfile profile)
    {
        if (!IsVodka(profile) || profile.IsCustom) return null;
        var exe = Path.Combine(RunnerService.SourceDir(profile), "target", "release", "vodka.exe");
        return File.Exists(exe) && Path.IsPathFullyQualified(exe)
            && exe.Equals(RunnerService.ExePath(profile), StringComparison.OrdinalIgnoreCase) ? exe : null;
    }

    private bool ConfirmVodkaProfile(Window owner, string exe, bool asAdmin)
    {
        var dialog = NewDialog("NVIDIA driver profile", 510, 280);
        dialog.Owner = owner;
        dialog.SizeToContent = SizeToContent.Height;
        var apply = new Button { Content = asAdmin ? "Run as administrator" : "Apply", Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(16, 8, 16, 8), IsDefault = true, IsCancel = true };
        apply.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = DialogLayout(new UIElement[] {
            Txt(asAdmin ? "Vodka needs administrator access to change the driver profile. Allow Windows to ask for permission?"
                        : "Apply Vodka's NVIDIA shader heap setting?", 15, "Text.Heading"),
            Txt("This runs the program below with nvprofile. It changes the NVIDIA driver profile for vodka.exe and any other applications sharing it. The setting stays after uninstalling Vodka."),
            Txt(exe, 12, "Text.Secondary")
        }, apply, cancel);
        dialog.Loaded += (_, _) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }

    private static string VodkaProfileResult(int code) => code switch
    {
        0 => "NVIDIA profile ready. The setting applies the next time you start Vodka.",
        2 => "Vodka could not change the NVIDIA profile without administrator access.",
        3 => "No NVIDIA profile change is needed on this PC.",
        _ => $"Vodka's NVIDIA profile command failed (exit code {code}). Check the log and your Vodka version."
    };

    private async Task<string> ApplyVodkaProfileAsync(Window owner, RunnerProfile profile)
    {
        var exe = VodkaProfileExe(profile);
        if (exe == null || _launchCts != null || Progress.IsIndeterminate) return "Finish building Vodka and close the game first.";
        if (!ConfirmVodkaProfile(owner, exe, false)) return "Cancelled.";
        var dir = Path.GetDirectoryName(exe)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var code = await ProcessRunner.RunAsync(exe, "nvprofile", dir, Log, timeout.Token);
        if (code == 2 && ConfirmVodkaProfile(owner, exe, true) && VodkaProfileExe(profile) == exe)
        {
            var start = new ProcessStartInfo(exe, "nvprofile") { WorkingDirectory = dir, UseShellExecute = true, Verb = "runas" };
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Vodka.");
            await process.WaitForExitAsync();
            code = process.ExitCode;
        }
        return VodkaProfileResult(code);
    }

    private void ShowVodkaRuntimeDialog(RunnerProfile profile)
    {
        var win = NewDialog("Runtime - Vodka", 580, 600);
        var rows = new StackPanel();
        var status = Txt("", 12, "Text.BodyMuted");
        var busy = false;
        var applyingProfile = false;
        var driver = new Button
        {
            Content = "NVIDIA profile…", Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(8, 0, 0, 12),
            ToolTip = "After building Vodka, apply its NVIDIA shader heap setting."
        };

        var downloadAll = new Button
        {
            Content = "Download all", Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var close = new Button
        {
            Content = "Close", Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 8, 18, 8), IsCancel = true
        };

        async Task RunAsync(string[] keys)
        {
            busy = true;
            Refresh();
            status.Text = "Downloading...";
            try
            {
                var ok = await DownloadVodkaRuntimesAsync(profile, keys, line =>
                    win.Dispatcher.BeginInvoke(new Action(() => status.Text = line)));
                status.Text = ok ? "Done. The runtime files are next to vodka.exe." : "Did not finish. Check the log.";
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
                status.Text = ex.Message;
            }
            finally
            {
                busy = false;
                Refresh();
            }
        }

        void Refresh()
        {
            driver.IsEnabled = !busy && _launchCts == null && !Progress.IsIndeterminate && VodkaProfileExe(profile) != null;
            close.IsEnabled = !applyingProfile;
            rows.Children.Clear();
            var dir = VodkaOutputDir(profile);
            var hasSource = File.Exists(Path.Combine(RunnerService.RunDir(profile), "scripts", "get-runtimes.ps1"));
            downloadAll.IsEnabled = !busy && hasSource;
            if (!hasSource)
            {
                status.Text = "Vodka's source is not downloaded. Pick 'Install Stable' in the 'Install Source' menu first.";
                status.Foreground = Themed("Status.Attention");
            }
            foreach (var runtime in VodkaRuntimes)
            {
                var installed = dir != null && File.Exists(Path.Combine(dir, runtime.Marker));
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                grid.Children.Add(new TextBlock
                {
                    Text = runtime.Label, FontSize = 12.5, Foreground = Themed("Text.Body"),
                    TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
                });
                var state = new TextBlock
                {
                    Text = installed ? "Installed" : "Missing", FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = Themed(installed ? "Status.Success" : "Status.Attention"),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0)
                };
                Grid.SetColumn(state, 1);
                grid.Children.Add(state);

                var install = new Button
                {
                    Content = installed ? "Reinstall" : "Install",
                    Style = (Style)FindResource("SecondaryButton"),
                    Padding = new Thickness(12, 4, 12, 4),
                    IsEnabled = !busy && hasSource
                };
                var key = runtime.Key;
                install.Click += async (_, _) => await RunAsync(new[] { key });
                Grid.SetColumn(install, 2);
                grid.Children.Add(install);

                rows.Children.Add(grid);
            }
        }

        driver.Click += async (_, _) =>
        {
            if (busy) return;
            applyingProfile = busy = true;
            Refresh();
            try { status.Text = await ApplyVodkaProfileAsync(win, profile); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { status.Text = "Cancelled."; }
            catch (OperationCanceledException) { status.Text = "NVIDIA profile command timed out."; }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { applyingProfile = busy = false; Refresh(); }
        };
        win.Closing += (_, e) => { if (applyingProfile) e.Cancel = true; };
        downloadAll.Click += async (_, _) => await RunAsync(VodkaRuntimes.Select(r => r.Key).ToArray());

        Refresh();
        win.Content = DialogLayout(new UIElement[]
        {
            Txt("Download the runtime files that Vodka uses. \"Download all\" puts every file next to vodka.exe. " +
                "Each file is checked against its SHA-256 before it is kept.", 13, "Text.Heading"),
            new WrapPanel { Children = { downloadAll, driver } },
            new ScrollViewer { Content = rows, Height = 310, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            status
        }, close);
        win.ShowDialog();
        UpdateRuntimeButtonColor(profile);
    }

    private bool _vodkaD3D12Downloading;

    private async Task<bool> EnsureVodkaD3D12Async(RunnerProfile profile)
    {
        var d3d12 = VodkaRuntimes.First(r => r.Key == "D3D12");
        var dir = VodkaOutputDir(profile);
        if (dir != null && File.Exists(Path.Combine(dir, d3d12.Marker))) return true;
        if (_vodkaD3D12Downloading) return false;

        Log($"Vodka needs the {d3d12.Label} next to vodka.exe, and it is missing. Downloading it before the game starts...");
        _vodkaD3D12Downloading = true;
        try
        {
            if (await DownloadVodkaRuntimesAsync(profile, [d3d12.Key], _ => { })) return true;
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
        finally
        {
            _vodkaD3D12Downloading = false;
            UpdateRuntimeButtonColor(profile);
        }

        Log($"Vodka was not started: it cannot run without the {d3d12.Label}. Click 'Runtime' and install it.");
        return false;
    }

    private async Task<bool> DownloadVodkaRuntimesAsync(RunnerProfile profile, string[] keys, Action<string> log, string? destination = null)
    {
        _runtimeDownloads++;
        try { return await RunVodkaRuntimeDownloadAsync(profile, keys, log, destination); }
        finally { _runtimeDownloads--; }
    }

    private async Task<bool> RunVodkaRuntimeDownloadAsync(RunnerProfile profile, string[] keys, Action<string> log, string? destination)
    {
        var source = RunnerService.RunDir(profile);
        var script = Path.Combine(source, "scripts", "get-runtimes.ps1");
        if (!File.Exists(script))
        {
            log("[!!] Vodka's source is not downloaded. Pick 'Install Stable' in the 'Install Source' menu first.");
            return false;
        }

        var dir = destination ?? VodkaOutputDir(profile);
        if (dir == null)
        {
            log("[!!] Vodka's source is not downloaded. Pick 'Install Stable' in the 'Install Source' menu first.");
            return false;
        }

        log($"=== Runtime: {string.Join(", ", keys)} into {dir} ===");
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var components = string.Join(",", keys.Select(Q));
        var command = $"& {Q(script)} -Destination {Q(dir)} -Components {components}";
        var args = $"-NoProfile -ExecutionPolicy Bypass -Command \"{command}\"";
        var curlHome = Path.Combine(Path.GetTempPath(), "AmericasLauncher-curl");
        Directory.CreateDirectory(curlHome);
        await File.WriteAllTextAsync(Path.Combine(curlHome, "_curlrc"), "ssl-no-revoke\n", CancellationToken.None);
        var env = new Dictionary<string, string?> { ["CURL_HOME"] = curlHome, ["PSModulePath"] = null };

        var code = await ProcessRunner.RunAsync("powershell.exe", args, source,
            line => { Log(line); log(line); }, CancellationToken.None, env);
        if (code != 0)
        {
            log($"[!!] The runtime download did not finish (exit code {code}). Check the messages above.");
            return false;
        }

        log(destination == null ? "[ok] Runtime files are next to vodka.exe." : "[ok] Downloaded and verified.");
        return true;
    }
}
