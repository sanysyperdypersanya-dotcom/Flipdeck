using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using FlipDock.Core.Localization;

namespace FlipDock.App.Services;

/// <summary>
/// Reserves a strip at the top of the primary monitor's work area with the shell AppBar API.
/// Falls back to a plain topmost window if registration is refused. Re-registers after explorer restarts.
/// </summary>
public sealed class AppBarService : IDisposable
{
    private const uint AbmNew = 0x00000000;
    private const uint AbmRemove = 0x00000001;
    private const uint AbmQueryPos = 0x00000002;
    private const uint AbmSetPos = 0x00000003;
    private const uint AbeTop = 1;
    private const uint AbeBottom = 3;
    private const uint AbnPosChanged = 0x0001;

    /// <summary>
    /// Physical pixels left free between the bottom dock and the screen edge. The native auto-hide
    /// taskbar lives in this strip, so hovering the bottom edge still reveals it (and lets the user
    /// double-click it to switch back).
    /// </summary>
    private const int BottomRevealGapPx = 4;
    private const uint CallbackMessage = 0x8000 + 0x46;
    private const int WmDpiChanged = 0x02E0;
    private const int WmDisplayChange = 0x007E;

    private readonly IntPtr _hwnd;
    private readonly HwndSource _source;
    private readonly uint _taskbarCreatedMessage;
    private readonly bool _bottom;
    private bool _registered;
    private bool _visible;
    private bool _pendingRedock;
    private bool _applying;
    private bool _peekOnly;
    private bool _fallbackWarned;
    private int _heightDip = 52;

    public AppBarService(Window window, bool bottom = false)
    {
        _bottom = bottom;
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd)
                  ?? throw new InvalidOperationException(Loc.T("Не вдалося отримати вікно панелі."));
        _source.AddHook(WndProc);
        _taskbarCreatedMessage = Native.RegisterWindowMessage("TaskbarCreated");
    }

    private uint Edge => _bottom ? AbeBottom : AbeTop;

    /// <summary>Raised once when the shell refuses AppBar registration and the fallback is used.</summary>
    public event Action<string>? Warning;

    public bool IsReserved { get; private set; }

    public bool IsFallback { get; private set; }

    /// <summary>Docks and shows the window at the top/bottom edge with a work-area reservation; height is in DIPs.</summary>
    public void Show(int heightDip)
    {
        _heightDip = heightDip;
        _visible = true;
        _peekOnly = false;

        if (!EnsureRegistered() || !Dock(heightDip))
        {
            ShowFallback(heightDip);
            return;
        }

        IsFallback = false;
        IsReserved = true;
        Native.ShowWindow(_hwnd, Native.SwShowNoActivate);
        Native.SetWindowPos(_hwnd, Native.HwndTopmost, 0, 0, 0, 0,
            Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate);
    }

    /// <summary>
    /// Auto-hide peek: releases any work-area reservation and shows the window at the top edge as a
    /// plain topmost overlay (like the native taskbar peeking out on hover).
    /// </summary>
    public void ShowPeek(int heightDip)
    {
        if (_bottom)
        {
            Show(heightDip);
            return;
        }

        _heightDip = heightDip;
        _visible = true;
        _peekOnly = true;
        IsFallback = false;
        IsReserved = false;
        RemoveBar();

        var monitor = PrimaryMonitorRect();
        var heightPx = HeightPixels(heightDip);
        Native.SetWindowPos(
            _hwnd,
            Native.HwndTopmost,
            monitor.Left,
            monitor.Top,
            monitor.Right - monitor.Left,
            heightPx,
            Native.SwpShowWindow | Native.SwpNoActivate);
    }

    /// <summary>Removes the reservation and hides the window (fullscreen app, auto-hide retract, tray hide, shutdown).</summary>
    public void Hide()
    {
        _visible = false;
        _peekOnly = false;
        IsReserved = false;
        RemoveBar();
        Native.ShowWindow(_hwnd, Native.SwHide);
    }

    private bool EnsureRegistered()
    {
        if (_registered)
        {
            return true;
        }

        var data = NewData();
        if (Native.SHAppBarMessage(AbmNew, ref data) != UIntPtr.Zero)
        {
            _registered = true;
            return true;
        }

        // A stale registration can survive an explorer restart for the same window handle.
        var stale = NewData();
        Native.SHAppBarMessage(AbmRemove, ref stale);
        data = NewData();
        if (Native.SHAppBarMessage(AbmNew, ref data) != UIntPtr.Zero)
        {
            _registered = true;
            return true;
        }

        return false;
    }

    private void RemoveBar()
    {
        if (!_registered)
        {
            return;
        }

        var data = NewData();
        Native.SHAppBarMessage(AbmRemove, ref data);
        _registered = false;
    }

    private bool Dock(int heightDip)
    {
        var monitor = PrimaryMonitorRect();
        var heightPx = HeightPixels(heightDip);
        var reservedPx = _bottom ? heightPx + BottomRevealGapPx : heightPx;

        _applying = true;
        try
        {
            var data = NewData();
            data.uEdge = Edge;
            data.rc = _bottom
                ? new Native.RECT
                {
                    Left = monitor.Left,
                    Top = monitor.Bottom - reservedPx,
                    Right = monitor.Right,
                    Bottom = monitor.Bottom,
                }
                : new Native.RECT
                {
                    Left = monitor.Left,
                    Top = monitor.Top,
                    Right = monitor.Right,
                    Bottom = monitor.Top + heightPx,
                };

            Native.SHAppBarMessage(AbmQueryPos, ref data);
            if (_bottom)
            {
                data.rc.Top = data.rc.Bottom - reservedPx;
            }
            else
            {
                data.rc.Bottom = data.rc.Top + heightPx;
            }

            if (Native.SHAppBarMessage(AbmSetPos, ref data) == UIntPtr.Zero)
            {
                return false;
            }

            // The bar itself is heightPx tall; the bottom gap stays uncovered for the native taskbar.
            var windowTop = _bottom ? data.rc.Bottom - BottomRevealGapPx - heightPx : data.rc.Top;
            Native.SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                data.rc.Left,
                windowTop,
                data.rc.Right - data.rc.Left,
                heightPx,
                Native.SwpNoZOrder | Native.SwpNoActivate);
            return true;
        }
        finally
        {
            _applying = false;
        }
    }

    private void ShowFallback(int heightDip)
    {
        IsFallback = true;
        IsReserved = false;
        var monitor = PrimaryMonitorRect();
        var heightPx = HeightPixels(heightDip);
        Native.SetWindowPos(
            _hwnd,
            Native.HwndTopmost,
            monitor.Left,
            _bottom ? monitor.Bottom - BottomRevealGapPx - heightPx : monitor.Top,
            monitor.Right - monitor.Left,
            heightPx,
            Native.SwpShowWindow | Native.SwpNoActivate);

        if (!_fallbackWarned)
        {
            _fallbackWarned = true;
            Warning?.Invoke(Loc.T("Не вдалося зарезервувати місце на екрані (AppBar). Панель працює як звичайне вікно поверх інших."));
        }
    }

    private int HeightPixels(int heightDip)
    {
        var dpi = Native.GetDpiForWindow(_hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        return Math.Max(1, (int)Math.Round(heightDip * dpi / 96.0));
    }

    private static Native.RECT PrimaryMonitorRect()
    {
        var monitor = Native.MonitorFromPoint(new Native.POINT { X = 0, Y = 0 }, Native.MonitorDefaultToPrimary);
        var info = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        if (monitor != IntPtr.Zero && Native.GetMonitorInfo(monitor, ref info))
        {
            return info.rcMonitor;
        }

        return new Native.RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)SystemParameters.PrimaryScreenWidth,
            Bottom = (int)SystemParameters.PrimaryScreenHeight,
        };
    }

    private Native.APPBARDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
        hWnd = _hwnd,
        uCallbackMessage = CallbackMessage,
        uEdge = Edge,
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            if (!_applying && wParam.ToInt64() == AbnPosChanged)
            {
                ScheduleRedock();
            }
        }
        else if (_taskbarCreatedMessage != 0 && msg == (int)_taskbarCreatedMessage)
        {
            AppLog.Info("Explorer перезапущено — повторна реєстрація AppBar");
            _registered = false;
            IsReserved = false;
            ScheduleRedock();
        }
        else if (msg == WmDpiChanged || msg == WmDisplayChange)
        {
            ScheduleRedock();
        }

        return IntPtr.Zero;
    }

    private void ScheduleRedock()
    {
        if (_pendingRedock)
        {
            return;
        }

        _pendingRedock = true;
        _source.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _pendingRedock = false;
            if (!_visible)
            {
                return;
            }

            if (_peekOnly)
            {
                ShowPeek(_heightDip);
                return;
            }

            if (EnsureRegistered() && Dock(_heightDip))
            {
                IsFallback = false;
                IsReserved = true;
            }
            else
            {
                ShowFallback(_heightDip);
            }
        }));
    }

    public void Dispose()
    {
        _visible = false;
        RemoveBar();
        _source.RemoveHook(WndProc);
    }
}
