using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using FlipDock.App.Services;
using FlipDock.Core.Apps;
using FlipDock.Core.Localization;
using FlipDock.Core.Settings;
using FlipDock.Core.Windows;
using FlipDock.Core.Widgets;

namespace FlipDock.App.ViewModels;

/// <summary>
/// State of the whole bar: two faces with their pinned apps and widgets, the active face and the
/// current running-window groups. Pinned apps come from the face config; running groups are merged in.
/// </summary>
public sealed class PanelViewModel : ObservableObject
{
    private readonly LaunchService _launcher;
    private readonly IIconProvider _icons;
    private readonly Func<WidgetConfig, WidgetViewModelBase?> _widgetFactory;
    private readonly Func<string, PinnedApp?> _resolveFileApp;
    private readonly Action _saveRequested;
    private readonly DockEdge _side;
    private readonly Action<string, DockEdge>? _launchedFrom;
    private AppSettings _settings;
    private IReadOnlyList<RunningWindowGroup> _runningGroups = [];
    private FaceViewModel[] _faces = [];
    private int _activeFace;
    private IntPtr _foreground;
    private bool _panelActive;

    public PanelViewModel(
        AppSettings settings,
        LaunchService launcher,
        IIconProvider icons,
        Func<WidgetConfig, WidgetViewModelBase?> widgetFactory,
        Func<string, PinnedApp?> resolveFileApp,
        Action saveRequested,
        DockEdge side = DockEdge.Top,
        Action<string, DockEdge>? launchedFrom = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _widgetFactory = widgetFactory ?? throw new ArgumentNullException(nameof(widgetFactory));
        _resolveFileApp = resolveFileApp ?? throw new ArgumentNullException(nameof(resolveFileApp));
        _saveRequested = saveRequested ?? throw new ArgumentNullException(nameof(saveRequested));
        _side = side;
        _launchedFrom = launchedFrom;
        ApplySettings(settings);
    }

    public FaceViewModel[] Faces
    {
        get => _faces;
        private set
        {
            _faces = value;
            OnPropertyChanged();
        }
    }

    public int ActiveFace
    {
        get => _activeFace;
        private set
        {
            if (SetProperty(ref _activeFace, value))
            {
                OnPropertyChanged(nameof(ActiveFaceViewModel));
            }
        }
    }

    public FaceViewModel? ActiveFaceViewModel =>
        _faces.Length == 0 ? null : _faces[Math.Clamp(_activeFace, 0, _faces.Length - 1)];

    /// <summary>Visual style selected for this bar’s edge (top or bottom).</summary>
    public PanelVisualStyle VisualStyle =>
        _side == DockEdge.Top ? _settings.Panel.TopVisualStyle : _settings.Panel.BottomVisualStyle;

    public bool AnimateReorder => _settings.Panel.AnimateReorder;

    public bool AnimateLaunch => _settings.Panel.AnimateLaunch;

    public event Action<string>? ErrorOccurred;

    public event Action<BarItemViewModel, FrameworkElement?>? WindowListRequested;

    /// <summary>Raised after pinned apps were added, removed or reordered on this bar (other bars must refresh).</summary>
    public event Action? PinnedAppsChanged;

    /// <summary>Rebuilds faces and widgets from settings (after load or after the settings window saved).</summary>
    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var old in _faces)
        {
            old.DisposeWidgets();
        }

        _settings = settings;
        OnPropertyChanged(nameof(VisualStyle));
        var faces = new FaceViewModel[2];
        for (var i = 0; i < faces.Length; i++)
        {
            var config = settings.Faces[i];
            var face = new FaceViewModel(this, config);
            foreach (var widgetConfig in config.Widgets)
            {
                var widget = _widgetFactory(widgetConfig);
                if (widget is null)
                {
                    continue;
                }

                widget.SetActive(_panelActive);
                face.Widgets.Add(widget);
            }

            faces[i] = face;
        }

        _faces = faces;
        OnPropertyChanged(nameof(Faces));
        _activeFace = settings.ActiveFace == 1 ? 1 : 0;
        OnPropertyChanged(nameof(ActiveFace));
        OnPropertyChanged(nameof(ActiveFaceViewModel));
        RebuildItems();
    }

    /// <summary>Rebuilds the button lists from the current settings and running groups without recreating widgets.</summary>
    public void RefreshItems() => RebuildItems();

    /// <summary>Disposes widget view models of all faces (used when this bar is closed).</summary>
    public void DisposeWidgets()
    {
        foreach (var face in _faces)
        {
            face.DisposeWidgets();
        }
    }

    /// <summary>Switches the visible face. The window calls this at the midpoint of the flip animation.</summary>
    public void SetActiveFace(int face)
    {
        var target = face == 1 ? 1 : 0;
        if (target == _activeFace)
        {
            return;
        }

        _settings.ActiveFace = target;
        ActiveFace = target;
        SaveQuietly();
    }

    public void RefreshRunning(IReadOnlyList<RunningWindowGroup> groups, IntPtr foreground)
    {
        _runningGroups = groups;
        _foreground = foreground;
        RebuildItems();
    }

    public void SetPanelActive(bool active)
    {
        _panelActive = active;
        foreach (var face in _faces)
        {
            foreach (var widget in face.Widgets)
            {
                widget.SetActive(active);
            }
        }
    }

    public void ActivateItem(BarItemViewModel item, FrameworkElement? anchor, bool shift)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (shift && item.Model.Pinned is { } pinnedForShift)
        {
            LaunchPinned(pinnedForShift);
            return;
        }

        var group = item.Model.Group;
        if (group is null)
        {
            if (item.Model.Pinned is { } pinned)
            {
                LaunchPinned(pinned);
            }

            return;
        }

        if (group.Windows.Count > 1)
        {
            WindowListRequested?.Invoke(item, anchor);
            return;
        }

        var window = group.Windows[0].Handle;
        if (window == _foreground)
        {
            WindowActions.Minimize(window);
        }
        else
        {
            WindowActions.Activate(window);
        }
    }

    public void ActivateWindow(RunningWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Handle == Native.GetForegroundWindow())
        {
            WindowActions.Minimize(window.Handle);
        }
        else
        {
            WindowActions.Activate(window.Handle);
        }
    }

    public void LaunchNew(BarItemViewModel item)
    {
        if (item.Model.Pinned is { } pinned)
        {
            LaunchPinned(pinned);
        }
    }

    public void CloseItem(BarItemViewModel item)
    {
        if (item.Model.Group is not { } group)
        {
            return;
        }

        foreach (var window in group.Windows)
        {
            WindowActions.Close(window.Handle);
        }
    }

    /// <summary>Forcefully terminates all processes of a classic Win32 app group (not UWP shell hosts).</summary>
    public void TerminateItem(BarItemViewModel item)
    {
        if (item.Model.Group is not { } group || group.Key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var pids = new HashSet<int>();
        foreach (var window in group.Windows)
        {
            if (Native.GetWindowThreadProcessId(window.Handle, out var pid) != 0 && pid != 0)
            {
                pids.Add((int)pid);
            }
        }

        foreach (var pid in pids)
        {
            if (WindowActions.TerminateProcessTree(pid))
            {
                AppLog.Info($"Завершено програму: {group.Title} (PID {pid})");
            }
        }
    }

    /// <summary>Moves a pinned app on the active face to a new final index (drag-and-drop on the bar).</summary>
    public void MovePinned(BarItemViewModel item, int targetIndex)
    {
        if (item.Model.Pinned is not { } pinned)
        {
            return;
        }

        var faceIndex = Math.Clamp(_activeFace, 0, 1);
        var face = _settings.Faces[faceIndex];
        var faceVm = _faces[faceIndex];
        if (!FaceEditing.MovePinned(face, pinned.Id, targetIndex))
        {
            return;
        }

        // Reorder the visible items in place so the panel animates the move (no rebuild).
        var pinnedCount = face.PinnedApps.Count;
        var from = faceVm.Items.IndexOf(item);
        var to = Math.Clamp(targetIndex, 0, pinnedCount - 1);
        if (from >= 0 && from != to && to < pinnedCount)
        {
            faceVm.Items.Move(from, to);
        }

        SaveQuietly();
        PinnedAppsChanged?.Invoke();
    }

    public void Pin(BarItemViewModel item, int faceIndex)
    {
        if (faceIndex is not (0 or 1))
        {
            return;
        }

        PinnedApp app;
        if (item.Model.Pinned is { } pinned)
        {
            app = pinned.Clone();
        }
        else if (item.Model.Group is { } group)
        {
            app = FromGroup(group);
        }
        else
        {
            return;
        }

        var face = _settings.Faces[faceIndex];
        if (!FaceEditing.AddPinned(face, app))
        {
            return;
        }

        SaveQuietly();
        RebuildItems();
        PinnedAppsChanged?.Invoke();
    }

    /// <summary>
    /// Pins files dropped onto the bar (programs, shortcuts, scripts) to the currently visible face.
    /// Unsupported or unresolvable files are reported via ErrorOccurred.
    /// </summary>
    public void AddDroppedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var face = _settings.Faces[Math.Clamp(_activeFace, 0, 1)];
        var added = 0;
        var failed = new List<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            PinnedApp? app = null;
            try
            {
                app = _resolveFileApp(path);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error($"Не вдалося розпізнати «{path}» для закріплення", ex);
            }

            if (app is null)
            {
                failed.Add(Path.GetFileName(path));
                continue;
            }

            if (FaceEditing.AddPinned(face, app))
            {
                added++;
            }
        }

        if (added > 0)
        {
            AppLog.Info($"Закріплено перетягуванням: {added} (сторона {_activeFace + 1})");
            SaveQuietly();
            RebuildItems();
            PinnedAppsChanged?.Invoke();
        }

        if (failed.Count > 0)
        {
            ErrorOccurred?.Invoke(
                Loc.T("Не вдалося закріпити: {0}. Підходять .exe, .lnk, .bat, .cmd, .msc, .cpl, .appref-ms.", string.Join(", ", failed)));
        }
    }

    public void Unpin(BarItemViewModel item)
    {
        if (item.Model.Pinned is not { } pinned)
        {
            return;
        }

        var face = _settings.Faces[Math.Clamp(_activeFace, 0, 1)];
        var removed = face.PinnedApps.RemoveAll(p => string.Equals(p.Id, pinned.Id, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            SaveQuietly();
            RebuildItems();
            PinnedAppsChanged?.Invoke();
        }
    }

    private void SaveQuietly()
    {
        try
        {
            _saveRequested();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося зберегти налаштування панелі", ex);
            ErrorOccurred?.Invoke(Loc.T("Не вдалося зберегти налаштування: {0}", ex.Message));
        }
    }

    private void LaunchPinned(PinnedApp pinned)
    {
        var result = _launcher.Launch(pinned);
        if (result.Success)
        {
            try
            {
                _launchedFrom?.Invoke(pinned.Id, _side);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("Не вдалося запам'ятати панель запуску", ex);
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            AppLog.Error("Помилка запуску: " + result.Error);
            ErrorOccurred?.Invoke(result.Error);
        }
    }

    private static PinnedApp FromGroup(RunningWindowGroup group)
    {
        var key = group.Key;
        if (key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
        {
            var aumid = key["aumid:".Length..];
            return new PinnedApp
            {
                Id = PinnedApp.AumidId(aumid),
                Name = group.Title,
                Target = PinnedApp.AppsFolderTargetPrefix + aumid,
                AppUserModelId = aumid,
                IconSource = PinnedApp.AumidPrefix + aumid,
            };
        }

        var path = key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase) ? key[4..] : key;
        return new PinnedApp
        {
            Id = PinnedApp.ExeId(path),
            Name = group.Title,
            Target = path,
            IconSource = path,
        };
    }

    private void RebuildItems()
    {
        foreach (var face in _faces)
        {
            var items = FaceComposer.Build(face.Config, _runningGroups)
                .Select(item => new BarItemViewModel(item, IconFor(item), _foreground))
                .ToList();
            face.SetItems(items);
        }
    }

    private ImageSource? IconFor(FaceBarItem item)
    {
        if (item.Pinned is { } pinned && !string.IsNullOrWhiteSpace(pinned.IconSource))
        {
            return _icons.GetIcon(pinned.IconSource);
        }

        return _icons.GetIcon(IconSourceFromGroupKey(item.GroupKey));
    }

    private static string? IconSourceFromGroupKey(string key)
    {
        if (key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
        {
            return key; // IconService accepts "aumid:<id>" directly
        }

        return key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase) ? key[4..] : key;
    }
}

/// <summary>One side of the bar: its config, button items and live widget view models.</summary>
public sealed class FaceViewModel : ObservableObject
{
    private readonly PanelViewModel _owner;

    public FaceViewModel(PanelViewModel owner, FaceConfig config)
    {
        _owner = owner;
        Config = config;
    }

    public FaceConfig Config { get; }

    public PanelVisualStyle VisualStyle => _owner.VisualStyle;

    public bool AnimateReorder => _owner.AnimateReorder;

    public bool AnimateLaunch => _owner.AnimateLaunch;

    public ObservableCollection<BarItemViewModel> Items { get; } = [];

    public ObservableCollection<WidgetViewModelBase> Widgets { get; } = [];

    public Visibility ItemsVisibility => Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public Visibility EmptyVisibility => Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility WidgetsVisibility => Widgets.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public void SetItems(IEnumerable<BarItemViewModel> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(nameof(ItemsVisibility));
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    public void Activate(BarItemViewModel item, FrameworkElement? anchor, bool shift) =>
        _owner.ActivateItem(item, anchor, shift);

    public string DropHintText => Loc.T("Відпустіть, щоб закріпити на стороні «{0}»", Config.Title.Trim());

    public void CloseItem(BarItemViewModel item) => _owner.CloseItem(item);

    public void ReloadItems() => _owner.RefreshItems();

    public void MovePinned(BarItemViewModel item, int targetIndex) => _owner.MovePinned(item, targetIndex);

    public void PinToCurrentFace(BarItemViewModel item) => _owner.Pin(item, _owner.ActiveFace);

    public void AddDroppedFiles(IReadOnlyList<string> files) => _owner.AddDroppedFiles(files);

    public void DisposeWidgets()
    {
        foreach (var widget in Widgets)
        {
            widget.Dispose();
        }

        Widgets.Clear();
    }
}

/// <summary>Presentation data for a single app button on a face.</summary>
public sealed class BarItemViewModel
{
    public BarItemViewModel(FaceBarItem model, ImageSource? icon, IntPtr foreground)
    {
        Model = model;
        Icon = icon;
        IsActive = model.Group is not null && model.Group.Windows.Any(w => w.Handle == foreground && foreground != IntPtr.Zero);
    }

    public FaceBarItem Model { get; }

    public ImageSource? Icon { get; }

    public bool IsActive { get; }

    public bool IsRunning => Model.Group is not null;

    public string Title => Model.Title;

    public string Initial
    {
        get
        {
            var text = Title.Trim();
            return text.Length == 0 ? "?" : char.ToUpperInvariant(text[0]).ToString();
        }
    }

    public Visibility IconVisibility => Icon is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility InitialVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RunningVisibility => !IsRunning || IsActive ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ActiveVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;

    public Visibility BadgeVisibility => Model.WindowCount > 1 ? Visibility.Visible : Visibility.Collapsed;

    public string BadgeText => Model.WindowCount.ToString();

    /// <summary>Shown on hover for unpinned running apps: pin them to the current face with one click.</summary>
    public Visibility PinBadgeVisibility => IsRunning && !Model.IsPinned ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shown on hover for any running app: close its window(s) without activating it.</summary>
    public Visibility CloseBadgeVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;

    public string CloseBadgeToolTip => Model.WindowCount > 1
        ? Loc.T("Закрити всі вікна ({0})", Model.WindowCount)
        : Loc.T("Закрити вікно");

    public string ToolTipText => Model.WindowCount > 1
        ? Loc.T("{0} ({1} вікна)", Title, Model.WindowCount)
        : Title;
}
