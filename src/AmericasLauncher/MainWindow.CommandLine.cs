// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Start a runner from a shortcut (issue #600), for example a non-Steam game in Steam for Remote Play:
//
//   AmericasLauncher.exe --play cnf-community --console x --exit-on-close
//
//   --play <runner>    cnf-original, cnf-community (larpcity), cnf-amd (larp-amd), cnf-gimzzy (gimzzy), quickplay (the
//                      runner set up in Home's Quick Play), or the id of a runner on the Launch list: vodka, sandbar,
//                      victory-bogdy, custom, custom2, custom3, nvidia (darner), foxhound, revictory.
//   --console s|x      Choose Series S or Series X for this start on supported runners.
//   --window mode      Use borderless or windowed mode on supported runners.
//   --exit-on-close    Close the launcher when the game has exited, so Steam sees the session end (CNF and the
//                      runners on the Launch list; Darner, FoxHound and ReVIctory are started and the launcher stays).
//
// It does what the Play button does (S/X in menu_style.ini, HDR, monitor placement, Before you launch ...), so a
// shortcut keeps working after Move CNF folder.
public partial class MainWindow
{
    private string? _argPlay;
    private string? _argConsole;
    private string? _argWindow;
    private bool _argExitOnClose;
    private bool _argGameStarted;

    /// <summary>Reads --play, --console and --exit-on-close. Unknown arguments (the updater's own) are left alone.</summary>
    private void ReadCommandLine()
    {
        string? modId = null;
        var args = Environment.GetCommandLineArgs();
        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i].Trim().ToLowerInvariant();
            string? Next() => i + 1 < args.Length ? args[++i].Trim() : null;
            if (arg is "--play" or "-play" or "/play") _argPlay = Next()?.ToLowerInvariant();
            else if (arg is "--console" or "-console" or "/console") _argConsole = Next()?.ToLowerInvariant() switch
            {
                "x" or "series-x" or "seriesx" => "x",
                "s" or "series-s" or "seriess" => "s",
                _ => null
            };
            else if (arg == "--mods") modId = Next();
            else if (arg is "--window" or "-window" or "/window") _argWindow = Next()?.ToLowerInvariant() switch
            {
                "borderless" or "borderless-windowed" => "borderless",
                "windowed" or "window" => "windowed",
                _ => null
            };
            else if (arg is "--exit-on-close" or "-exit-on-close" or "/exit-on-close") _argExitOnClose = true;
        }
        if (_argPlay != null)
            Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, PlayFromCommandLine);
        else if (modId is { Length: > 0 and <= 100 })
            Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                ModsNavButton.IsChecked = true;
                BrowseMods(BrowsePortwatchButton, new RoutedEventArgs(), false, modId);
            });
    }

    /// <summary>A start from a shortcut: the self-update waits for the next normal start, so the game starts now.</summary>
    private bool StartedToPlay => _argPlay != null;

    private static CnfRunner? CommandLineCnf(string id) => id switch
    {
        "cnf-original" or "cnf:original" or "original-cnf" => CnfRunner.Original,
        "cnf-community" or "cnf:community" or "larpcity" or "community" => CnfRunner.Community,
        "cnf-amd" or "cnf:amd" or "larp-amd" => CnfRunner.Amd,
        "cnf-gimzzy" or "cnf:gimzzy" or "gimzzy" => CnfRunner.Gimzzy,
        _ => null
    };

    private async void PlayFromCommandLine()
    {
        var id = _argPlay!;
        Log($"Started with --play {id}" + (_argConsole != null ? $" --console {_argConsole}" : "") + (_argWindow != null ? $" --window {_argWindow}" : "") + (_argExitOnClose ? " --exit-on-close" : "") + ".");

        if (id == "quickplay")
        {
            if (OneClickCnf is { } quick) id = QuickCnfId(quick);
            else if (OneClickProfile is { } qp) id = qp.Id;
            else { CommandLineProblem("Quick Play is not set up yet. Set it up on Home first."); return; }
        }
        if (id == "darner") id = "nvidia";

        if (CommandLineCnf(id) is { } cnf)
        {
            OpenCnfSection(cnf);
            if (!CnfInstalled) { CommandLineProblem($"{CnfDisplayName(cnf)} is not installed. Install it on the Larp Based page first."); return; }
            _argGameStarted = true;
            if (cnf == CnfRunner.Gimzzy || _argConsole == null) CnfPlay_Click(this, new RoutedEventArgs());
            else if (_argConsole == "x") CnfPlayX_Click(this, new RoutedEventArgs());
            else CnfPlayS_Click(this, new RoutedEventArgs());
            if (!_cnfRunning) _argGameStarted = false;   // Play did not start (busy, a missing .cmd ...): stay open
            return;
        }

        var profile = PageRunners().FirstOrDefault(p => SameId(p.Id, id))
                      ?? _launchProfiles.FirstOrDefault(p => SameId(p.Id, id))
                      ?? _profiles.FirstOrDefault(p => SameId(p.Id, id));
        if (profile == null || profile.IsAddItem)
        {
            CommandLineProblem($"There is no runner called '{id}'. Use cnf-original, cnf-community, cnf-amd, cnf-gimzzy, quickplay or a runner's id (vodka, sandbar, ...).");
            return;
        }
        if (!RunnerInstalled(profile)) { CommandLineProblem($"{profile.Name} is not installed. Install it in the launcher first."); return; }

        if (profile.IsPageRunner)
        {
            PageRunnerPrimary(profile);   // Darner, FoxHound and ReVIctory start from their own page
            return;
        }
        if (!ShowLaunchRunner(profile))
        {
            CommandLineProblem($"Could not select {profile.Name}. Open its card in the launcher and try again.");
            return;
        }
        _argGameStarted = true;
        await LaunchSelectedAsync();
        if (_launchCts == null) _argGameStarted = false;   // Launch did not start (Cancel in Before you launch ...): stay open
    }

    /// <summary>The console for this start: --console wins over the saved choice, without changing it.</summary>
    private string? CommandLineConsoleFor(RunnerProfile profile) =>
        _argGameStarted && _argConsole != null && profile.SupportsConsole ? _argConsole : null;

    private RunnerLaunchOptions? WindowOptions(RunnerLaunchOptions? options)
    {
        if (!_argGameStarted || _argWindow == null) return options;
        var copy = new RunnerLaunchOptions { ExtraArgs = options?.ExtraArgs ?? "" };
        if (options != null) foreach (var (name, value) in options.Env) copy.Env[name] = value;
        foreach (var name in WindowVariables) copy.Env[name] = _argWindow;
        return copy;
    }

    private static readonly string[] WindowVariables = ["LARP_DISPLAY_MODE", "DARNER_DISPLAY_MODE"];

    private IReadOnlyDictionary<string, string?>? WindowEnvironment(IReadOnlyDictionary<string, string?>? environment)
    {
        if (!_argGameStarted || _argWindow == null) return environment;
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (environment != null) foreach (var (name, value) in environment) merged[name] = value;
        foreach (var name in WindowVariables) merged[name] = _argWindow;
        return merged;
    }

    private void MatchCnfWindowSetting()
    {
        if (!_argGameStarted || _argWindow == null) return;
        CnfLog($"Window mode: {_argWindow}.");
        if (CnfTitleFolder() is not { } title || Path.Combine(title, "settings.ini") is not { } file || !File.Exists(file)) return;
        var borderless = _argWindow == "borderless";
        try
        {
            var saved = CnfIni.Rows(File.ReadAllText(file)).Where(r => r.Key is "borderless" or "display_mode")
                .GroupBy(r => r.Key).Select(g => g.Last()).ToList();
            foreach (var row in saved)
            {
                var (wanted, opposite) = row.Key == "borderless"
                    ? borderless ? ("on", "off") : ("off", "on")
                    : borderless ? ("borderless", "windowed") : ("windowed", "borderless");
                if (!row.Value.Equals(opposite, StringComparison.OrdinalIgnoreCase)) continue;
                CnfIni.Save(file, row.Section, row.Key, wanted, row.Value);
                CnfLog($"{row.Key} = {wanted} written to settings.ini.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CnfLog("settings.ini was not changed: " + e.Message);
        }
    }

    private void CommandLineProblem(string message)
    {
        Log("[!!] " + message);
        LocBox.Show(message, "Americas Launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>With --exit-on-close, the launcher closes once the game it started from the shortcut has exited.</summary>
    private void CommandLineGameEnded()
    {
        if (!_argGameStarted) return;
        _argGameStarted = false;
        if (_argExitOnClose) Dispatcher.BeginInvoke(DispatcherPriority.Background, Close);
    }
}
