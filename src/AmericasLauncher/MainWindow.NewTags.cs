using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AmericasLauncher.Models;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const string NewTag = "new:";
    private readonly Dictionary<string, FrameworkElement> _newBadges = new();

    private void InitNewTags()
    {
        Collect(this);
        foreach (var (key, badge) in _newBadges)
        {
            if (key is "launch" or "larp") continue;
            DependencyObject? owner = badge;
            while (owner is not null and not ButtonBase) owner = LogicalTreeHelper.GetParent(owner);
            if (owner is RadioButton page)
            {
                page.Click += (_, _) => Opened(key);
                page.Checked += (_, _) => Opened(key);
            }
        }
        RunnerBox.SelectionChanged += (_, _) => RunnerOpened();
        LaunchNavButton.Checked += (_, _) => Dispatcher.BeginInvoke(RunnerOpened, DispatcherPriority.Background);
        CnfNavButton.Checked += (_, _) => VersionOpened();
        UpdateNewTags();

        void Collect(DependencyObject node)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            {
                if (child is FrameworkElement { Tag: string tag } element && tag.StartsWith(NewTag))
                    _newBadges[tag[NewTag.Length..]] = element;
                Collect(child);
            }
        }
    }

    private bool IsStillNew(string key) => key switch
    {
        "launch" => IsStillNew("larp") || _launchProfiles.Any(p => p.IsNew && !IsVodka(p)),
        "larp" => IsStillNew("vodka") || IsStillNew("gimzzy"),
        _ => !_config.SeenNewTags.Contains(key),
    };

    private void UpdateNewTags()
    {
        foreach (var (key, badge) in _newBadges.ToArray())
        {
            if (IsStillNew(key)) continue;
            (badge.Parent as Panel)?.Children.Remove(badge);
            _newBadges.Remove(key);
        }
    }

    private void Opened(string key)
    {
        if (_config.SeenNewTags.Contains(key)) return;
        _config.SeenNewTags.Add(key);
        _configService.Save(_config);
        UpdateNewTags();
    }

    private void VersionOpened() => Dispatcher.BeginInvoke(() =>
    {
        if (CnfNavButton.IsChecked != true) return;
        if (_vodkaOnCnf) Opened("vodka");
        else if (_cnfExpanded && CnfActive == CnfRunner.Gimzzy) Opened("gimzzy");
    }, DispatcherPriority.Background);

    private void RunnerOpened()
    {
        if (LaunchNavButton.IsChecked != true) return;
        if (RunnerBox.SelectedItem is not RunnerProfile { IsNew: true } runner || IsVodka(runner)) return;
        runner.IsNew = false;
        if (RunnerBox.ItemContainerGenerator.ContainerFromItem(runner) is { } row && FindRunnerBadge(row) is { } badge)
            badge.Visibility = Visibility.Collapsed;
        Opened("runner:" + runner.Id);
    }

    private static FrameworkElement? FindRunnerBadge(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Border { Tag: "runnerNew" } badge) return badge;
            if (FindRunnerBadge(child) is { } found) return found;
        }
        return null;
    }

    private void ForgetSeenRunnerTags(IEnumerable<RunnerProfile> runners)
    {
        foreach (var runner in runners)
            if (_config.SeenNewTags.Contains("runner:" + runner.Id)) runner.IsNew = false;
    }
}
