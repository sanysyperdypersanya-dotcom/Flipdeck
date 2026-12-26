using System.Runtime.InteropServices;

namespace FlipDock.App.Services;

/// <summary>
/// Toggles the native Windows taskbar between always-visible and auto-hide through the shell
/// AppBar API (ABM_GETSTATE / ABM_SETSTATE). Used by the "replace taskbar" mode: the native
/// taskbar auto-hides, while hovering the bottom edge still slides it up over the FlipDock dock.
/// </summary>
public static class NativeTaskbar
{
    private const uint AbmGetState = 0x00000004;
    private const uint AbmSetState = 0x0000000A;
    private const uint AbsAutoHide = 0x1;
    private const uint AbsAlwaysOnTop = 0x2;

    public static bool IsAutoHide() => (GetState() & AbsAutoHide) != 0;

    /// <summary>
    /// True while the auto-hidden native taskbar is slid up (peek): its window top rises from
    /// (screenHeight - 2) toward the normal taskbar height. Polled to keep the FlipDock dock
    /// underneath the revealed taskbar.
    /// </summary>
    public static bool IsNativeTaskbarShown()
    {
        var hwnd = Native.FindWindow("Shell_TrayWnd", null);
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var screenHeight = Native.GetSystemMetrics(1); // SM_CYSCREEN
        return screenHeight > 0 && rect.Top < screenHeight - 12;
    }

    /// <summary>Switches the primary taskbar to auto-hide (true) or always-on-top (false). No-op if the taskbar is missing.</summary>
    public static void SetAutoHide(bool autoHide)
    {
        var hwnd = Native.FindWindow("Shell_TrayWnd", null);
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var data = new Native.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
            hWnd = hwnd,
            lParam = (IntPtr)(autoHide ? AbsAutoHide : AbsAlwaysOnTop),
        };
        Native.SHAppBarMessage(AbmSetState, ref data);
    }

    private static uint GetState()
    {
        var data = new Native.APPBARDATA { cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>() };
        return (uint)Native.SHAppBarMessage(AbmGetState, ref data).ToUInt64();
    }
}
