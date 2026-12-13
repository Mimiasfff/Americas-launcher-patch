// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Globalization;
using System.Windows.Data;

namespace AmericasLauncher.Controls;

public sealed class ActionLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = (value as string ?? "").Trim();
        var menu = s.EndsWith('▾');
        if ((parameter as string) == "menu") return menu ? "" : "";
        if (menu) s = s[..^1].TrimEnd();
        if (s.Length > 1 && !char.IsLetterOrDigit(s[0]) && char.IsWhiteSpace(s[1])) s = s[1..].TrimStart();
        return s;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
