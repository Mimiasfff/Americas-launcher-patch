// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;

namespace AmericasLauncher;

public partial class MainWindow
{
    private void SettingsJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string name } || FindName(name) is not FrameworkElement heading) return;
        var top = heading.TransformToAncestor(SettingsScroller).Transform(new Point(0, 0)).Y;
        SettingsScroller.ScrollToVerticalOffset(SettingsScroller.VerticalOffset + top);
    }

    private void SettingsScroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (SettingsJumpBar == null || !SettingsScroller.IsVisible) return;
        RadioButton? current = null;
        var atEnd = SettingsScroller.VerticalOffset >= SettingsScroller.ScrollableHeight - 1 && SettingsScroller.ScrollableHeight > 0;
        foreach (var child in SettingsJumpBar.Children)
        {
            if (child is not RadioButton { Tag: string name } link || FindName(name) is not FrameworkElement heading || !heading.IsVisible) continue;
            var top = heading.TransformToAncestor(SettingsScroller).Transform(new Point(0, 0)).Y;
            if (current == null || top <= 24 || atEnd) current = link;
        }
        if (current != null && current.IsChecked != true) current.IsChecked = true;
    }
}
