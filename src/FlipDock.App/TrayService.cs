using FlipDock.Core.Localization;

namespace FlipDock.App;

/// <summary>Tray icon and menu: show/hide, flip, settings, autostart, exit.</summary>
public sealed class TrayService : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _toggleItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _flipItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _autoHideItem;
    private readonly System.Windows.Forms.ToolStripSeparator _elevatedSeparator;
    private readonly System.Windows.Forms.ToolStripMenuItem _restartElevatedItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _autostartItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _settingsItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _exitItem;

    public TrayService()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();

        _toggleItem = new System.Windows.Forms.ToolStripMenuItem();
        _toggleItem.Click += (_, _) => ShowHideRequested?.Invoke();
        menu.Items.Add(_toggleItem);

        _flipItem = new System.Windows.Forms.ToolStripMenuItem();
        _flipItem.Click += (_, _) => FlipRequested?.Invoke();
        menu.Items.Add(_flipItem);

        _autoHideItem = new System.Windows.Forms.ToolStripMenuItem
        {
            CheckOnClick = false,
        };
        _autoHideItem.Click += (_, _) => AutoHideToggleRequested?.Invoke();
        menu.Items.Add(_autoHideItem);

        _settingsItem = new System.Windows.Forms.ToolStripMenuItem();
        _settingsItem.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(_settingsItem);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        _autostartItem = new System.Windows.Forms.ToolStripMenuItem { CheckOnClick = false };
        _autostartItem.Click += (_, _) => AutostartRequested?.Invoke();
        menu.Items.Add(_autostartItem);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        _elevatedSeparator = new System.Windows.Forms.ToolStripSeparator();
        menu.Items.Add(_elevatedSeparator);

        _restartElevatedItem = new System.Windows.Forms.ToolStripMenuItem();
        _restartElevatedItem.Click += (_, _) => RestartElevatedRequested?.Invoke();
        menu.Items.Add(_restartElevatedItem);

        _exitItem = new System.Windows.Forms.ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(_exitItem);

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
        _icon.Text = Loc.T("FlipDock — панель");
        _toggleItem.Text = Loc.T("Сховати панель");
        ApplyLanguage();
    }

    public void ApplyLanguage()
    {
        _icon.Text = Loc.T("FlipDock — панель");
        _toggleItem.Text = Loc.T(_toggleVisible ? "Сховати панель" : "Показати панель");
        _flipItem.Text = Loc.T("Перегорнути панель");
        _autoHideItem.Text = Loc.T("Автоприховування верхньої панелі");
        _settingsItem.Text = Loc.T("Налаштування…");
        _autostartItem.Text = Loc.T("Автозапуск");
        _restartElevatedItem.Text = Loc.T("Перезапустити від імені адміністратора…");
        _exitItem.Text = Loc.T("Вихід");
    }

    private bool _toggleVisible = true;

    public event Action? ShowHideRequested;
    public event Action? FlipRequested;
    public event Action? AutoHideToggleRequested;
    public event Action? RestartElevatedRequested;
    public event Action? SettingsRequested;
    public event Action? AutostartRequested;
    public event Action? ExitRequested;

    public void SetPanelVisible(bool visible)
    {
        _toggleVisible = visible;
        _toggleItem.Text = Loc.T(visible ? "Сховати панель" : "Показати панель");
    }

    public void SetAutoHideChecked(bool enabled) => _autoHideItem.Checked = enabled;

    /// <summary>Hides "restart as administrator" when the process already runs elevated.</summary>
    public void SetElevated(bool elevated)
    {
        _elevatedSeparator.Visible = !elevated;
        _restartElevatedItem.Visible = !elevated;
    }

    public void SetAutostartState(bool enabled) => _autostartItem.Checked = enabled;

    public void ShowBalloon(string text, System.Windows.Forms.ToolTipIcon icon = System.Windows.Forms.ToolTipIcon.Info)
    {
        try
        {
            _icon.ShowBalloonTip(4000, "FlipDock", text, icon);
        }
        catch (Exception ex)
        {
            AppLog.Error("Не вдалося показати сповіщення в треї", ex);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Не вдалося завантажити іконку застосунку", ex);
        }

        return System.Drawing.SystemIcons.Application;
    }
}
