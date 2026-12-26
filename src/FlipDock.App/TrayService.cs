namespace FlipDock.App;

/// <summary>Tray icon and menu: show/hide, flip, settings, autostart, exit.</summary>
public sealed class TrayService : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _toggleItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _replaceTaskbarItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _autoHideItem;
    private readonly System.Windows.Forms.ToolStripSeparator _elevatedSeparator;
    private readonly System.Windows.Forms.ToolStripMenuItem _restartElevatedItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _autostartItem;

    public TrayService()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();

        _toggleItem = new System.Windows.Forms.ToolStripMenuItem("Сховати панель");
        _toggleItem.Click += (_, _) => ShowHideRequested?.Invoke();
        menu.Items.Add(_toggleItem);

        var flip = new System.Windows.Forms.ToolStripMenuItem("Перегорнути панель");
        flip.Click += (_, _) => FlipRequested?.Invoke();
        menu.Items.Add(flip);

        _replaceTaskbarItem = new System.Windows.Forms.ToolStripMenuItem("Замінити панель завдань FlipDock")
        {
            CheckOnClick = false,
        };
        _replaceTaskbarItem.Click += (_, _) => ReplaceTaskbarRequested?.Invoke();
        menu.Items.Add(_replaceTaskbarItem);

        _autoHideItem = new System.Windows.Forms.ToolStripMenuItem("Автоприховування верхньої панелі")
        {
            CheckOnClick = false,
        };
        _autoHideItem.Click += (_, _) => AutoHideToggleRequested?.Invoke();
        menu.Items.Add(_autoHideItem);

        var settings = new System.Windows.Forms.ToolStripMenuItem("Налаштування…");
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(settings);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        _autostartItem = new System.Windows.Forms.ToolStripMenuItem("Автозапуск") { CheckOnClick = false };
        _autostartItem.Click += (_, _) => AutostartRequested?.Invoke();
        menu.Items.Add(_autostartItem);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        _elevatedSeparator = new System.Windows.Forms.ToolStripSeparator();
        menu.Items.Add(_elevatedSeparator);

        _restartElevatedItem = new System.Windows.Forms.ToolStripMenuItem("Перезапустити від імені адміністратора…");
        _restartElevatedItem.Click += (_, _) => RestartElevatedRequested?.Invoke();
        menu.Items.Add(_restartElevatedItem);

        var exit = new System.Windows.Forms.ToolStripMenuItem("Вихід");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(exit);

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "FlipDock — панель",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public event Action? ShowHideRequested;
    public event Action? FlipRequested;
    public event Action? ReplaceTaskbarRequested;
    public event Action? AutoHideToggleRequested;
    public event Action? RestartElevatedRequested;
    public event Action? SettingsRequested;
    public event Action? AutostartRequested;
    public event Action? ExitRequested;

    public void SetPanelVisible(bool visible) =>
        _toggleItem.Text = visible ? "Сховати панель" : "Показати панель";

    public void SetReplaceModeChecked(bool enabled) => _replaceTaskbarItem.Checked = enabled;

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
