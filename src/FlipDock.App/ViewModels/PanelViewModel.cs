using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using FlipDock.App.Services;
using FlipDock.Core.Apps;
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
    private readonly Action _saveRequested;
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
        Action saveRequested)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _widgetFactory = widgetFactory ?? throw new ArgumentNullException(nameof(widgetFactory));
        _saveRequested = saveRequested ?? throw new ArgumentNullException(nameof(saveRequested));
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

    public event Action<string>? ErrorOccurred;

    public event Action<BarItemViewModel, FrameworkElement?>? WindowListRequested;

    /// <summary>Rebuilds faces and widgets from settings (after load or after the settings window saved).</summary>
    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var old in _faces)
        {
            old.DisposeWidgets();
        }

        _settings = settings;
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
        SettingsNormalizer.NormalizePinnedApp(app);
        if (face.PinnedApps.Any(p => string.Equals(p.Id, app.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        face.PinnedApps.Add(app);
        SaveQuietly();
        RebuildItems();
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
            ErrorOccurred?.Invoke($"Не вдалося зберегти налаштування: {ex.Message}");
        }
    }

    private void LaunchPinned(PinnedApp pinned)
    {
        var result = _launcher.Launch(pinned);
        if (!result.Success && !string.IsNullOrWhiteSpace(result.Error))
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

    public string ToolTipText => Model.WindowCount > 1 ? $"{Title} ({Model.WindowCount} вікна)" : Title;
}
