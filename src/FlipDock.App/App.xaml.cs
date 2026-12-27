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
using FlipDock.Core.Localization;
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
    private PanelWindow? _panel;
    private IReadOnlyList<RunningWindowGroup> _lastGroups = [];
    private IntPtr _lastForeground;
    private WindowTracker? _tracker;
    private HotkeyService? _hotkey;
    private TrayService? _tray;
    private DispatcherTimer? _autoHideTimer;
    private long _autoHideHideAt;
    private bool _autoHideSticky;
    private SettingsWindow? _settingsWindow;
    private bool _freshSettings;
    private bool _seeded;
    private bool _exiting;
    private bool _userHidden;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Необроблена помилка інтерфейсу", args.Exception);
            args.Handled = true;
            _tray?.ShowBalloon(Loc.T("Сталася помилка. Подробиці в журналі app.log."),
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
        Loc.SetLanguage(_settings.Language);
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
            warnings.Add(Loc.T("Не вдалося застосувати тему: {0}", ex.Message));
            AppLog.Error("Тема", ex);
        }

        _icons = new IconService();
        _catalog = new AppCatalogService();
        _hardware = new HardwareMonitorService();
        _fps = new FpsProvider();

        _panelVm = CreatePanelViewModel();

        _tray = new TrayService();
        _tray.SetElevated(ElevationHelper.IsElevated());
        _tray.ShowHideRequested += () => SetUserHidden(!_userHidden);
        _tray.FlipRequested += HandleFlipAction;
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
            warnings.Add(Loc.T("Недійсна гаряча клавіша «{0}»: {1} Застосовано {2}.", _settings.Hotkey, parseError, gesture.Format()));
            _settings.Hotkey = gesture.Format();
        }

        if (!_hotkey.TryRegister(gesture, out var hotkeyError))
        {
            warnings.Add(hotkeyError ?? Loc.T("Не вдалося зареєструвати гарячу клавішу."));
        }

        _panel.SetAutoHideMode(_settings.Panel.AutoHideTop);
        _panel.ShowDock();

        // The bottom dock/taskbar-replacement feature was removed: restore the native taskbar if an
        // older version left it auto-hidden, and clear legacy mode flags.
        if (_settings.Panel.NativeTaskbarForcedAutoHide)
        {
            try
            {
                NativeTaskbar.SetAutoHide(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("Не вдалося повернути рідну панель завдань", ex);
            }
        }

        if (_settings.Panel.ReplaceTaskbar || _settings.Panel.NativeTaskbarForcedAutoHide || _settings.Panel.NativeTaskbarWasAutoHide)
        {
            _settings.Panel.ReplaceTaskbar = false;
            _settings.Panel.NativeTaskbarForcedAutoHide = false;
            _settings.Panel.NativeTaskbarWasAutoHide = false;
            SaveSettings();
            AppLog.Info("Режим заміни панелі завдань вимкнено: лишилась тільки верхня панель");
        }

        _tracker = new WindowTracker();
        _tracker.Updated += OnRunningUpdated;
        _tracker.Start();

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(80) };
        _autoHideTimer.Tick += (_, _) => UpdateTopAutoHide();
        ApplyTopAutoHideMode();

        _tray.SetPanelVisible(!_userHidden);
        _tray.SetAutostartState(SafeAutostartEnabled());
        UpdatePanelActive();

        foreach (var warning in warnings)
        {
            AppLog.Error("Попередження запуску: " + warning);
        }

        if (warnings.Count > 0)
        {
            var text = warnings[0] + (warnings.Count > 1 ? Loc.T(" (ще попереджень: {0})", warnings.Count - 1) : string.Empty);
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
        _autoHideTimer?.Stop();
        _autoHideTimer = null;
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
            _tray?.ShowBalloon(Loc.T("Не вдалося запустити від імені адміністратора: {0}", ex.Message),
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
        window.AutoHideToggleRequested += ToggleTopAutoHide;
        window.AutoHideChecked = _settings.Panel.AutoHideTop;
    }

    /// <summary>The top bar owns its view model; widgets run while the bar is visible.</summary>
    private void UpdatePanelActive()
    {
        _panelVm?.SetPanelActive(_panel?.IsDockedVisible ?? false);
    }

    /// <summary>Builds the top panel view model.</summary>
    private PanelViewModel CreatePanelViewModel() =>
        new(
            _settings,
            new LaunchService(),
            _icons!,
            CreateWidget,
            path => _catalog?.FromFile(path)?.ToPinnedApp(),
            SaveSettings);

    private void RefreshBarRunning()
    {
        OnRunningUpdated(_lastGroups, _lastForeground);
    }

    private void OnRunningUpdated(IReadOnlyList<RunningWindowGroup> groups, IntPtr foreground)
    {
        _lastGroups = groups;
        _lastForeground = foreground;
        _panelVm?.RefreshRunning(groups, foreground);
        _panel?.RefreshFullscreenState();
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

        // A hidden bar (auto-hide retracted) switches instantly so it stays in sync.
        var target = 1 - (_panelVm?.ActiveFace ?? 0);
        if (_panel is { IsDockedVisible: true })
        {
            _panel.BeginFlip();
        }
        else
        {
            _panelVm?.SetActiveFace(target);
        }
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
            ? Loc.T("Автоприховування увімкнено: наведіть курсор на верхній край екрана, щоб показати панель.")
            : Loc.T("Автоприховування вимкнено: панель знову закріплена зверху."));
    }

    private void ApplyTopAutoHideMode()
    {
        var enabled = _settings.Panel.AutoHideTop;
        _panel?.SetAutoHideMode(enabled);
        _panel?.SetAutoHideChecked(enabled);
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
        if (_exiting || _panel is null)
        {
            return;
        }

        if (PanelWindow.ShouldRevealAutoHideForDesktop(
                FullscreenDetector.IsDesktop(Native.GetForegroundWindow()),
                _settings.Panel.AutoHideTop,
                _userHidden))
        {
            // Back on the desktop (for example after closing a full-screen app): show the bar and keep it visible.
            _autoHideHideAt = 0;
            _panel.SetPeekVisible(true);
            return;
        }

        if (!_settings.Panel.AutoHideTop || _userHidden)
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
        if (_panel?.HasOpenMenu ?? false)
        {
            return true;
        }

        return AnyCalendarOpen(_panelVm);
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
            _panel?.ShowError(Loc.T("Не вдалося зберегти налаштування: {0}", ex.Message));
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
            return Loc.T("Служби налаштувань недоступні.");
        }

        next.ActiveFace = _panelVm?.ActiveFace ?? _settings.ActiveFace;
        if (!HotkeyGesture.TryParse(next.Hotkey, out var gesture, out var parseError) || gesture is null)
        {
            return parseError ?? Loc.T("Некоректна гаряча комбінація.");
        }

        var previousGesture = _hotkey.Current;
        var hotkeyChanged = !Equals(previousGesture, gesture);
        if (hotkeyChanged && !_hotkey.TryRegister(gesture, out var hotkeyError))
        {
            return hotkeyError ?? Loc.T("Не вдалося зареєструвати гарячу клавішу.");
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

            return Loc.T("Не вдалося зберегти налаштування: {0}", ex.Message);
        }

        Loc.SetLanguage(next.Language);
        _settings = next;
        _tray?.ApplyLanguage();
        _panelVm?.ApplySettings(_settings);
        _panel?.UpdateSettings(_settings);
        try
        {
            _theme?.Apply(_settings.Theme);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error("Тема", ex);
            return Loc.T("Налаштування збережено, але тему не застосовано: {0}", ex.Message);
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
            return Loc.T("Не вдалося змінити автозапуск: {0}", ex.Message);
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

        _tray?.ShowBalloon(Loc.T(next ? "Автозапуск увімкнено." : "Автозапуск вимкнено."));
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        AppLog.Info("Вихід FlipDock");

        _autoHideTimer?.Stop();

        var settingsWindow = _settingsWindow;
        _settingsWindow = null;
        settingsWindow?.Close();

        var panel = _panel;
        _panel = null;
        if (panel is not null)
        {
            panel.SettingsRequested -= OpenSettings;
            panel.ExitRequested -= ExitApplication;
            panel.FlipGesture -= FlipAll;
            panel.DockedVisibilityChanged -= UpdatePanelActive;
            panel.AutoHideToggleRequested -= ToggleTopAutoHide;
            panel.AllowClose();
            panel.Close();
        }

        Shutdown();
    }
}
