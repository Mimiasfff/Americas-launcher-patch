using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private GamepadService? _gamepad;

    private void InitControllerNavigation()
    {
        _gamepad = new GamepadService(() =>
            (IsActive || ActiveControllerDialog() != null) && _runningProcess == null && _config.EnableControllerNavigation);
        _gamepad.Navigate += MoveControllerFocus;
        _gamepad.Confirm += ControllerConfirm;
        _gamepad.Back += ControllerBack;
        _gamepad.PreviousTab += () => { if (ActiveControllerDialog() is { } d) CycleDialogTab(d, -1); else CycleNavPage(-1); };
        _gamepad.NextTab += () => { if (ActiveControllerDialog() is { } d) CycleDialogTab(d, 1); else CycleNavPage(1); };
        _gamepad.StartPressed += ControllerStart;
        _gamepad.Start();
        Closed += (_, _) => _gamepad?.Dispose();
    }

    private IEnumerable<RadioButton> NavButtons() => new[]
    {
        HomeNavButton, ReleaseNotesNavButton, LaunchNavButton, CnfNavButton, NvidiaNavButton,
        SaveNavButton, SaveBackupNavButton, ModsNavButton, PortStatusNavButton, SettingsNavButton,
    };

    private void MoveControllerFocus(GamepadService.Nav nav)
    {
        if (ActiveControllerDialog() is { } dialog)
        {
            MoveDialogFocus(dialog, nav);
            ShowControllerFocus();
            return;
        }
        if (Keyboard.FocusedElement is not UIElement focused)
        {
            (NavButtons().FirstOrDefault(b => b.IsChecked == true) ?? HomeNavButton).Focus();
            ShowControllerFocus();
            return;
        }

        if (focused is RadioButton focusedNav && NavButtons().Contains(focusedNav) && nav is GamepadService.Nav.Up or GamepadService.Nav.Down)
        {
            var items = NavButtons().Where(b => b.IsEnabled && b.IsVisible).ToList();
            var index = items.IndexOf(focusedNav);
            if (index < 0) return;
            var target = nav == GamepadService.Nav.Up ? index - 1 : index + 1;
            if (target >= 0 && target < items.Count) items[target].Focus();
            ShowControllerFocus();
            return;
        }

        var direction = nav is GamepadService.Nav.Up or GamepadService.Nav.Left
            ? FocusNavigationDirection.Previous
            : FocusNavigationDirection.Next;
        focused.MoveFocus(new TraversalRequest(direction));
        ShowControllerFocus();
    }

    private void ControllerConfirm()
    {
        if (ActiveControllerDialog() is { } dialog)
        {
            DialogConfirm(dialog);
            ShowControllerFocus();
            return;
        }
        if (Keyboard.FocusedElement is not ButtonBase { IsEnabled: true, IsVisible: true } button)
            return;
        ClickControl(button);
    }

    private static void ClickControl(ButtonBase button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
            toggle.Toggle();
        else if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
            invoke.Invoke();
        else
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private void ControllerStart()
    {
        if (OneClickPlayButton is not { IsEnabled: true, IsVisible: true }) return;
        OneClickPlay_Click(OneClickPlayButton, new RoutedEventArgs());
    }

    private void ControllerBack()
    {
        if (ActiveControllerDialog() is { } dialog)
        {
            DialogBack(dialog);
            return;
        }
        if (PortwatchHost.Content is Controls.PortwatchBrowser browser && browser.IsVisible)
        {
            browser.GoBack();
            return;
        }
        if (Keyboard.FocusedElement is RadioButton focusedNav && NavButtons().Contains(focusedNav)) return;
        (NavButtons().FirstOrDefault(b => b.IsChecked == true) ?? HomeNavButton).Focus();
        ShowControllerFocus();
    }

    private void CycleNavPage(int step)
    {
        var items = NavButtons().Where(b => b.IsEnabled && b.IsVisible).ToList();
        if (items.Count == 0) return;
        var current = items.FindIndex(b => b.IsChecked == true);
        var next = items[(Math.Max(current, 0) + step + items.Count) % items.Count];
        next.IsChecked = true;
        next.Focus();
        ShowControllerFocus();
    }


    private Window? ActiveControllerDialog()
    {
        if (IsActive) return null;
        foreach (Window w in Application.Current.Windows)
        {
            if (!w.IsActive) continue;
            for (var owner = w.Owner; owner != null; owner = owner.Owner)
                if (owner == this) return w;
            return null;
        }
        return null;
    }

    private static void MoveDialogFocus(Window dialog, GamepadService.Nav nav)
    {
        var focused = Keyboard.FocusedElement as DependencyObject;
        if (OpenComboOf(focused) is not null)
        {
            if (focused is UIElement item && nav is GamepadService.Nav.Up or GamepadService.Nav.Down)
                SendKey(item, nav == GamepadService.Nav.Up ? Key.Up : Key.Down);
            return;
        }
        if (focused is not UIElement element || focused == dialog)
        {
            FocusFirstInDialog(dialog);
            return;
        }
        if (focused is TabItem tab && nav is GamepadService.Nav.Left or GamepadService.Nav.Right
            && ItemsControl.ItemsControlFromItemContainer(tab) is TabControl tabs)
        {
            SelectAdjacentTab(tabs, nav == GamepadService.Nav.Right ? 1 : -1);
            return;
        }
        var direction = nav is GamepadService.Nav.Up or GamepadService.Nav.Left
            ? FocusNavigationDirection.Previous
            : FocusNavigationDirection.Next;
        element.MoveFocus(new TraversalRequest(direction));
        BringFocusedIntoView();
    }

    private static void DialogConfirm(Window dialog)
    {
        var focused = Keyboard.FocusedElement as DependencyObject;
        if (OpenComboOf(focused) is { } open)
        {
            if (focused is UIElement item) SendKey(item, Key.Enter);
            open.IsDropDownOpen = false;
            open.Focus();
            return;
        }
        switch (focused)
        {
            case null:
            case Window:
                FocusFirstInDialog(dialog);
                break;
            case ButtonBase { IsEnabled: true, IsVisible: true } button:
                ClickControl(button);
                break;
            case TabItem { IsEnabled: true } tab:
                tab.IsSelected = true;
                break;
            default:
                if (ComboOf(focused) is { IsEnabled: true } combo) combo.IsDropDownOpen = true;
                break;
        }
    }

    private static void DialogBack(Window dialog)
    {
        if (OpenComboOf(Keyboard.FocusedElement as DependencyObject) is { } open)
        {
            open.IsDropDownOpen = false;
            open.Focus();
            ShowControllerFocus();
            return;
        }
        if (FindVisual<Button>(dialog, b => b.IsCancel && b.IsEnabled && b.IsVisible) is { } cancel)
            ClickControl(cancel);
        else
            dialog.Close();
    }

    private static void CycleDialogTab(Window dialog, int step)
    {
        DependencyObject? d = Keyboard.FocusedElement as DependencyObject;
        while (d != null && d is not TabControl)
            d = d switch
            {
                TabItem tab => ItemsControl.ItemsControlFromItemContainer(tab),
                Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(d),
                _ => LogicalTreeHelper.GetParent(d)
            };
        var tabs = d as TabControl ?? FindVisual<TabControl>(dialog, t => t.IsVisible);
        if (tabs != null) SelectAdjacentTab(tabs, step);
        ShowControllerFocus();
    }

    private static void SelectAdjacentTab(TabControl tabs, int step)
    {
        var items = Enumerable.Range(0, tabs.Items.Count)
            .Select(i => tabs.ItemContainerGenerator.ContainerFromIndex(i))
            .OfType<TabItem>()
            .Where(t => t.IsEnabled && t.Visibility == Visibility.Visible)
            .ToList();
        if (items.Count == 0) return;
        var current = items.FindIndex(t => t.IsSelected);
        var next = items[(Math.Max(current, 0) + step + items.Count) % items.Count];
        next.IsSelected = true;
        next.Focus();
        next.BringIntoView();
    }

    private static void FocusFirstInDialog(Window dialog)
    {
        dialog.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        BringFocusedIntoView();
    }

    private static void BringFocusedIntoView()
    {
        if (Keyboard.FocusedElement is FrameworkElement element) element.BringIntoView();
    }

    private static ComboBox? ComboOf(DependencyObject? element) => element switch
    {
        ComboBox combo => combo,
        ComboBoxItem item => ItemsControl.ItemsControlFromItemContainer(item) as ComboBox,
        TextBox { TemplatedParent: ComboBox combo } => combo,
        _ => null
    };

    private static ComboBox? OpenComboOf(DependencyObject? element) =>
        ComboOf(element) is { IsDropDownOpen: true } combo ? combo : null;

    private static void ShowControllerFocus()
    {
        if (Keyboard.FocusedElement is not FrameworkElement element || element.FocusVisualStyle is not { } style
            || style != Application.Current.TryFindResource("ModernFocusVisual")
            || AdornerLayer.GetAdornerLayer(element) is not { } layer
            || layer.GetAdorners(element)?.OfType<ControllerFocusAdorner>().Any() == true)
            return;
        var ring = new ControllerFocusAdorner(element, style);
        layer.Add(ring);
        void Remove(object sender, KeyboardFocusChangedEventArgs e)
        {
            element.LostKeyboardFocus -= Remove;
            layer.Remove(ring);
        }
        element.LostKeyboardFocus += Remove;
    }

    private sealed class ControllerFocusAdorner : Adorner
    {
        private readonly Control _ring;

        public ControllerFocusAdorner(UIElement element, Style style) : base(element)
        {
            IsHitTestVisible = false;
            _ring = new Control { Style = style, Focusable = false, IsHitTestVisible = false };
            AddVisualChild(_ring);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _ring;

        protected override Size MeasureOverride(Size constraint)
        {
            _ring.Measure(AdornedElement.RenderSize);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _ring.Arrange(new Rect(AdornedElement.RenderSize));
            return finalSize;
        }
    }

    private static void SendKey(UIElement target, Key key)
    {
        if (PresentationSource.FromVisual(target) is not { } source) return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    private static T? FindVisual<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && match(found)) return found;
            if (FindVisual(child, match) is { } deeper) return deeper;
        }
        return null;
    }

    private void ControllerNav_Changed(object sender, RoutedEventArgs e)
    {
        if (_config is null) return;
        var enabled = ControllerNavToggle.IsChecked == true;
        if (_config.EnableControllerNavigation == enabled) return;
        _config.EnableControllerNavigation = enabled;
        _configService.Save(_config);
        ApplyControllerNav();
    }

    private void ApplyControllerNav()
    {
        ControllerNavToggle.Content = _config.EnableControllerNavigation
            ? "Controller Navigation: ON"
            : "Controller Navigation: OFF";
    }
}
