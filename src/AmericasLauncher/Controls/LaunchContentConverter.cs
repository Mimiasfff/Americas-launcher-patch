// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.Windows.Data;

namespace AmericasLauncher.Controls;

public sealed class LaunchContentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = value as string ?? "";
        var glyph = s.Length > 0 && (s[0] == '\u25B6' || s[0] == '\u25A0') ? s[0] : '\0';
        if ((parameter as string) == "icon")
            return glyph == '\u25B6' ? "\uE768" : glyph == '\u25A0' ? "\uE71A" : "";
        return glyph == '\0' ? s : s.Substring(1).Trim();
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
