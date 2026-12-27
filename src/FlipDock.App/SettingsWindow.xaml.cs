using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlipDock.App.Services;
using FlipDock.Core.Apps;
using FlipDock.Core.Input;
using FlipDock.Core.Localization;
using FlipDock.Core.Settings;
using FlipDock.Core.Widgets;
using Microsoft.Win32;
using ThemeMode = FlipDock.Core.Settings.ThemeMode;

namespace FlipDock.App;

/// <summary>
/// Settings editor. Edits a deep copy of the settings and applies it in one step on Save;
/// closing without saving discards everything.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _draft;
    private readonly AppCatalogService _catalogService;
    private readonly Func<AppSettings, string?> _apply;
    private readonly Func<bool> _getAutostart;
    private readonly Func<bool, string?> _setAutostart;
    private IReadOnlyList<CatalogApp> _catalog = [];
    private int _faceIndex;
    private bool _loading = true;
    private bool _catalogLoading;
    private bool _closed;

    public SettingsWindow(
        AppSettings current,
        AppCatalogService catalogService,
        Func<AppSettings, string?> apply,
        Func<bool> getAutostart,
        Func<bool, string?> setAutostart)
    {
        _draft = current.Clone();
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _getAutostart = getAutostart ?? throw new ArgumentNullException(nameof(getAutostart));
        _setAutostart = setAutostart ?? throw new ArgumentNullException(nameof(setAutostart));

        InitializeComponent();

        HeightSlider.Value = Math.Clamp(_draft.Panel.Height, PanelSettings.MinHeight, PanelSettings.MaxHeight);
        HeightValueText.Text = Loc.T("{0} пікс.", (int)Math.Round(HeightSlider.Value));
        HideFullscreenCheck.IsChecked = _draft.Panel.HideInFullscreen;
        AutoHideTopCheck.IsChecked = _draft.Panel.AutoHideTop;
        TopStyleCombo.SelectedIndex = _draft.Panel.TopVisualStyle == PanelVisualStyle.IconTiles ? 1 : 0;
        AnimateReorderCheck.IsChecked = _draft.Panel.AnimateReorder;
        AnimateLaunchCheck.IsChecked = _draft.Panel.AnimateLaunch;
        HotkeyBox.Text = _draft.Hotkey;
        ThemeCombo.SelectedIndex = (int)_draft.Theme;
        LanguageCombo.SelectedIndex = _draft.Language == AppLanguage.English ? 1 : 0;
        AutostartCheck.IsChecked = SafeGetAutostart();
        SettingsPathText.Text = new SettingsStore().FilePath;
        LogPathText.Text = AppPaths.LogFile;

        for (var i = 0; i < 2; i++)
        {
            FaceCombo.Items.Add(new ComboBoxItem { Content = FaceLabel(i) });
        }

        FaceCombo.SelectedIndex = 0;
        _faceIndex = 0;
        _loading = false;
        RefreshFaceUi();
        Loaded += OnLoaded;
    }

    private FaceConfig CurrentFace => _draft.Faces[_faceIndex];

    private bool SafeGetAutostart()
    {
        try
        {
            return _getAutostart();
        }
        catch (Exception ex)
        {
            AppLog.Error("Не вдалося прочитати стан автозапуску", ex);
            return false;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_catalogLoading)
        {
            return;
        }

        _catalogLoading = true;
        CatalogStatusText.Text = Loc.T("Сканування меню «Пуск» і застосунків Store…");
        IReadOnlyList<CatalogApp> loaded;
        try
        {
            loaded = await _catalogService.LoadAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _catalogLoading = false;
            AppLog.Error("Не вдалося завантажити каталог програм", ex);
            CatalogStatusText.Text = Loc.T("Не вдалося завантажити каталог: {0}", ex.Message);
            return;
        }

        _catalogLoading = false;
        if (_closed)
        {
            return;
        }

        _catalog = loaded;
        ApplyCatalogFilter();
    }

    // ---------- Navigation ----------

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        var panel = ReferenceEquals(button, NavPanelButton);
        var faces = ReferenceEquals(button, NavFacesButton);
        SectionPanel.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        SectionFaces.Visibility = faces ? Visibility.Visible : Visibility.Collapsed;
        SectionGeneral.Visibility = panel || faces ? Visibility.Collapsed : Visibility.Visible;

        NavPanelButton.Tag = panel ? "active" : null;
        NavFacesButton.Tag = faces ? "active" : null;
        NavGeneralButton.Tag = panel || faces ? null : "active";
        SaveErrorText.Text = string.Empty;
    }

    // ---------- Panel section ----------

    private void OnHeightChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HeightValueText is null)
        {
            return;
        }

        var value = (int)Math.Round(e.NewValue);
        HeightValueText.Text = Loc.T("{0} пікс.", value);
        if (!_loading)
        {
            _draft.Panel.Height = value;
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (ThemeCombo.SelectedIndex is >= 0 and <= 2)
        {
            _draft.Theme = (ThemeMode)ThemeCombo.SelectedIndex;
        }
    }

    private void OnHotkeyFocus(object sender, KeyboardFocusChangedEventArgs e) => HotkeyBox.SelectAll();

    private void OnHotkeyPreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.Escape)
        {
            return;
        }

        var keyboardModifiers = Keyboard.Modifiers;
        if (key == Key.Tab && (keyboardModifiers is ModifierKeys.None or ModifierKeys.Shift))
        {
            e.Handled = false;
            return;
        }

        var modifiers = ToHotkeyModifiers(keyboardModifiers);
        if (modifiers == HotkeyModifiers.None)
        {
            SaveErrorText.Text = Loc.T("Потрібен щонайменше один модифікатор: Ctrl, Alt, Shift або Win.");
            return;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (HotkeyGesture.TryFromVirtualKey(modifiers, virtualKey, out var gesture, out var error))
        {
            HotkeyBox.Text = gesture!.Format();
            SaveErrorText.Text = string.Empty;
        }
        else
        {
            SaveErrorText.Text = error ?? Loc.T("Цю клавішу не можна використати в гарячій комбінації.");
        }
    }

    private static HotkeyModifiers ToHotkeyModifiers(ModifierKeys keys)
    {
        var result = HotkeyModifiers.None;
        if ((keys & ModifierKeys.Control) != 0) result |= HotkeyModifiers.Control;
        if ((keys & ModifierKeys.Alt) != 0) result |= HotkeyModifiers.Alt;
        if ((keys & ModifierKeys.Shift) != 0) result |= HotkeyModifiers.Shift;
        if ((keys & ModifierKeys.Windows) != 0) result |= HotkeyModifiers.Windows;
        return result;
    }

    // ---------- Faces section ----------

    private string FaceLabel(int index)
    {
        var title = _draft.Faces[index].Title.Trim();
        return title.Length > 0 ? Loc.T("Сторона {0} — {1}", index + 1, title) : Loc.T("Сторона {0}", index + 1);
    }

    private void RefreshFaceUi()
    {
        if (_faceIndex is not (0 or 1))
        {
            _faceIndex = 0;
        }

        var face = CurrentFace;
        _loading = true;
        FaceTitleBox.Text = face.Title;
        PinnedList.ItemsSource = null;
        PinnedList.ItemsSource = face.PinnedApps;
        WidgetsList.ItemsSource = null;
        WidgetsList.ItemsSource = face.Widgets;
        for (var i = 0; i < FaceCombo.Items.Count && i < 2; i++)
        {
            if (FaceCombo.Items[i] is ComboBoxItem item)
            {
                item.Content = FaceLabel(i);
            }
        }

        _loading = false;
    }

    private void OnFaceSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || FaceCombo.SelectedIndex is not (0 or 1) || FaceCombo.SelectedIndex == _faceIndex)
        {
            return;
        }

        _faceIndex = FaceCombo.SelectedIndex;
        RefreshFaceUi();
    }

    private void OnFaceTitleChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || FaceTitleBox is null)
        {
            return;
        }

        CurrentFace.Title = FaceTitleBox.Text;
        for (var i = 0; i < FaceCombo.Items.Count && i < 2; i++)
        {
            if (FaceCombo.Items[i] is ComboBoxItem item)
            {
                item.Content = FaceLabel(i);
            }
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("Виберіть програму або ярлик"),
            Filter = Loc.T("Програми та ярлики|*.exe;*.lnk;*.bat;*.cmd;*.msc;*.cpl;*.appref-ms|Усі файли|*.*"),
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var app = _catalogService.FromFile(dialog.FileName);
        if (app is null)
        {
            SaveErrorText.Text = Loc.T("Цей файл не схожий на програму (.exe, .lnk, .bat, .cmd…).");
            return;
        }

        AddPinned(app);
    }

    private void AddPinned(CatalogApp app)
    {
        var pinned = app.ToPinnedApp();
        SettingsNormalizer.NormalizePinnedApp(pinned);
        if (CurrentFace.PinnedApps.Any(p => string.Equals(p.Id, pinned.Id, StringComparison.OrdinalIgnoreCase)))
        {
            SaveErrorText.Text = Loc.T("«{0}» уже закріплено на цій стороні.", pinned.Name);
            return;
        }

        CurrentFace.PinnedApps.Add(pinned);
        SaveErrorText.Text = string.Empty;
        RefreshFaceUi();
        PinnedList.SelectedIndex = CurrentFace.PinnedApps.Count - 1;
    }

    private void OnAddCatalogClick(object sender, RoutedEventArgs e)
    {
        if (CatalogList.SelectedItem is CatalogApp app)
        {
            AddPinned(app);
        }
    }

    private void OnCatalogDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CatalogList.SelectedItem is CatalogApp app)
        {
            AddPinned(app);
        }
    }

    private void OnRemovePinnedClick(object sender, RoutedEventArgs e)
    {
        if (PinnedList.SelectedItem is not PinnedApp app)
        {
            return;
        }

        CurrentFace.PinnedApps.Remove(app);
        RefreshFaceUi();
    }

    private void OnPinnedUpClick(object sender, RoutedEventArgs e) => MoveInList(PinnedList, CurrentFace.PinnedApps, -1);

    private void OnPinnedDownClick(object sender, RoutedEventArgs e) => MoveInList(PinnedList, CurrentFace.PinnedApps, 1);

    private void OnAddClockClick(object sender, RoutedEventArgs e) => AddWidget(WidgetTypes.Clock);

    private void OnAddSystemClick(object sender, RoutedEventArgs e) => AddWidget(WidgetTypes.System);

    private void OnAddFansClick(object sender, RoutedEventArgs e) => AddWidget(WidgetTypes.Fans);

    private void AddWidget(string type)
    {
        var config = WidgetTypes.CreateDefault(type);
        if (config is null)
        {
            return;
        }

        CurrentFace.Widgets.Add(config);
        SaveErrorText.Text = string.Empty;
        RefreshFaceUi();
        WidgetsList.SelectedIndex = CurrentFace.Widgets.Count - 1;
    }

    private void OnRemoveWidgetClick(object sender, RoutedEventArgs e)
    {
        if (WidgetsList.SelectedItem is not WidgetConfig widget)
        {
            return;
        }

        CurrentFace.Widgets.Remove(widget);
        RefreshFaceUi();
    }

    private void OnWidgetUpClick(object sender, RoutedEventArgs e) => MoveInList(WidgetsList, CurrentFace.Widgets, -1);

    private void OnWidgetDownClick(object sender, RoutedEventArgs e) => MoveInList(WidgetsList, CurrentFace.Widgets, 1);

    private void MoveInList<T>(ListBox list, IList<T> items, int delta) where T : class
    {
        var index = list.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= items.Count)
        {
            return;
        }

        (items[index], items[target]) = (items[target], items[index]);
        RefreshFaceUi();
        list.SelectedIndex = target;
    }

    // ---------- Catalog ----------

    private void OnCatalogFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (CatalogList is null)
        {
            return;
        }

        ApplyCatalogFilter();
    }

    private void ApplyCatalogFilter()
    {
        var filter = CatalogFilterBox.Text.Trim();
        IEnumerable<CatalogApp> items = _catalog;
        if (filter.Length > 0)
        {
            items = items.Where(a =>
                a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || a.Target.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var list = items.Take(500).ToList();
        CatalogList.ItemsSource = null;
        CatalogList.ItemsSource = list;

        if (_catalogLoading)
        {
            return;
        }

        CatalogStatusText.Text = filter.Length == 0
            ? Loc.T("У каталозі: {0} програм. Двічі клацніть, щоб закріпити.", _catalog.Count)
            : Loc.T("Знайдено: {0} із {1}.", list.Count, _catalog.Count);
    }

    // ---------- General ----------

    private void OnOpenDataClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        OpenPath(AppPaths.DataDirectory);
    }

    private void OnOpenLogClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogDirectory);
        OpenPath(File.Exists(AppPaths.LogFile) ? AppPaths.LogFile : AppPaths.LogDirectory);
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося відкрити " + path, ex);
        }
    }

    // ---------- Save / close ----------

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SaveErrorText.Text = string.Empty;
        _draft.Panel.Height = (int)Math.Round(HeightSlider.Value);
        _draft.Panel.HideInFullscreen = HideFullscreenCheck.IsChecked == true;
        _draft.Panel.AutoHideTop = AutoHideTopCheck.IsChecked == true;
        _draft.Panel.TopVisualStyle = TopStyleCombo.SelectedIndex == 1
            ? PanelVisualStyle.IconTiles
            : PanelVisualStyle.Capsule;
        _draft.Panel.AnimateReorder = AnimateReorderCheck.IsChecked == true;
        _draft.Panel.AnimateLaunch = AnimateLaunchCheck.IsChecked == true;
        _draft.Theme = (ThemeMode)Math.Clamp(ThemeCombo.SelectedIndex, 0, 2);
        _draft.Language = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Ukrainian;
        _draft.Hotkey = HotkeyBox.Text.Trim();
        for (var i = 0; i < 2; i++)
        {
            var title = _draft.Faces[i].Title.Trim();
            _draft.Faces[i].Title = title.Length == 0 ? Loc.T("Сторона {0}", i + 1) : title;
        }

        if (!HotkeyGesture.TryParse(_draft.Hotkey, out _, out var hotkeyError))
        {
            SaveErrorText.Text = hotkeyError ?? Loc.T("Некоректна гаряча комбінація.");
            return;
        }

        var candidate = SettingsNormalizer.NormalizeDeep(_draft);
        string? error;
        try
        {
            error = _apply(candidate);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося застосувати налаштування", ex);
            error = Loc.T("Не вдалося застосувати налаштування: {0}", ex.Message);
        }

        if (error is not null)
        {
            SaveErrorText.Text = error;
            return;
        }

        var autostartError = _setAutostart(AutostartCheck.IsChecked == true);
        if (autostartError is not null)
        {
            SaveErrorText.Text = autostartError;
            return;
        }

        Close();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        base.OnClosed(e);
    }
}
