using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private const double SidebarExpandedWidth = 256;
    private const double SidebarCollapsedWidth = 68;

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        _config.SidebarCollapsed = !_config.SidebarCollapsed;
        _configService.Save(_config);
        ApplySidebarState(animate: true);
    }

    private void LaunchGroupToggle_Click(object sender, RoutedEventArgs e)
    {
        _config.LaunchMenuCollapsed = !_config.LaunchMenuCollapsed;
        _configService.Save(_config);
        ApplyLaunchGroupState(animate: true);
    }

    private void ApplyLaunchGroupState(bool animate)
    {
        bool folded = !_config.SidebarCollapsed && _config.LaunchMenuCollapsed;
        AnimateLaunchSubItems(folded, animate && SystemParameters.ClientAreaAnimation);
        double angle = folded ? 0 : 180;
        if (animate && SystemParameters.ClientAreaAnimation)
            LaunchGroupChevron.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
                new DoubleAnimation(angle, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else
        {
            LaunchGroupChevron.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
            LaunchGroupChevron.Angle = angle;
        }
        var tip = Localizer.T(folded ? "Show runner pages" : "Hide runner pages");
        LaunchGroupToggle.ToolTip = tip;
        AutomationProperties.SetName(LaunchGroupToggle, tip);
    }

    private void AnimateLaunchSubItems(bool fold, bool animate)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        LaunchSubItems.BeginAnimation(HeightProperty, null);
        LaunchSubItems.BeginAnimation(OpacityProperty, null);
        if (!animate)
        {
            LaunchSubItems.Height = double.NaN;
            LaunchSubItems.Opacity = 1;
            LaunchSubItems.Visibility = fold ? Visibility.Collapsed : Visibility.Visible;
            return;
        }

        double from = LaunchSubItems.Visibility == Visibility.Visible ? LaunchSubItems.ActualHeight : 0;
        LaunchSubItems.Visibility = Visibility.Visible;
        LaunchSubItems.Height = double.NaN;
        LaunchSubItems.Measure(new Size(LaunchSubItems.ActualWidth > 0 ? LaunchSubItems.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));
        double full = LaunchSubItems.DesiredSize.Height;
        double to = fold ? 0 : full;
        var duration = TimeSpan.FromMilliseconds(fold ? 160 : 220);

        var height = new DoubleAnimation(from, to, duration) { EasingFunction = ease };
        height.Completed += (_, _) =>
        {
            if ((!_config.SidebarCollapsed && _config.LaunchMenuCollapsed) != fold) return;
            LaunchSubItems.BeginAnimation(HeightProperty, null);
            LaunchSubItems.Height = double.NaN;
            if (fold) LaunchSubItems.Visibility = Visibility.Collapsed;
        };
        LaunchSubItems.BeginAnimation(HeightProperty, height);
        LaunchSubItems.BeginAnimation(OpacityProperty,
            new DoubleAnimation(fold ? 1 : 0, fold ? 0 : 1, duration) { EasingFunction = ease });
    }

    private readonly Random _glowRandom = new();
    private System.Windows.Threading.DispatcherTimer? _glowTimer;
    private readonly List<(Ellipse Blob, bool LeftEdge)> _glows = new();

    private void StartSidebarGlow()
    {
        if (_glows.Count > 0) return;
        AddGlow(0xFF, 0x4F, 0xA3, 420, 260, leftEdge: true, yFraction: 0.18);
        AddGlow(0x7C, 0x5C, 0xFF, 460, 300, leftEdge: false, yFraction: 0.45);
        AddGlow(0xFF, 0x4F, 0xA3, 380, 240, leftEdge: false, yFraction: 0.85);
        AddGlow(0x7C, 0x5C, 0xFF, 400, 280, leftEdge: true, yFraction: 0.68);

        if (!SystemParameters.ClientAreaAnimation) return;
        _glowTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _glowTimer.Tick += (_, _) => { foreach (var g in _glows) if (_glowRandom.NextDouble() < 0.6) Wander(g.Blob, g.LeftEdge); };
        _glowTimer.Start();
        foreach (var g in _glows) Wander(g.Blob, g.LeftEdge);
        Deactivated += (_, _) => _glowTimer.Stop();
        Activated += (_, _) => _glowTimer.Start();
    }

    private void AddGlow(byte r, byte g, byte b, double w, double h, bool leftEdge, double yFraction)
    {
        var c = System.Windows.Media.Color.FromRgb(r, g, b);
        System.Windows.Media.Color A(byte a) => System.Windows.Media.Color.FromArgb(a, c.R, c.G, c.B);
        var brush = new System.Windows.Media.RadialGradientBrush
        {
            GradientOrigin = new Point(0.4 + _glowRandom.NextDouble() * 0.2, 0.4 + _glowRandom.NextDouble() * 0.2),
            GradientStops =
            {
                new System.Windows.Media.GradientStop(A(0x24), 0),
                new System.Windows.Media.GradientStop(A(0x10), 0.45),
                new System.Windows.Media.GradientStop(A(0x00), 1)
            }
        };
        var blob = new Ellipse { Width = w, Height = h, Fill = brush, RenderTransformOrigin = new Point(0.5, 0.5) };
        var group = new System.Windows.Media.TransformGroup();
        group.Children.Add(new System.Windows.Media.ScaleTransform(1, 1));
        group.Children.Add(new System.Windows.Media.RotateTransform(_glowRandom.Next(0, 360)));
        group.Children.Add(new System.Windows.Media.TranslateTransform(EdgeX(w, leftEdge), 900 * yFraction - h / 2));
        blob.RenderTransform = group;
        SidebarGlowCanvas.Children.Add(blob);
        _glows.Add((blob, leftEdge));
    }

    private double EdgeX(double w, bool leftEdge)
    {
        double panel = Math.Max(SidebarPanel.ActualWidth, 68);
        double centre = leftEdge ? -40 + _glowRandom.NextDouble() * 70 : panel - 30 + _glowRandom.NextDouble() * 70;
        return centre - w / 2;
    }

    private void Wander(Ellipse blob, bool leftEdge)
    {
        if (blob.RenderTransform is not System.Windows.Media.TransformGroup group) return;
        var scale = (System.Windows.Media.ScaleTransform)group.Children[0];
        var rotate = (System.Windows.Media.RotateTransform)group.Children[1];
        var move = (System.Windows.Media.TranslateTransform)group.Children[2];

        double h = Math.Max(SidebarPanel.ActualHeight, 400);
        double y = Math.Clamp(move.Y + (_glowRandom.NextDouble() - 0.5) * h * 0.35, -blob.Height * 0.4, h - blob.Height * 0.6);
        var span = TimeSpan.FromSeconds(10 + _glowRandom.NextDouble() * 8);

        Animate(move, System.Windows.Media.TranslateTransform.XProperty, EdgeX(blob.Width, leftEdge), span);
        Animate(move, System.Windows.Media.TranslateTransform.YProperty, y, span);
        double sx = 0.75 + _glowRandom.NextDouble() * 0.7;
        Animate(scale, System.Windows.Media.ScaleTransform.ScaleXProperty, sx, span);
        Animate(scale, System.Windows.Media.ScaleTransform.ScaleYProperty, 1.6 - sx * 0.6 + _glowRandom.NextDouble() * 0.2, span);
        Animate(rotate, System.Windows.Media.RotateTransform.AngleProperty, rotate.Angle + (_glowRandom.NextDouble() - 0.5) * 70, span);
    }

    private static void Animate(System.Windows.Media.Animation.IAnimatable target, DependencyProperty property, double to, TimeSpan span)
    {
        var anim = new DoubleAnimation(to, span) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(anim, 30);
        target.BeginAnimation(property, anim);
    }

    private void ApplySidebarState(bool animate)
    {
        ApplyLaunchGroupState(animate: false);
        bool collapsed = _config.SidebarCollapsed;
        double target = collapsed ? SidebarCollapsedWidth : SidebarExpandedWidth;

        if (collapsed) SetSidebarLabels(true);

        if (animate && SystemParameters.ClientAreaAnimation)
        {
            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(collapsed ? 160 : 220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            if (!collapsed) anim.Completed += (_, _) => { if (!_config.SidebarCollapsed) SetSidebarLabels(false); };
            SidebarPanel.BeginAnimation(WidthProperty, anim);
        }
        else
        {
            SidebarPanel.BeginAnimation(WidthProperty, null);
            SidebarPanel.Width = target;
            if (!collapsed) SetSidebarLabels(false);
        }

        var tip = collapsed ? "Expand menu" : "Collapse menu";
        SidebarToggleButton.ToolTip = Localizer.T(tip);
        AutomationProperties.SetName(SidebarToggleButton, Localizer.T(tip));
    }

    private void SetSidebarLabels(bool collapsed)
    {
        SidebarLogo.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarBrandText.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarBrand.Margin = collapsed ? new Thickness(0) : new Thickness(8, 0, 0, 0);
        Grid.SetColumn(SidebarToggleButton, collapsed ? 0 : 2);
        Grid.SetColumnSpan(SidebarToggleButton, collapsed ? 3 : 1);
        SidebarToggleButton.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;

        if (collapsed) SettingsRailDot.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = SettingsUpdateDot });
        else { BindingOperations.ClearBinding(SettingsRailDot, VisibilityProperty); SettingsRailDot.Visibility = Visibility.Collapsed; }

        LaunchSubLine.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        LaunchGroupToggle.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarPanel.Padding = collapsed ? new Thickness(0, 16, 0, 16) : new Thickness(14, 16, 14, 16);
        SidebarContent.MaxWidth = collapsed ? 48 : double.PositiveInfinity;

        foreach (UIElement label in new UIElement[] { NavPlayLabel, NavLibraryLabel, NavMoreLabel })
            label.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        foreach (var divider in new[] { NavPlayDivider, NavLibraryDivider, NavMoreDivider })
            divider.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;

        foreach (UIElement child in SidebarToolbar.Children)
        {
            var dock = collapsed ? Dock.Top : (ReferenceEquals(child, QuitButton) ? Dock.Right : Dock.Left);
            DockPanel.SetDock(child, dock);
            if (child is FrameworkElement fe) fe.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        }

        foreach (var item in SidebarNavItems())
            SetNavItemCollapsed(item, collapsed);

        DiscordButtonLabel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        DiscordButton.Margin = collapsed ? new Thickness(0, 4, 0, 4) : new Thickness(6, 0, 0, 0);

        if (CoffeeButton.Content is StackPanel coffee && coffee.Children.Count > 1)
        {
            coffee.Children[1].Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            if (coffee.Children[0] is FrameworkElement cup) cup.Margin = collapsed ? new Thickness(0) : new Thickness(2, 0, 12, 0);
        }
        CoffeeButton.HorizontalContentAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        CoffeeButton.Padding = collapsed ? new Thickness(0) : new Thickness(7, 0, 10, 0);
    }

    private IEnumerable<ContentControl> SidebarNavItems() => new ContentControl[]
    {
        HomeNavButton, ReleaseNotesNavButton, LaunchNavButton, CnfNavButton, NvidiaNavButton,
        SaveNavButton, SaveBackupNavButton, ModsNavButton, RuntimeNavButton, DownloadGameNavButton, PortStatusNavButton,
        SettingsNavButton
    };

    private readonly Dictionary<ContentControl, object?> _navOriginalTips = new();

    private void SetNavItemCollapsed(ContentControl item, bool collapsed)
    {
        TextBlock? label = null;
        item.Tag = collapsed ? "Rail" : null;
        if (item.Content is Panel row and not Grid)
        {
            for (int i = 1; i < row.Children.Count; i++)
            {
                var child = row.Children[i];
                if (child is TextBlock tb && label == null) label = tb;
                child.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        else if (item.Content is Grid sub)
        {
            foreach (UIElement child in sub.Children)
            {
                bool mono = child is TextBlock { Tag: "Monogram" };
                if (!mono) label ??= child as TextBlock ?? (child as Panel)?.Children.OfType<TextBlock>().FirstOrDefault();
                child.Visibility = mono == collapsed ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        if (label == null) return;
        if (collapsed)
        {
            if (!_navOriginalTips.ContainsKey(item)) _navOriginalTips[item] = item.ReadLocalValue(ToolTipProperty);
            var tip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
            tip.SetBinding(ContentControl.ContentProperty, new Binding(nameof(TextBlock.Text)) { Source = label });
            item.ToolTip = tip;
            item.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(TextBlock.Text)) { Source = label });
        }
        else if (_navOriginalTips.Remove(item, out var original))
        {
            if (original == DependencyProperty.UnsetValue) item.ClearValue(ToolTipProperty);
            else item.ToolTip = original;
            BindingOperations.ClearBinding(item, AutomationProperties.NameProperty);
        }
    }
}
