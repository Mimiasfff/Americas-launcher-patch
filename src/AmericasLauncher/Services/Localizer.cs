// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace AmericasLauncher.Services;

public static partial class Localizer
{
    public const string English = "en";
    public const string Thai = "th";
    public const string Russian = "ru";
    public const string Ukrainian = "uk";
    public const string Romanian = "ro";
    public const string Spanish = "es";
    public const string Italian = "it";
    public const string French = "fr";
    public const string Turkish = "tr";
    public const string Polish = "pl";
    public const string Portuguese = "pt";
    public const string Persian = "fa";
    public const string Arabic = "ar";
    public const string SimplifiedChinese = "zh-Hans";
    public const string TraditionalChinese = "zh-Hant";
    public const string Catalan = "ca";
    public const string Galician = "gl";
    public const string German = "de";
    public const string Dutch = "nl";
    public const string SimplifiedChineseRegion = "zh-CN";

    public static bool Translating => Language != English;

    public static bool RightToLeft => Language is Persian or Arabic;

    private static string RightToLeftTag => Language == Arabic ? "ar" : "fa-IR";

    public static string Language { get; private set; } = English;


    private static readonly Dictionary<string, string> Exact = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(Regex Pattern, string Target, int Specificity)> Patterns = new();
    private static readonly ConcurrentDictionary<string, string> Cache = new();
    private static readonly Regex Placeholder = new(@"\{(n?)(\d)\}", RegexOptions.CultureInvariant);
    private static string _loadedFor = "";

    private static void Load()
    {
        if (_loadedFor == Language) return;
        _loadedFor = Language;
        Exact.Clear();
        Patterns.Clear();
        Cache.Clear();
        var data = Language switch
        {
            Spanish => EsData,
            Thai => ThData,
            Ukrainian => UkData,
            Romanian => RoData,
            Italian => ItData,
            French => FrData,
            Turkish => TrData,
            Polish => PlData,
            Portuguese => PtData,
            Persian => FaData,
            Arabic => ArData,
            SimplifiedChinese => ZhData,
            TraditionalChinese => ZhHantData,
            Catalan => CaData,
            Galician => GlData,
            German => DeData,
            Dutch => NlData,
            _ => RuData
        };
        foreach (var raw in data.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var at = line.IndexOf(" ||| ", StringComparison.Ordinal);
            if (at < 0) continue;
            Add(line[..at], line[(at + 5)..]);
        }
        if (Language is Persian or Arabic or Thai or Ukrainian or Romanian or TraditionalChinese or Catalan or Galician)
            Patterns.Sort((left, right) => right.Specificity.CompareTo(left.Specificity));
    }

    private static void Add(string english, string translation)
    {
        if (!Placeholder.IsMatch(english))
        {
            Exact[english] = translation;
            return;
        }
        var sb = new StringBuilder("^");
        var pos = 0;
        foreach (Match m in Placeholder.Matches(english))
        {
            sb.Append(Regex.Escape(english[pos..m.Index]));
            sb.Append(m.Groups[1].Length > 0 ? $"(?<g{m.Groups[2].Value}>\\d+)" : $"(?<g{m.Groups[2].Value}>.+?)");
            pos = m.Index + m.Length;
        }
        sb.Append(Regex.Escape(english[pos..])).Append('$');
        Patterns.Add((new Regex(sb.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant), translation,
            Placeholder.Replace(english, "").Length));
    }

    public static string T(string text)
    {
        if (!Translating || string.IsNullOrEmpty(text)) return text;
        Load();
        if (Cache.Count > 4000) Cache.Clear();
        return Cache.GetOrAdd(text, Translate);
    }

    private static string Translate(string s)
    {
        if (Exact.TryGetValue(s, out var exact)) return MatchCase(s, exact);

        var trimmed = s.Trim();
        if (trimmed.Length > 0 && trimmed.Length != s.Length)
        {
            var inner = Translate(trimmed);
            if (inner != trimmed)
            {
                var start = s.Length - s.TrimStart().Length;
                return s[..start] + inner + s[(start + trimmed.Length)..];
            }
        }

        foreach (var (pattern, target, _) in Patterns)
        {
            var m = pattern.Match(s);
            if (!m.Success) continue;
            return Placeholder.Replace(target, p =>
            {
                var g = m.Groups["g" + p.Groups[2].Value];
                if (!g.Success) return p.Value;
                var value = Translate(g.Value);
                return RightToLeft ? "\u2068" + value + "\u2069" : value;
            });
        }

        if (s.Contains('\n'))
        {
            var lines = s.Split('\n');
            var changed = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var cr = line.EndsWith('\r');
                var core = cr ? line[..^1] : line;
                if (core.Length == 0) continue;
                var t = Translate(core);
                if (t == core) continue;
                lines[i] = cr ? t + "\r" : t;
                changed = true;
            }
            if (changed) return string.Join("\n", lines);
        }
        return s;
    }

    private static string MatchCase(string source, string translation)
    {
        var hasLetter = false;
        foreach (var c in source)
        {
            if (char.IsLower(c)) return translation;
            if (char.IsUpper(c)) hasLetter = true;
        }
        return hasLetter ? translation.ToUpperInvariant() : translation;
    }


    private sealed class Slot { public string? Original; public string? Shown; }
    private sealed class Entry { public readonly Slot[] Slots = { new(), new(), new(), new(), new() }; }

    private static readonly ConditionalWeakTable<object, Entry> Entries = new();
    private static DispatcherTimer? _timer;

    public static void SetLanguage(string language)
    {
        Language = language switch
        {
            Russian => Russian,
            Ukrainian or "uk-UA" => Ukrainian,
            Romanian or "ro-RO" => Romanian,
            Spanish => Spanish,
            Thai => Thai,
            Italian => Italian,
            French => French,
            Turkish => Turkish,
            Polish => Polish,
            Portuguese => Portuguese,
            Persian => Persian,
            Arabic => Arabic,
            SimplifiedChinese or SimplifiedChineseRegion => SimplifiedChinese,
            TraditionalChinese or "zh-TW" or "zh-HK" or "zh-MO" => TraditionalChinese,
            Catalan => Catalan,
            Galician => Galician,
            German => German,
            Dutch => Dutch,
            _ => English
        };
        Cache.Clear();
        ApplyAll();
        if (Translating)
        {
            _timer ??= new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
            _timer.Tick -= OnTick;
            _timer.Tick += OnTick;
            _timer.Start();
            if (!_activationHooked)
            {
                Application.Current.Activated += OnActivated;
                _activationHooked = true;
            }
        }
        else
        {
            _timer?.Stop();
        }
    }

    private const int IdleEvery = 7;
    private static int _idleTicks;
    private static bool _activationHooked;

    private static void OnTick(object? sender, EventArgs e)
    {
        if (!AnyWindowShown(out var active)) return;
        if (!active && ++_idleTicks % IdleEvery != 0) return;
        ApplyAll();
    }

    private static void OnActivated(object? sender, EventArgs e)
    {
        if (Translating) ApplyAll();
    }

    private static bool AnyWindowShown(out bool active)
    {
        active = false;
        if (Application.Current == null) return false;
        var shown = false;
        foreach (Window window in Application.Current.Windows)
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) continue;
            shown = true;
            if (window.IsActive)
            {
                active = true;
                break;
            }
        }
        return shown;
    }

    public static void ApplyAll()
    {
        if (Application.Current == null) return;
        foreach (Window window in Application.Current.Windows)
            Apply(window);
    }

    public static void Apply(DependencyObject root)
    {
        if (root is Window window)
        {
            var direction = RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            if (window.FlowDirection != direction) window.SetCurrentValue(FrameworkElement.FlowDirectionProperty, direction);
            if (RightToLeft)
                window.SetCurrentValue(FrameworkElement.LanguageProperty, System.Windows.Markup.XmlLanguage.GetLanguage(RightToLeftTag));
            else if (window.Language.IetfLanguageTag is "fa-IR" or "ar")
                window.ClearValue(FrameworkElement.LanguageProperty);
            if (Language == Arabic)
                window.SetCurrentValue(NumberSubstitution.SubstitutionProperty, NumberSubstitutionMethod.European);
            else if (NumberSubstitution.GetSubstitution(window) == NumberSubstitutionMethod.European)
                window.ClearValue(NumberSubstitution.SubstitutionProperty);
        }
        try { Walk(root, new HashSet<DependencyObject>()); }
        catch {   }
    }

    private static void Walk(DependencyObject d, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        if (d is AmericasLauncher.Controls.AnsiLogBox || d is FrameworkElement { Name: "ReleaseNotesPanel" }) return;
        try { Handle(d); }
        catch {   }
        foreach (var child in LogicalTreeHelper.GetChildren(d).Cast<object>().ToArray())
            if (child is DependencyObject c) Walk(c, seen);
        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), seen);
        }
    }

    private static void Handle(DependencyObject d)
    {
        if (d is TextBlock tb && (tb.ReadLocalValue(TextBlock.TextProperty) != DependencyProperty.UnsetValue || FromTemplate(tb) || Language == Thai || Entries.TryGetValue(tb, out _)))
        {
            var t = Next(tb, 0, tb.Text);
            if (t != null) tb.SetCurrentValue(TextBlock.TextProperty, t);
        }
        else if (d is Run run)
        {
            var t = Next(run, 0, run.Text);
            if (t != null) run.SetCurrentValue(Run.TextProperty, t);
        }

        if (d is ComboBox combo)
        {
            var changed = false;
            foreach (var item in combo.Items)
            {
                if (item is not ComboBoxItem ci || ci.Content is not string itemText) continue;
                var itemTranslation = Next(ci, 1, itemText);
                if (itemTranslation == null) continue;
                ci.SetCurrentValue(ContentControl.ContentProperty, itemTranslation);
                changed = true;
            }
            if (changed) RefreshSelectionBox(combo);
        }
        else if (d is ContentControl cc && cc.Content is string content)
        {
            var t = Next(cc, 1, content);
            if (t != null) cc.SetCurrentValue(ContentControl.ContentProperty, t);
        }
        if (d is HeaderedContentControl hc && hc.Header is string header)
        {
            var t = Next(hc, 3, header);
            if (t != null) hc.SetCurrentValue(HeaderedContentControl.HeaderProperty, t);
        }
        if (d is Window w && !string.IsNullOrEmpty(w.Title))
        {
            var t = Next(w, 4, w.Title);
            if (t != null) w.SetCurrentValue(Window.TitleProperty, t);
        }
        if (d is FrameworkElement fe && fe.ToolTip is string tip)
        {
            var t = Next(fe, 2, tip);
            if (t != null) fe.SetCurrentValue(FrameworkElement.ToolTipProperty, t);
        }
    }

    private static bool FromTemplate(TextBlock tb) =>
        DependencyPropertyHelper.GetValueSource(tb, TextBlock.TextProperty).BaseValueSource
            is BaseValueSource.ParentTemplate or BaseValueSource.ParentTemplateTrigger;

    private static readonly MethodInfo? UpdateSelectionBoxItem =
        typeof(ComboBox).GetMethod("UpdateSelectionBoxItem", BindingFlags.Instance | BindingFlags.NonPublic);

    private static void RefreshSelectionBox(ComboBox combo)
    {
        try
        {
            if (UpdateSelectionBoxItem != null) UpdateSelectionBoxItem.Invoke(combo, null);
            else combo.Items.Refresh();
        }
        catch {   }
    }

    private static Dictionary<string, string>? _toEnglish;

    private static string ToEnglish(string text)
    {
        if (_toEnglish == null)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var data in new[] { RuData, UkData, RoData, EsData, FrData, TrData, PlData, PtData, ZhData, ItData, FaData, ArData, ThData, ZhHantData, CaData, GlData, DeData, NlData })
                foreach (var raw in data.Split('\n'))
                {
                    var line = raw.TrimEnd('\r');
                    if (line.Length == 0 || line[0] == '#') continue;
                    var at = line.IndexOf(" ||| ", StringComparison.Ordinal);
                    if (at < 0) continue;
                    var english = line[..at].Trim();
                    var translated = line[(at + 5)..].Trim();
                    if (english.Length == 0 || translated.Length == 0 || Placeholder.IsMatch(english)) continue;
                    map.TryAdd(translated, english);
                }
            _toEnglish = map;
        }
        var core = text.Trim();
        if (core.Length == 0 || !_toEnglish.TryGetValue(core, out var original)) return text;
        var lead = text.Length - text.TrimStart().Length;
        var trail = text.Length - text.TrimEnd().Length;
        return text[..lead] + original + text[(text.Length - trail)..];
    }

    private static string? Next(object owner, int slot, string? current)
    {
        if (string.IsNullOrEmpty(current)) return null;
        if (!Translating)
        {
            if (Entries.TryGetValue(owner, out var back) && back.Slots[slot].Original is { } original)
                return original == current ? null : original;
            var english = ToEnglish(current);
            return string.Equals(english, current, StringComparison.OrdinalIgnoreCase) ? null : english;
        }
        if (!Entries.TryGetValue(owner, out var entry))
        {
            if (!Translating) return null;
            if (T(current) == current) return null;
            entry = Entries.GetOrCreateValue(owner);
        }
        var s = entry.Slots[slot];
        if (s.Shown == null || current != s.Shown) s.Original = current;
        var target = Translating ? T(s.Original!) : s.Original!;
        s.Shown = target;
        return target == current ? null : target;
    }
}

public static class LocBox
{
    public static MessageBoxResult Show(string text, string caption, MessageBoxButton button, MessageBoxImage icon) =>
        Localizer.RightToLeft
            ? PersianMessageBox.Show(null, Localizer.T(text), Localizer.T(caption), button, icon)
            : ThemedMessageBox.Show(null, Localizer.T(text), Localizer.T(caption), button, icon);

    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon) =>
        Localizer.RightToLeft
            ? PersianMessageBox.Show(owner, Localizer.T(text), Localizer.T(caption), button, icon)
            : ThemedMessageBox.Show(owner, Localizer.T(text), Localizer.T(caption), button, icon);
}
