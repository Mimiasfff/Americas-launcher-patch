// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private void ShowRunProblem(RunProblem? problem, Action<string> log)
    {
        if (problem == null) return;
        log("[!!] " + problem.Title);
        log("     " + problem.Fix);
        Dispatcher.BeginInvoke(() =>
        {
            RunProblemTitle.Text = Localizer.T(problem.Title);
            RunProblemFix.Text = Localizer.T(problem.Fix);
            RunProblemCard.Visibility = Visibility.Visible;
        });
    }

    private void HideRunProblem() => RunProblemCard.Visibility = Visibility.Collapsed;

    private void RunProblemClose_Click(object sender, RoutedEventArgs e) => HideRunProblem();
}
