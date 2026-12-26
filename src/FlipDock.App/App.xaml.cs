using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using FlipDock.App.Services;
using FlipDock.App.ViewModels;
using FlipDock.Core.Apps;
using FlipDock.Core.Input;
using FlipDock.Core.Settings;
using FlipDock.Core.Widgets;
using FlipDock.Core.Windows;

namespace FlipDock.App;

public partial class App : Application
{
    private const int AutoHideHotZonePx = 2;
    private const long AutoHideGraceMs = 450;

    private SingleInstance? _singleInstance;
    private SettingsStore? _store;
    private AppSettings _settings = new();
    private ThemeService? _theme;
    private IconService? _icons;
    private AppCatalogService? _catalog;
    private HardwareMonitorService? _hardware;
    private FpsProvider? _fps;
    private PanelViewModel? _panelVm;
    private PanelViewModel? _bottomVm;
    private PanelWindow? _panel;
    private PanelWindow? _bottomDock;
    private readonly Dictionary<string, (BarSide Side, long At)> _launchOrigins = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<RunningWindowGroup> _lastGroups = [];
    private IntPtr _lastForeground;
    private WindowTracker? _tracker;
    private HotkeyService? _hotkey;
    private TrayService? _tray;
    private TaskbarWatcher? _taskbarWatcher;
    private DispatcherTimer? _taskbarPeekTimer;
    private DispatcherTimer? _autoHideTimer;
    private long _autoHideHideAt;
    private bool _autoHideSticky;
    private SettingsWindow? _settingsWindow;
    private bool _freshSettings;
    private bool _seeded;
    private bool _exiting;
    private bool _userHidden;
    private bool _replaceTaskbar;
    private bool _nativePeekDemoted;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Необроблена помилка інтерфейсу", args.Exception);
            args.Handled = true;
            _tray?.ShowBalloon("Сталася помилка. Подробиці в журналі app.log.",
                System.Windows.Forms.ToolTipIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Необроблена помилка", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Необроблена помилка фонового завдання", args.Exception);
            args.SetObserved();
        };

        // "--takeover": an elevated relaunch asks the running instance to exit and then waits for the mutex.
        var takeover = e.Args.Any(arg => string.Equals(arg, "--takeover", StringComparison.OrdinalIgnoreCase));
        if (takeover)
        {
            SingleInstance.SignalTakeover("FlipDock");
        }

        SingleInstance? instance = null;
        var attempts = takeover ? 50 : 1;
        for (var attempt = 0; attempt < attempts && instance is null; attempt++)
        {
            var candidate = new SingleInstance("FlipDock");
            if (candidate.IsFirstInstance)
            {
                instance = candidate;
                break;
            }

            candidate.Dispose();
            if (!takeover)
            {
                break;
            }

            Thread.Sleep(160);
        }

        if (instance is null)
        {
            SingleInstance.SignalActivate("FlipDock");
            Shutdown();
            return;
        }

        _singleInstance = instance;
        _singleInstance.Activated += () => Dispatcher.BeginInvoke(new Action(OpenSettings));
        _singleInstance.TakeoverRequested += () => Dispatcher.BeginInvoke(new Action(ExitApplication));
        AppLog.Info(takeover ? "Старт FlipDock (перезапуск від імені адміністратора)" : "Старт FlipDock");

        var warnings = new List<string>();
        _store = new SettingsStore();
        var loaded = _store.Load();
        _settings = loaded.Settings;
        _freshSettings = loaded.CreatedDefaults;
        if (!string.IsNullOrWhiteSpace(loaded.Warning))
        {
            warnings.Add(loaded.Warning);
            AppLog.Error("Попередження налаштувань: " + loaded.Warning);
        }

        _theme = new ThemeService(this);
        try
        {
            _theme.Apply(_settings.Theme);
        }
        catch (Exception ex)
        {
            warnings.Add("Не вдалося застосувати тему: " + ex.Message);
            AppLog.Error("Тема", ex);
        }

        _icons = new IconService();
        _catalog = new AppCatalogService();
        _hardware = new HardwareMonitorService();
        _fps = new FpsProvider();

        _panelVm = CreatePanelViewModel(DockEdge.Top);

        _tray = new TrayService();
        _tray.SetElevated(ElevationHelper.IsElevated());
        _tray.ShowHideRequested += () => SetUserHidden(!_userHidden);
        _tray.FlipRequested += HandleFlipAction;
        _tray.ReplaceTaskbarRequested += ToggleReplaceTaskbar;
        _tray.AutoHideToggleRequested += ToggleTopAutoHide;
        _tray.RestartElevatedRequested += RestartElevated;
        _tray.SettingsRequested += OpenSettings;
        _tray.AutostartRequested += () => Dispatcher.BeginInvoke(new Action(ToggleAutostartFromTray));
        _tray.ExitRequested += ExitApplication;

        _panel = new PanelWindow(_panelVm, _settings);
        var panelHwnd = new WindowInteropHelper(_panel).Handle;
        _panel.FullscreenQuery = () => FullscreenDetector.IsFullscreen(Native.GetForegroundWindow(), panelHwnd);
        _panel.MaximizedQuery = () => FullscreenDetector.IsMaximized(Native.GetForegroundWindow(), panelHwnd);
        AttachPanelEvents(_panel);

        _hotkey = new HotkeyService(_panel);
        _hotkey.Pressed += HandleFlipAction;

        var gesture = HotkeyGesture.Default;
        if (HotkeyGesture.TryParse(_settings.Hotkey, out var parsed, out var parseError) && parsed is not null)
        {
            gesture = parsed;
        }
        else
        {
            warnings.Add($"Недійсна гаряча клавіша «{_settings.Hotkey}»: {parseError} Застосовано {gesture.Format()}.");
            _settings.Hotkey = gesture.Format();
        }

        if (!_hotkey.TryRegister(gesture, out var hotkeyError))
        {
            warnings.Add(hotkeyError ?? "Не вдалося зареєструвати гарячу клавішу.");
        }

        _panel.SetAutoHideMode(_settings.Panel.AutoHideTop);
        _panel.ShowDock();

        // Replace-taskbar mode: resume it if it was on, or undo a forced auto-hide left behind by a crash.
        if (_settings.Panel.ReplaceTaskbar)
        {
            SetReplaceMode(true, announce: false, resume: true);
        }
        else if (_settings.Panel.NativeTaskbarForcedAutoHide)
        {
            NativeTaskbar.SetAutoHide(false);
            _settings.Panel.NativeTaskbarForcedAutoHide = false;
            SaveSettings();
        }

        _tracker = new WindowTracker();
        _tracker.Updated += OnRunningUpdated;
        _tracker.Start();

        _taskbarWatcher = new TaskbarWatcher(Dispatcher);
        if (_taskbarWatcher.IsActive)
        {
            _taskbarWatcher.DoubleClicked += ToggleReplaceTaskbar;
        }

        _taskbarPeekTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _taskbarPeekTimer.Tick += (_, _) => PollNativeTaskbarPeek();
        if (_replaceTaskbar)
        {
            // The persisted replace mode was resumed above, before this timer existed.
            _taskbarPeekTimer.Start();
        }

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(80) };
        _autoHideTimer.Tick += (_, _) => UpdateTopAutoHide();
        ApplyTopAutoHideMode();

        _tray.SetPanelVisible(!_userHidden);
        _tray.SetReplaceModeChecked(_replaceTaskbar);
        _tray.SetAutostartState(SafeAutostartEnabled());
        UpdatePanelActive();

        foreach (var warning in warnings)
        {
            AppLog.Error("Попередження запуску: " + warning);
        }

        if (warnings.Count > 0)
        {
            var text = warnings[0] + (warnings.Count > 1 ? $" (ще попереджень: {warnings.Count - 1})" : string.Empty);
            if (text.Length > 250)
            {
                text = text[..247] + "…";
            }

            _tray.ShowBalloon(text, System.Windows.Forms.ToolTipIcon.Warning);
        }

        if (_freshSettings)
        {
            _ = SeedDefaultsAsync();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        RestoreNativeTaskbarForExit();
        _autoHideTimer?.Stop();
        _autoHideTimer = null;
        _taskbarPeekTimer?.Stop();
        _taskbarPeekTimer = null;
        _taskbarWatcher?.Dispose();
        _taskbarWatcher = null;
        _tracker?.Dispose();
        _tracker = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _tray?.Dispose();
        _tray = null;
        _singleInstance?.Dispose();
        _singleInstance = null;
        _hardware?.Dispose();
        _hardware = null;
        base.OnExit(e);
    }

    /// <summary>Relaunches FlipDock elevated (UAC prompt) so CPU temperature and motherboard fan sensors become readable.</summary>
    private void RestartElevated()
    {
        if (_exiting)
        {
            return;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = "--takeover",
            });
            AppLog.Info("Запит на перезапуск FlipDock від імені адміністратора");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            AppLog.Info("Користувач скасував запит UAC");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося перезапустити від імені адміністратора", ex);
            _tray?.ShowBalloon("Не вдалося запустити від імені адміністратора: " + ex.Message,
                System.Windows.Forms.ToolTipIcon.Warning);
        }
    }

    // ---------- Windows belonging to the panel ----------

    private void AttachPanelEvents(PanelWindow window)
    {
        window.SettingsRequested += OpenSettings;
        window.ExitRequested += ExitApplication;
        window.UserHideRequested = hidden => SetUserHidden(hidden);
        window.FlipGesture += FlipAll;
        window.DockedVisibilityChanged += UpdatePanelActive;
        window.ReplaceModeRequested += ToggleReplaceTaskbar;
        window.AutoHideToggleRequested += ToggleTopAutoHide;
        window.ReplaceModeEnabled = _replaceTaskbar;
        window.AutoHideChecked = _settings.Panel.AutoHideTop;
    }

    /// <summary>Every FlipDock bar owns its view model; widgets run while their own bar is visible.</summary>
    private void UpdatePanelActive()
    {
        _panelVm?.SetPanelActive(_panel?.IsDockedVisible ?? false);
        _bottomVm?.SetPanelActive(_bottomDock?.IsDockedVisible ?? false);
    }

    /// <summary>Builds a panel view model bound to one bar (top or bottom) so open windows can be split between bars.</summary>
    private PanelViewModel CreatePanelViewModel(DockEdge side)
    {
        var vm = new PanelViewModel(
            _settings,
            new LaunchService(),
            _icons!,
            CreateWidget,
            path => _catalog?.FromFile(path)?.ToPinnedApp(),
            SaveSettings,
            side,
            RecordLaunchOrigin);
        vm.PinnedAppsChanged += () =>
        {
            if (!ReferenceEquals(vm, _panelVm))
            {
                _panelVm?.RefreshItems();
            }

            if (!ReferenceEquals(vm, _bottomVm))
            {
                _bottomVm?.RefreshItems();
            }
        };
        return vm;
    }

    // ---------- Open windows split between the top bar and the bottom dock ----------

    /// <summary>Remembers which bar launched a pinned app (by pinned id == running group key) and reassigns open windows.</summary>
    private void RecordLaunchOrigin(string groupKey, DockEdge side)
    {
        if (string.IsNullOrWhiteSpace(groupKey))
        {
            return;
        }

        _launchOrigins[groupKey] = (side == DockEdge.Top ? BarSide.Top : BarSide.Bottom, Environment.TickCount64);
        AppLog.Info($"Запуск із панелі: {groupKey} → {(side == DockEdge.Top ? "верхня" : "нижня")}");
        if (_bottomDock is not null)
        {
            RefreshBarRunning();
        }
    }

    private void RefreshBarRunning()
    {
        OnRunningUpdated(_lastGroups, _lastForeground);
    }

    private void OnRunningUpdated(IReadOnlyList<RunningWindowGroup> groups, IntPtr foreground)
    {
        _lastGroups = groups;
        _lastForeground = foreground;
        PurgeLaunchOrigins(groups);

        var separate = _settings.Panel.SeparateRunning && _bottomDock is not null;
        var origins = new Dictionary<string, BarSide>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _launchOrigins)
        {
            origins[pair.Key] = pair.Value.Side;
        }

        _panelVm?.RefreshRunning(RunningAssignment.ForBar(groups, origins, BarSide.Top, separate), foreground);
        _bottomVm?.RefreshRunning(RunningAssignment.ForBar(groups, origins, BarSide.Bottom, separate), foreground);
        _panel?.RefreshFullscreenState();
        _bottomDock?.RefreshFullscreenState();
    }

    /// <summary>Forgets launch origins of apps without open windows for a while, so a later external launch defaults to the bottom dock.</summary>
    private void PurgeLaunchOrigins(IReadOnlyList<RunningWindowGroup> groups)
    {
        if (_launchOrigins.Count == 0)
        {
            return;
        }

        var running = new HashSet<string>(groups.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
        var now = Environment.TickCount64;
        foreach (var key in _launchOrigins.Keys.ToList())
        {
            if (!running.Contains(key) && now - _launchOrigins[key].At > 20000)
            {
                _launchOrigins.Remove(key);
            }
        }
    }

    private void SetUserHidden(bool hidden)
    {
        if (_userHidden == hidden)
        {
            return;
        }

        _userHidden = hidden;
        if (hidden)
        {
            _panel?.SetPeekVisible(false);
            _autoHideHideAt = 0;
        }

        _panel?.SetUserHidden(hidden);
        _bottomDock?.SetUserHidden(hidden);
        if (!hidden && _settings.Panel.AutoHideTop)
        {
            // An explicit "show" (tray / hotkey) reveals the auto-hidden bar and keeps it until the cursor visits it.
            _panel?.SetPeekVisible(true);
            _autoHideSticky = true;
            _autoHideHideAt = 0;
        }

        _tray?.SetPanelVisible(!hidden);
    }

    /// <summary>Hotkey and tray "flip": reveal hidden bars first, then flip every visible bar in sync.</summary>
    private void HandleFlipAction()
    {
        if (_exiting || _panel is null)
        {
            return;
        }

        if (_userHidden)
        {
            SetUserHidden(false);
            return;
        }

        if (_settings.Panel.AutoHideTop && !_panel.IsDockedVisible)
        {
            // Retracted auto-hide bar: the first hotkey press reveals it (and keeps it until the cursor visits it); subsequent presses flip.
            _panel.SetPeekVisible(true);
            _autoHideSticky = true;
            _autoHideHideAt = 0;
            return;
        }

        if (!_panel.IsDockedVisible)
        {
            return; // hidden by a full-screen app
        }

        FlipAll();
    }

    private void FlipAll()
    {
        if (_userHidden || _exiting)
        {
            return;
        }

        // Both bars have their own view model; a hidden bar (auto-hide retracted) switches instantly so it stays in sync.
        var target = 1 - (_panelVm?.ActiveFace ?? 0);
        if (_panel is { IsDockedVisible: true })
        {
            _panel.BeginFlip();
        }
        else
        {
            _panelVm?.SetActiveFace(target);
        }

        if (_bottomDock is not null)
        {
            if (_bottomDock.IsDockedVisible)
            {
                _bottomDock.BeginFlip();
            }
            else
            {
                _bottomVm?.SetActiveFace(target);
            }
        }
    }

    // ---------- Replace the native taskbar ----------

    private void ToggleReplaceTaskbar()
    {
        if (_exiting)
        {
            return;
        }

        SetReplaceMode(!_replaceTaskbar, announce: true, resume: false);
    }

    private void SetReplaceMode(bool enable, bool announce, bool resume = false)
    {
        if (_replaceTaskbar == enable)
        {
            _tray?.SetReplaceModeChecked(enable);
            return;
        }

        if (enable)
        {
            _replaceTaskbar = true;
            // When resuming the persisted mode after a restart, keep the originally remembered state;
            // the native taskbar may already be auto-hidden by us (crash) or restored (normal exit).
            var originalAutoHide = resume
                ? _settings.Panel.NativeTaskbarWasAutoHide
                : SafeIsNativeTaskbarAutoHide();
            _settings.Panel.ReplaceTaskbar = true;
            _settings.Panel.NativeTaskbarWasAutoHide = originalAutoHide;
            if (!originalAutoHide)
            {
                if (!resume || !SafeIsNativeTaskbarAutoHide())
                {
                    NativeTaskbar.SetAutoHide(true);
                }

                _settings.Panel.NativeTaskbarForcedAutoHide = true;
            }
            else
            {
                _settings.Panel.NativeTaskbarForcedAutoHide = false;
            }

            SaveSettings();
            _panel?.SetReplaceModeEnabled(true);
            _tray?.SetReplaceModeChecked(true);
            _nativePeekDemoted = false;
            EnsureBottomDock();
            _taskbarPeekTimer?.Start();
            AppLog.Info("Режим заміни панелі завдань увімкнено");
            if (announce)
            {
                _tray?.ShowBalloon(
                    "FlipDock замінив нижню панель завдань. Наведіть курсор на нижній край, щоб побачити рідну панель, або двічі клацніть по ній, щоб повернути її.");
            }
        }
        else
        {
            _replaceTaskbar = false;
            _taskbarPeekTimer?.Stop();
            _nativePeekDemoted = false;
            CloseBottomDock();
            if (_settings.Panel.NativeTaskbarForcedAutoHide)
            {
                NativeTaskbar.SetAutoHide(false);
            }

            _settings.Panel.NativeTaskbarForcedAutoHide = false;
            _settings.Panel.ReplaceTaskbar = false;
            SaveSettings();
            _panel?.SetReplaceModeEnabled(false);
            _tray?.SetReplaceModeChecked(false);
            UpdatePanelActive();
            AppLog.Info("Режим заміни панелі завдань вимкнено");
            if (announce)
            {
                _tray?.ShowBalloon("Рідну панель завдань повернено.");
            }
        }
    }

    private void EnsureBottomDock()
    {
        if (_bottomDock is not null || _panelVm is null || _store is null || _exiting)
        {
            return;
        }

        _bottomVm = CreatePanelViewModel(DockEdge.Bottom);
        var dock = new PanelWindow(_bottomVm, _settings, DockEdge.Bottom);
        var hwnd = new WindowInteropHelper(dock).Handle;
        dock.FullscreenQuery = () => FullscreenDetector.IsFullscreen(Native.GetForegroundWindow(), hwnd);
        _bottomDock = dock;
        AttachPanelEvents(dock);
        dock.SetUserHidden(_userHidden);
        dock.ShowDock();
        UpdatePanelActive();
        RefreshBarRunning();
    }

    private void CloseBottomDock()
    {
        var dock = _bottomDock;
        _bottomDock = null;
        if (dock is null)
        {
            return;
        }

        dock.SettingsRequested -= OpenSettings;
        dock.ExitRequested -= ExitApplication;
        dock.FlipGesture -= FlipAll;
        dock.DockedVisibilityChanged -= UpdatePanelActive;
        dock.ReplaceModeRequested -= ToggleReplaceTaskbar;
        dock.AutoHideToggleRequested -= ToggleTopAutoHide;
        dock.UserHideRequested = null;
        dock.AllowClose();
        dock.Close();
        _bottomVm?.DisposeWidgets();
        _bottomVm = null;
        RefreshBarRunning();
    }

    // ---------- Auto-hide of the top bar ----------

    private void ToggleTopAutoHide()
    {
        if (_exiting)
        {
            return;
        }

        _settings.Panel.AutoHideTop = !_settings.Panel.AutoHideTop;
        SaveSettings();
        ApplyTopAutoHideMode();
        AppLog.Info(_settings.Panel.AutoHideTop
            ? "Автоприховування верхньої панелі увімкнено"
            : "Автоприховування верхньої панелі вимкнено");
        _tray?.ShowBalloon(_settings.Panel.AutoHideTop
            ? "Автоприховування увімкнено: наведіть курсор на верхній край екрана, щоб показати панель."
            : "Автоприховування вимкнено: панель знову закріплена зверху.");
    }

    private void ApplyTopAutoHideMode()
    {
        var enabled = _settings.Panel.AutoHideTop;
        _panel?.SetAutoHideMode(enabled);
        _panel?.SetAutoHideChecked(enabled);
        _bottomDock?.SetAutoHideChecked(enabled);
        _tray?.SetAutoHideChecked(enabled);

        if (enabled && !_exiting && _panel is not null)
        {
            _autoHideHideAt = 0;
            _autoHideSticky = false;
            _autoHideTimer?.Start();
            UpdateTopAutoHide();
        }
        else
        {
            _autoHideTimer?.Stop();
            _autoHideHideAt = 0;
            _autoHideSticky = false;
        }
    }

    /// <summary>
    /// Polls the cursor while auto-hide is enabled: reveals the top bar when the cursor touches the top
    /// edge of the primary monitor and retracts it after a short grace period once the cursor leaves
    /// (never while a menu or popup holds mouse capture).
    /// </summary>
    private void UpdateTopAutoHide()
    {
        if (_exiting || _panel is null || !_settings.Panel.AutoHideTop || _userHidden)
        {
            return;
        }

        if (!Native.GetCursorPos(out var point))
        {
            return;
        }

        var screenWidth = Native.GetSystemMetrics(0); // SM_CXSCREEN
        var onPrimary = point.X >= 0 && point.X < screenWidth;

        if (!_panel.IsDockedVisible)
        {
            _autoHideSticky = false;
            if (onPrimary && point.Y >= 0 && point.Y <= AutoHideHotZonePx)
            {
                _panel.SetPeekVisible(true);
                _autoHideHideAt = 0;
            }

            return;
        }

        var panelBottom = PanelBottomPx(_panel);
        var inside = onPrimary && point.Y >= 0 && point.Y <= panelBottom;
        if (inside)
        {
            // The cursor reached the revealed bar; from now on normal "leave to hide" applies.
            _autoHideSticky = false;
            _autoHideHideAt = 0;
            return;
        }

        if (_autoHideSticky || PopupsOpen())
        {
            _autoHideHideAt = 0;
            return;
        }

        var now = Environment.TickCount64;
        if (_autoHideHideAt == 0)
        {
            _autoHideHideAt = now + AutoHideGraceMs;
            return;
        }

        if (now >= _autoHideHideAt)
        {
            _autoHideHideAt = 0;
            _panel.SetPeekVisible(false);
        }
    }

    /// <summary>True while one of FlipDock's own popups (context menu, window list, calendar) is open.</summary>
    private bool PopupsOpen()
    {
        if ((_panel?.HasOpenMenu ?? false) || (_bottomDock?.HasOpenMenu ?? false))
        {
            return true;
        }

        return AnyCalendarOpen(_panelVm) || AnyCalendarOpen(_bottomVm);
    }

    private static bool AnyCalendarOpen(PanelViewModel? vm)
    {
        if (vm is null)
        {
            return false;
        }

        foreach (var face in vm.Faces)
        {
            foreach (var widget in face.Widgets)
            {
                if (widget is ClockWidgetViewModel { IsCalendarOpen: true })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int PanelBottomPx(PanelWindow panel)
    {
        var hwnd = new WindowInteropHelper(panel).Handle;
        if (hwnd != IntPtr.Zero && Native.GetWindowRect(hwnd, out var rect))
        {
            return rect.Bottom;
        }

        return 52;
    }

    /// <summary>
    /// While the native taskbar peeks up from the bottom edge (auto-hide), keep the FlipDock bottom
    /// dock below it in z-order so the native taskbar is visible and clickable; when it slides away,
    /// put the dock back on top.
    /// </summary>
    private void PollNativeTaskbarPeek()
    {
        var dock = _bottomDock;
        if (dock is null || _exiting)
        {
            return;
        }

        bool shown;
        try
        {
            shown = NativeTaskbar.IsNativeTaskbarShown();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return;
        }

        var dockHwnd = new WindowInteropHelper(dock).Handle;
        if (dockHwnd == IntPtr.Zero)
        {
            return;
        }

        var flags = Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate;
        if (shown)
        {
            var nativeHwnd = Native.FindWindow("Shell_TrayWnd", null);
            if (nativeHwnd != IntPtr.Zero)
            {
                Native.SetWindowPos(dockHwnd, nativeHwnd, 0, 0, 0, 0, flags);
                _nativePeekDemoted = true;
            }
        }
        else if (_nativePeekDemoted)
        {
            Native.SetWindowPos(dockHwnd, Native.HwndTopmost, 0, 0, 0, 0, flags);
            _nativePeekDemoted = false;
        }
    }

    private static bool SafeIsNativeTaskbarAutoHide()
    {
        try
        {
            return NativeTaskbar.IsAutoHide();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Читання стану рідної панелі завдань", ex);
            return false;
        }
    }

    /// <summary>While FlipDock is not running the user gets the native taskbar back; the saved replace mode returns on next start.</summary>
    private void RestoreNativeTaskbarForExit()
    {
        if (!_replaceTaskbar || !_settings.Panel.NativeTaskbarForcedAutoHide)
        {
            return;
        }

        try
        {
            NativeTaskbar.SetAutoHide(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося повернути рідну панель завдань", ex);
        }

        _settings.Panel.NativeTaskbarForcedAutoHide = false;
        SaveSettings();
    }

    // ---------- Settings / widgets / seeding ----------

    private WidgetViewModelBase? CreateWidget(WidgetConfig config) => config.Type switch
    {
        WidgetTypes.Clock => new ClockWidgetViewModel(),
        WidgetTypes.System => new SystemWidgetViewModel(_hardware!, _fps!),
        WidgetTypes.Fans => new FansWidgetViewModel(_hardware!),
        _ => null,
    };

    private void SaveSettings()
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Error("Не вдалося зберегти налаштування", ex);
            _panel?.ShowError($"Не вдалося зберегти налаштування: {ex.Message}");
        }
    }

    private static readonly string[] PreferredApps =
    [
        "Блокнот", "Notepad", "Калькулятор", "Calculator", "Налаштування", "Settings", "Провідник",
        "Термінал", "Terminal", "Google Chrome", "Chrome", "Microsoft Edge", "Firefox", "Visual Studio Code",
        "Код", "Paint", "Фотографії", "Photos", "Медіапрогравач", "Steam", "Telegram", "Discord",
        "Spotify", "Word", "Excel", "Outlook", "Snipping Tool", "Засіб захоплення фрагментів",
    ];

    private static int PreferredRank(string name)
    {
        for (var i = 0; i < PreferredApps.Length; i++)
        {
            if (name.Contains(PreferredApps[i], StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return PreferredApps.Length;
    }

    /// <summary>First run only: pin a handful of real Start Menu apps on both faces so the bar is not empty.</summary>
    private async Task SeedDefaultsAsync()
    {
        try
        {
            if (_catalog is null || _seeded)
            {
                return;
            }

            var catalog = await _catalog.LoadAsync();
            _seeded = true;
            if (_exiting || _settings.Faces.Any(f => f.PinnedApps.Count > 0))
            {
                return;
            }

            var apps = catalog
                .Where(a => !string.IsNullOrWhiteSpace(a.Name))
                .OrderBy(a => PreferredRank(a.Name))
                .ThenBy(a => a.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("uk-UA"), true))
                .ToList();
            if (apps.Count == 0)
            {
                return;
            }

            FillFace(_settings.Faces[0], apps, skip: 0, take: 8);
            FillFace(_settings.Faces[1], apps, skip: 8, take: 6);
            SaveSettings();
            _panelVm?.ApplySettings(_settings);
            _bottomVm?.ApplySettings(_settings);
            AppLog.Info($"Стартові програми закріплено: сторона 1 — {_settings.Faces[0].PinnedApps.Count}, сторона 2 — {_settings.Faces[1].PinnedApps.Count}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося заповнити стартові програми", ex);
        }
    }

    private static void FillFace(FaceConfig face, IReadOnlyList<CatalogApp> apps, int skip, int take)
    {
        foreach (var app in apps.Skip(skip).Take(take))
        {
            var pinned = app.ToPinnedApp();
            SettingsNormalizer.NormalizePinnedApp(pinned);
            if (face.PinnedApps.Any(p => string.Equals(p.Id, pinned.Id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            face.PinnedApps.Add(pinned);
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        if (_store is null || _catalog is null)
        {
            return;
        }

        var window = new SettingsWindow(
            _settings,
            _catalog,
            ApplySettingsFromWindow,
            SafeAutostartEnabled,
            SetAutostart);
        _settingsWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, window))
            {
                _settingsWindow = null;
            }

            _tray?.SetPanelVisible(!_userHidden);
        };
        window.Show();
        window.Activate();
    }

    /// <summary>Validates and applies settings saved from the settings window, rolling the hotkey back on failure.</summary>
    private string? ApplySettingsFromWindow(AppSettings next)
    {
        if (_hotkey is null || _store is null)
        {
            return "Служби налаштувань недоступні.";
        }

        next.ActiveFace = _panelVm?.ActiveFace ?? _settings.ActiveFace;
        if (!HotkeyGesture.TryParse(next.Hotkey, out var gesture, out var parseError) || gesture is null)
        {
            return parseError ?? "Некоректна гаряча комбінація.";
        }

        var previousGesture = _hotkey.Current;
        var hotkeyChanged = !Equals(previousGesture, gesture);
        if (hotkeyChanged && !_hotkey.TryRegister(gesture, out var hotkeyError))
        {
            return hotkeyError ?? "Не вдалося зареєструвати гарячу клавішу.";
        }

        try
        {
            _store.Save(next);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (hotkeyChanged)
            {
                if (previousGesture is null)
                {
                    _hotkey.Unregister();
                }
                else
                {
                    _hotkey.TryRegister(previousGesture, out _);
                }
            }

            return $"Не вдалося зберегти налаштування: {ex.Message}";
        }

        _settings = next;
        _panelVm?.ApplySettings(_settings);
        _bottomVm?.ApplySettings(_settings);
        _panel?.UpdateSettings(_settings);
        _bottomDock?.UpdateSettings(_settings);
        try
        {
            _theme?.Apply(_settings.Theme);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error("Тема", ex);
            return $"Налаштування збережено, але тему не застосовано: {ex.Message}";
        }

        if (_settings.Panel.ReplaceTaskbar != _replaceTaskbar)
        {
            SetReplaceMode(_settings.Panel.ReplaceTaskbar, announce: false, resume: false);
        }

        ApplyTopAutoHideMode();
        RefreshBarRunning();
        return null;
    }

    private bool SafeAutostartEnabled()
    {
        try
        {
            return StartupRegistration.IsEnabled();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Читання автозапуску", ex);
            return false;
        }
    }

    private string? SetAutostart(bool enable)
    {
        try
        {
            if (enable)
            {
                StartupRegistration.Enable();
            }
            else
            {
                StartupRegistration.Disable();
            }

            _tray?.SetAutostartState(SafeAutostartEnabled());
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Зміна автозапуску", ex);
            return $"Не вдалося змінити автозапуск: {ex.Message}";
        }
    }

    private void ToggleAutostartFromTray()
    {
        var next = !SafeAutostartEnabled();
        var error = SetAutostart(next);
        if (error is not null)
        {
            _tray?.ShowBalloon(error, System.Windows.Forms.ToolTipIcon.Warning);
            return;
        }

        _tray?.ShowBalloon(next ? "Автозапуск увімкнено." : "Автозапуск вимкнено.");
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        AppLog.Info("Вихід FlipDock");

        RestoreNativeTaskbarForExit();
        _autoHideTimer?.Stop();

        var settingsWindow = _settingsWindow;
        _settingsWindow = null;
        settingsWindow?.Close();

        var bottom = _bottomDock;
        _bottomDock = null;
        if (bottom is not null)
        {
            bottom.SettingsRequested -= OpenSettings;
            bottom.ExitRequested -= ExitApplication;
            bottom.FlipGesture -= FlipAll;
            bottom.DockedVisibilityChanged -= UpdatePanelActive;
            bottom.ReplaceModeRequested -= ToggleReplaceTaskbar;
            bottom.AutoHideToggleRequested -= ToggleTopAutoHide;
            bottom.AllowClose();
            bottom.Close();
            _bottomVm?.DisposeWidgets();
            _bottomVm = null;
        }

        var panel = _panel;
        _panel = null;
        if (panel is not null)
        {
            panel.SettingsRequested -= OpenSettings;
            panel.ExitRequested -= ExitApplication;
            panel.FlipGesture -= FlipAll;
            panel.DockedVisibilityChanged -= UpdatePanelActive;
            panel.ReplaceModeRequested -= ToggleReplaceTaskbar;
            panel.AutoHideToggleRequested -= ToggleTopAutoHide;
            panel.AllowClose();
            panel.Close();
        }

        Shutdown();
    }
}
