using System.IO;
using System.Windows;
using System.Windows.Interop;
using FlipDock.App.Services;
using FlipDock.App.ViewModels;
using FlipDock.Core.Apps;
using FlipDock.Core.Input;
using FlipDock.Core.Settings;
using FlipDock.Core.Widgets;

namespace FlipDock.App;

public partial class App : Application
{
    private SingleInstance? _singleInstance;
    private SettingsStore? _store;
    private AppSettings _settings = new();
    private ThemeService? _theme;
    private IconService? _icons;
    private AppCatalogService? _catalog;
    private PanelViewModel? _panelVm;
    private PanelWindow? _panel;
    private WindowTracker? _tracker;
    private HotkeyService? _hotkey;
    private TrayService? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _freshSettings;
    private bool _seeded;
    private bool _exiting;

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

        _singleInstance = new SingleInstance("FlipDock");
        if (!_singleInstance.IsFirstInstance)
        {
            _singleInstance.SignalExisting();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _singleInstance.Activated += () => Dispatcher.BeginInvoke(new Action(OpenSettings));
        AppLog.Info("Старт FlipDock");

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

        _panelVm = new PanelViewModel(
            _settings,
            new LaunchService(),
            _icons,
            CreateWidget,
            SaveSettings);
        _panelVm.ErrorOccurred += message => _panel?.ShowError(message);

        _tray = new TrayService();
        _tray.ShowHideRequested += () => _panel?.SetUserHidden(!_panel.IsUserHidden);
        _tray.FlipRequested += () => _panel?.ToggleFlipOrShow();
        _tray.SettingsRequested += OpenSettings;
        _tray.AutostartRequested += () => Dispatcher.BeginInvoke(new Action(ToggleAutostartFromTray));
        _tray.ExitRequested += ExitApplication;

        _panel = new PanelWindow(_panelVm, _settings);
        var panelHwnd = new WindowInteropHelper(_panel).Handle;
        _panel.FullscreenQuery = () => FullscreenDetector.IsFullscreen(Native.GetForegroundWindow(), panelHwnd);
        _panel.SettingsRequested += OpenSettings;
        _panel.ExitRequested += ExitApplication;
        _panel.UserVisibilityChanged += () => _tray?.SetPanelVisible(!_panel.IsUserHidden);

        _hotkey = new HotkeyService(_panel);
        _hotkey.Pressed += () => _panel?.ToggleFlipOrShow();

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

        _panel.ShowDock();

        _tracker = new WindowTracker();
        _tracker.Updated += (groups, foreground) =>
        {
            _panelVm.RefreshRunning(groups, foreground);
            _panel?.RefreshFullscreenState();
        };
        _tracker.Start();

        _tray.SetPanelVisible(!_panel.IsUserHidden);
        _tray.SetAutostartState(SafeAutostartEnabled());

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
        _tracker?.Dispose();
        _tracker = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _tray?.Dispose();
        _tray = null;
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }

    private WidgetViewModelBase? CreateWidget(WidgetConfig config) => config.Type switch
    {
        WidgetTypes.Clock => new ClockWidgetViewModel(),
        WidgetTypes.System => new SystemWidgetViewModel(),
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

            _tray?.SetPanelVisible(_panel is null || !_panel.IsUserHidden);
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
        _panel?.UpdateSettings(_settings);
        try
        {
            _theme?.Apply(_settings.Theme);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error("Тема", ex);
            return $"Налаштування збережено, але тему не застосовано: {ex.Message}";
        }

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

        var settingsWindow = _settingsWindow;
        _settingsWindow = null;
        settingsWindow?.Close();

        var panel = _panel;
        _panel = null;
        if (panel is not null)
        {
            panel.AllowClose();
            panel.Close();
        }

        Shutdown();
    }
}
