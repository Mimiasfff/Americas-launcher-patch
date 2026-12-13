// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AmericasLauncher;

public partial class MainWindow
{
    private void WireProgressSweep()
    {
        DependencyPropertyDescriptor.FromProperty(ProgressBar.IsIndeterminateProperty, typeof(ProgressBar))
            .AddValueChanged(Progress, (_, _) => UpdateProgressSweep());
        Progress.SizeChanged += (_, _) => UpdateProgressSweep();
        UpdateProgressSweep();
    }

    private void UpdateProgressSweep()
    {
        try
        {
            var glow = Progress.Template?.FindName("PART_GlowRect", Progress) as Border;
            var track = Progress.Template?.FindName("PART_Track", Progress) as Grid;
            if (glow == null || track == null) return;

            var move = glow.RenderTransform as TranslateTransform;
            if (move == null || move.IsFrozen)
            {
                move = new TranslateTransform();
                glow.RenderTransform = move;
            }

            if (!Progress.IsIndeterminate)
            {
                move.BeginAnimation(TranslateTransform.XProperty, null);
                return;
            }
            var width = track.ActualWidth;
            if (width <= 0) return;
            var sweep = new DoubleAnimation(-glow.Width, width, TimeSpan.FromSeconds(1.6))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            move.BeginAnimation(TranslateTransform.XProperty, sweep);
        }
        catch (InvalidOperationException)
        {
        }
    }
}
