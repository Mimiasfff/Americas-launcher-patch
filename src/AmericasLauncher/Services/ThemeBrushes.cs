// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;

namespace AmericasLauncher.Services;

internal static class ThemeBrushes
{
    public static Brush Get(string key) => (Brush)Application.Current.FindResource(key);
}
