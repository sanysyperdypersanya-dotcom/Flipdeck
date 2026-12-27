using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using FlipDock.App.Services;
using FlipDock.App.ViewModels;
using FlipDock.Core.Localization;
using FlipDock.Core.Settings;

namespace FlipDock.App;

public enum DockEdge
{
    Top,
    Bottom,
}

/// <summary>
/// A FlipDock bar: either the companion bar at the top, or the optional bottom dock that replaces
/// the native taskbar. Handles AppBar reservation, full-screen auto-hide, flip animation between two
/// faces, double-click on empty background, context menus. Visibility orchestration lives in App.
/// </summary>
public partial class PanelWindow : Window
{
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private readonly DockEdge _edge;
    private readonly PanelViewModel _vm;
    private readonly AppBarService _appBar;
    private readonly HwndSource? _source;
    private readonly DispatcherTimer _fullscreenTimer;
    private readonly DispatcherTimer _errorTimer;
    private AppSettings _settings;
    private bool _shown;
    private bool _isFlipping;
    private bool _userHidden;
    private bool _dockedVisible;
    private bool _peekVisible = true;
    private int _openMenus;
    private bool _allowClose;

    public PanelWindow(PanelViewModel viewModel, AppSettings settings, DockEdge edge = DockEdge.Top)
    {
        _edge = edge;
        _vm = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        InitializeComponent();
        DataContext = viewModel;

        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).EnsureHandle());
        _source?.AddHook(NoActivateHook);

        _appBar = new AppBarService(this, edge == DockEdge.Bottom);
        _appBar.Warning += OnAppBarWarning;

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _fullscreenTimer.Tick += (_, _) => RefreshFullscreenState();

        _errorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _errorTimer.Tick += (_, _) =>
        {
            _errorTimer.Stop();
            ErrorToast.Visibility = Visibility.Collapsed;
        };

        _vm.WindowListRequested += OnWindowListRequested;
        _vm.ErrorOccurred += ShowError;
    }

    /// <summary>Returns true when an external full-screen window currently owns the foreground.</summary>
    public Func<bool>? FullscreenQuery { get; set; }

    /// <summary>Returns true when an external maximized window owns the foreground on the primary monitor.</summary>
    public Func<bool>? MaximizedQuery { get; set; }

    /// <summary>Set by App; controls the wording of the auto-hide context menu item.</summary>
    public bool AutoHideChecked { get; set; }

    /// <summary>True while the top bar is in auto-hide mode (retracted by default, revealed as a non-reserving peek).</summary>
    public bool AutoHideMode { get; private set; }

    public void SetAutoHideChecked(bool enabled) => AutoHideChecked = enabled;

    /// <summary>Switches between the normal reserved AppBar and the auto-hide overlay mode.</summary>
    public void SetAutoHideMode(bool enabled)
    {
        if (AutoHideMode == enabled)
        {
            return;
        }

        var wasVisible = _dockedVisible;
        AutoHideMode = enabled;
        _peekVisible = !enabled;
        if (!_shown)
        {
            return;
        }

        _dockedVisible = false;
        if (!enabled)
        {
            // Leaving auto-hide: normal reserved AppBar evaluation shows the bar again when allowed.
            RefreshFullscreenState();
            return;
        }

        // Entering auto-hide: always retract (the window may currently be a reserved AppBar).
        AppLog.Info($"Панель [{_edge}]: видимість → False (автоприховування увімкнено, панель згорнуто)");
        _appBar.Hide();
        if (wasVisible)
        {
            DockedVisibilityChanged?.Invoke();
        }
    }

    /// <summary>Shows or retracts the bar in auto-hide mode (ignored in normal mode).</summary>
    public void SetPeekVisible(bool visible)
    {
        _peekVisible = visible;
        if (_shown && AutoHideMode)
        {
            RefreshFullscreenState();
        }
    }

    /// <summary>Called by the context menu "Сховати панель"; App hides all FlipDock bars.</summary>
    public Action<bool>? UserHideRequested { get; set; }

    public bool IsUserHidden => _userHidden;

    public bool IsDockedVisible => _dockedVisible;

    /// <summary>True while a context menu opened from this bar is still open (used by auto-hide).</summary>
    public bool HasOpenMenu => _openMenus > 0;

    public event Action? SettingsRequested;

    public event Action? ExitRequested;

    /// <summary>Double-click on the empty bar background; App animates all visible bars in sync.</summary>
    public event Action? FlipGesture;

    /// <summary>Raised whenever the bar becomes visible or hidden (fullscreen, user hide, dock start).</summary>
    public event Action? DockedVisibilityChanged;

    /// <summary>Toggling auto-hide of the top bar from the context menu.</summary>
    public event Action? AutoHideToggleRequested;

    public void ShowDock()
    {
        if (!_shown)
        {
            _shown = true;
            var height = _settings.Panel.Height;
            Left = 0;
            Top = _edge == DockEdge.Bottom ? SystemParameters.PrimaryScreenHeight - height : 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = height;
            Show();
            _fullscreenTimer.Start();
        }

        _dockedVisible = false;
        RefreshFullscreenState();
        if (!_dockedVisible)
        {
            // The window was just shown by WPF.Show() but RefreshFullscreenState saw no state change;
            // make sure it is really hidden (auto-hide retracted, fullscreen app, tray hide).
            _appBar.Hide();
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (!_shown)
        {
            return;
        }

        _dockedVisible = false;
        RefreshFullscreenState();
    }

    public void SetUserHidden(bool hidden)
    {
        if (_userHidden == hidden)
        {
            return;
        }

        _userHidden = hidden;
        RefreshFullscreenState();
    }

    /// <summary>
    /// True when the bar must stay hidden over a full-screen or (in auto-hide mode) maximized
    /// foreground window. Auto-hide mode always suppresses the bar in full screen and over a
    /// maximized window (even if the normal "hide in fullscreen" setting is off), because an
    /// edge-hover overlay must not cover a browser/video/game window filling the screen.
    /// </summary>
    public static bool ShouldSuppressForForeground(
        bool isFullscreen,
        bool isMaximized,
        bool hideInFullscreen,
        bool autoHideMode) =>
        autoHideMode
            ? isFullscreen || isMaximized
            : isFullscreen && hideInFullscreen;

    /// <summary>
    /// In auto-hide mode the panel automatically reappears and stays visible while the desktop is in
    /// the foreground (for example after a full-screen app is closed), unless the user hid it explicitly.
    /// </summary>
    public static bool ShouldRevealAutoHideForDesktop(
        bool isDesktopForeground,
        bool autoHideMode,
        bool userHidden) =>
        autoHideMode && isDesktopForeground && !userHidden;

    /// <summary>Re-evaluates full-screen state and shows or hides the bar accordingly.</summary>
    public void RefreshFullscreenState()
    {
        if (!_shown)
        {
            return;
        }

        var isFullscreen = false;
        var isMaximized = false;
        try
        {
            isFullscreen = FullscreenQuery?.Invoke() ?? false;
            isMaximized = MaximizedQuery?.Invoke() ?? false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Помилка перевірки повноекранного режиму", ex);
        }

        var suppressed = ShouldSuppressForForeground(
            isFullscreen,
            isMaximized,
            _settings.Panel.HideInFullscreen,
            AutoHideMode);
        var available = !_userHidden && !suppressed;
        if (!available)
        {
            // Retract on fullscreen / tray hide; after that the user must hover the edge again.
            _peekVisible = false;
        }

        // Normal mode: reserved AppBar while allowed. Auto-hide mode: non-reserving peek overlay only while revealed.
        var shouldShow = AutoHideMode ? (available && _peekVisible) : available;
        if (shouldShow == _dockedVisible)
        {
            return;
        }

        _dockedVisible = shouldShow;
        AppLog.Info($"Панель [{_edge}]: видимість → {shouldShow} (повноекранний={isFullscreen}, розгорнутий={isMaximized}, приховано={suppressed}, автоприховування={(AutoHideMode ? "увімк" : "вимк")})");
        if (AutoHideMode)
        {
            if (shouldShow)
            {
                _appBar.ShowPeek(_settings.Panel.Height);
            }
            else
            {
                _appBar.Hide();
            }
        }
        else if (shouldShow)
        {
            _appBar.Show(_settings.Panel.Height);
        }
        else
        {
            _appBar.Hide();
        }

        DockedVisibilityChanged?.Invoke();
    }

    public void BeginFlip()
    {
        if (!_dockedVisible || _isFlipping)
        {
            return;
        }

        _isFlipping = true;
        var target = 1 - _vm.ActiveFace;

        if (!SystemParameters.ClientAreaAnimation)
        {
            _vm.SetActiveFace(target);
            _isFlipping = false;
            return;
        }

        FlipHost.IsHitTestVisible = false;
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        var firstHalf = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = easeIn,
            FillBehavior = FillBehavior.HoldEnd,
        };
        var firstShade = new DoubleAnimation(0, 0.22, TimeSpan.FromMilliseconds(140));

        firstHalf.Completed += (_, _) =>
        {
            if (!_shown)
            {
                _isFlipping = false;
                return;
            }

            FlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            FlipScale.ScaleY = 0;
            _vm.SetActiveFace(target);

            var secondHalf = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = easeOut,
                FillBehavior = FillBehavior.HoldEnd,
            };
            var secondShade = new DoubleAnimation(0.22, 0, TimeSpan.FromMilliseconds(190));

            secondHalf.Completed += (_, _) =>
            {
                FlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                FlipScale.ScaleY = 1;
                FlipShade.BeginAnimation(OpacityProperty, null);
                FlipShade.Opacity = 0;
                FlipHost.IsHitTestVisible = true;
                _isFlipping = false;
            };

            FlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, secondHalf);
            FlipShade.BeginAnimation(OpacityProperty, secondShade);
        };

        FlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, firstHalf);
        FlipShade.BeginAnimation(OpacityProperty, firstShade);
    }

    public void AllowClose() => _allowClose = true;

    public void ShowError(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        ErrorText.Text = message;
        ErrorToast.Visibility = Visibility.Visible;
        _errorTimer.Stop();
        _errorTimer.Start();
    }

    private void OnAppBarWarning(string message)
    {
        AppLog.Error(message);
        Dispatcher.BeginInvoke(new Action(() => ShowError(message)));
    }

    private IntPtr NoActivateHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Like the native taskbar, the bar must not steal foreground from the active application.
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        return IntPtr.Zero;
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2 || !_dockedVisible || _isFlipping)
        {
            return;
        }

        if (IsInteractiveSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        e.Handled = true;
        FlipGesture?.Invoke();
    }

    private void OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var button = FindAncestor<Button>(source);
        if (button?.DataContext is BarItemViewModel item)
        {
            var menu = BuildItemMenu(item);
            OpenMenu(menu, button, PlacementMode.MousePoint);
            e.Handled = true;
            return;
        }

        if (IsInteractiveSource(source))
        {
            e.Handled = true;
            return;
        }

        var background = BuildBackgroundMenu();
        OpenMenu(background, this, PlacementMode.MousePoint);
        e.Handled = true;
    }

    private void OpenMenu(ContextMenu menu, UIElement placementTarget, PlacementMode placement)
    {
        _openMenus++;
        menu.Closed += OnContextMenuClosed;
        menu.PlacementTarget = placementTarget;
        menu.Placement = placement;
        menu.IsOpen = true;
    }

    private void OnContextMenuClosed(object? sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Closed -= OnContextMenuClosed;
        }

        if (_openMenus > 0)
        {
            _openMenus--;
        }
    }

    private ContextMenu BuildBackgroundMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuItemFor(Loc.T("Перегорнути панель"), () => FlipGesture?.Invoke(), _settings.Hotkey));
        menu.Items.Add(MenuItemFor(Loc.T("Сховати панель"), () => UserHideRequested?.Invoke(true)));
        menu.Items.Add(Divider());
        menu.Items.Add(MenuItemFor(
            Loc.T(AutoHideChecked ? "Вимкнути автоприховування верхньої панелі" : "Увімкнути автоприховування верхньої панелі"),
            () => AutoHideToggleRequested?.Invoke()));
        menu.Items.Add(MenuItemFor(Loc.T("Налаштування…"), () => SettingsRequested?.Invoke()));
        menu.Items.Add(MenuItemFor(Loc.T("Вихід"), () => ExitRequested?.Invoke()));
        return menu;
    }

    private ContextMenu BuildItemMenu(BarItemViewModel item)
    {
        var menu = new ContextMenu();
        var pinned = item.Model.Pinned;
        var other = 1 - _vm.ActiveFace;

        if (pinned is not null)
        {
            menu.Items.Add(MenuItemFor(Loc.T("Відкріпити зі сторони {0}", _vm.ActiveFace + 1), () => _vm.Unpin(item)));
            if (!IsPinnedOnFace(other, pinned.Id))
            {
                menu.Items.Add(MenuItemFor(Loc.T("Закріпити також на стороні {0}", other + 1), () => _vm.Pin(item, other)));
            }

            if (item.Model.Group is not null)
            {
                menu.Items.Add(MenuItemFor(Loc.T("Відкрити новий екземпляр"), () => _vm.LaunchNew(item)));
            }
        }
        else
        {
            menu.Items.Add(MenuItemFor(
                Loc.T("Закріпити на стороні {0} («{1}»)", _vm.ActiveFace + 1, _settings.Faces[_vm.ActiveFace].Title),
                () => _vm.Pin(item, _vm.ActiveFace)));
            menu.Items.Add(MenuItemFor(
                Loc.T("Закріпити на стороні {0} («{1}»)", other + 1, _settings.Faces[other].Title),
                () => _vm.Pin(item, other)));
        }

        if (item.Model.Group is not null)
        {
            menu.Items.Add(Divider());
            menu.Items.Add(MenuItemFor(
                Loc.T(item.Model.Group.Windows.Count > 1 ? "Закрити вікна" : "Закрити вікно"),
                () => _vm.CloseItem(item)));
            if (!item.Model.Group.Key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
            {
                menu.Items.Add(MenuItemFor(Loc.T("Завершити програму"), () => _vm.TerminateItem(item)));
            }
        }

        return menu;
    }

    private bool IsPinnedOnFace(int faceIndex, string id) =>
        _settings.Faces[faceIndex].PinnedApps.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    private void OnWindowListRequested(BarItemViewModel item, FrameworkElement? anchor)
    {
        if (item.Model.Group is not { } group)
        {
            return;
        }

        var menu = new ContextMenu();
        foreach (var window in group.Windows)
        {
            var target = window;
            menu.Items.Add(MenuItemFor(Trim(window.Title, 64), () => _vm.ActivateWindow(target)));
        }

        menu.Items.Add(Divider());
        menu.Items.Add(MenuItemFor(Loc.T("Закрити вікна"), () => _vm.CloseItem(item)));
        OpenMenu(menu, anchor ?? this, PlacementMode.Bottom);
    }

    private MenuItem MenuItemFor(string header, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty };
        item.Click += (_, _) => action();
        return item;
    }

    private MenuItem Divider()
    {
        var brush = TryFindResource("PanelBorderBrush") as Brush;
        return new MenuItem
        {
            Header = new Border { Height = 1, Margin = new Thickness(2, 4, 2, 4), Background = brush },
            Padding = new Thickness(0),
            MinWidth = 0,
            IsHitTestVisible = false,
            Focusable = false,
        };
    }

    private static string Trim(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)] + "…";

    private static bool IsInteractiveSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null && current is not PanelWindow)
        {
            if (current is ButtonBase or TextBoxBase or ScrollBar or MenuItem or ListBoxItem)
            {
                return true;
            }

            if (current is FrameworkElement { Tag: string tag } && tag == "fd-interactive")
            {
                return true;
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null && current is not PanelWindow)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            // Alt+F4 on the bar must not destroy it; exit only through tray/menu.
            e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _fullscreenTimer.Stop();
        _errorTimer.Stop();
        _vm.WindowListRequested -= OnWindowListRequested;
        _vm.ErrorOccurred -= ShowError;
        _appBar.Warning -= OnAppBarWarning;
        _appBar.Dispose();
        _source?.RemoveHook(NoActivateHook);
        base.OnClosed(e);
    }
}
