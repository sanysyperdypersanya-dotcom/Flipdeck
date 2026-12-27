using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using FlipDock.Core.Windows;

namespace FlipDock.App.Services;

/// <summary>
/// Tracks top-level application windows (visible, unowned, not cloaked, titled), groups them by
/// AppUserModelID (or executable path) and raises Updated when the set of groups or the active window changes.
/// </summary>
public sealed class WindowTracker : IDisposable
{
    private static readonly HashSet<string> SkippedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "TaskListThumbnailWnd", "ApplicationManager_ImmersiveShellWindow",
        "Xaml_WindowedPopupClass", "tooltips_class32", "SysShadow",
    };

    private static readonly Guid AppUserModelIdFormat = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    private readonly Native.WinEventDelegate _callback;
    private readonly List<IntPtr> _hooks = [];
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _poll;
    private readonly uint _selfPid = (uint)Environment.ProcessId;
    private IReadOnlyList<RunningWindowGroup> _groups = [];
    private IntPtr _foreground;
    private bool _started;

    public WindowTracker()
    {
        _callback = OnWinEvent;
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Refresh();
        };
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
        _poll.Tick += (_, _) => Refresh();
    }

    /// <summary>Groups of running windows and the last foreground window that did not belong to FlipDock.</summary>
    public event Action<IReadOnlyList<RunningWindowGroup>, IntPtr>? Updated;

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        var flags = Native.WineventOutOfContext | Native.WineventSkipOwnProcess;
        Hook(Native.EventSystemForeground, Native.EventSystemMinimizeEnd, flags);
        Hook(Native.EventObjectCreate, Native.EventObjectHide, flags);
        Hook(Native.EventObjectNameChange, Native.EventObjectNameChange, flags);
        Hook(Native.EventObjectCloaked, Native.EventObjectUncloaked, flags);
        _poll.Start();
        Refresh();
    }

    public void Refresh()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground != IntPtr.Zero && IsOwnProcessWindow(foreground))
        {
            foreground = _foreground;
        }

        var running = SnapshotRunningWindows(_selfPid);
        var groups = WindowGrouping.Group(running);

        if (foreground == _foreground && SameGroups(groups, _groups))
        {
            return;
        }

        _groups = groups;
        _foreground = foreground;
        Updated?.Invoke(groups, foreground);
    }

    private void Hook(uint min, uint max, uint flags)
    {
        var handle = Native.SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0, flags);
        if (handle != IntPtr.Zero)
        {
            _hooks.Add(handle);
        }
    }

    private void OnWinEvent(
        IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint threadId, uint eventTime)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private bool IsOwnProcessWindow(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == _selfPid;
    }

    private static bool SameGroups(IReadOnlyList<RunningWindowGroup> left, IReadOnlyList<RunningWindowGroup> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (!string.Equals(a.Key, b.Key, StringComparison.Ordinal) || a.Windows.Count != b.Windows.Count)
            {
                return false;
            }

            for (var j = 0; j < a.Windows.Count; j++)
            {
                if (a.Windows[j].Handle != b.Windows[j].Handle
                    || !string.Equals(a.Windows[j].Title, b.Windows[j].Title, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static IReadOnlyList<RunningWindow> SnapshotRunningWindows(uint selfPid)
    {
        var result = new List<RunningWindow>();
        Native.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (TryCreateRunningWindow(hwnd, selfPid, out var window))
                {
                    result.Add(window);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // One problematic window must not break enumeration of the rest.
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static bool TryCreateRunningWindow(IntPtr hwnd, uint selfPid, out RunningWindow window)
    {
        window = null!;

        if (!Native.IsWindowVisible(hwnd) || Native.GetWindow(hwnd, Native.GwOwner) != IntPtr.Zero)
        {
            return false;
        }

        var exStyle = Native.GetWindowLongPtr(hwnd, Native.GwlExStyle).ToInt64();
        if ((exStyle & Native.WsExToolWindow) != 0)
        {
            return false;
        }

        var className = Native.GetClassName(hwnd);
        if (className is not null && SkippedClasses.Contains(className))
        {
            return false;
        }

        var minimized = Native.IsIconic(hwnd);
        if (!minimized
            && Native.DwmGetWindowAttribute(hwnd, Native.DwmwaCloaked, out var cloaked, sizeof(int)) == 0
            && cloaked != 0)
        {
            return false;
        }

        var title = Native.GetWindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == selfPid)
        {
            return false;
        }

        // Only packaged-app AUMIDs ("Package_PublisherId!App") are used as group keys. Classic Win32 apps
        // often publish an AUMID too (for example "Chrome"), but grouping them by executable path merges
        // them with pinned Start Menu shortcuts and lets the exe supply the icon.
        var aumid = GetWindowAumid(hwnd);
        string key;
        if (!string.IsNullOrWhiteSpace(aumid) && aumid.Contains('!'))
        {
            key = "aumid:" + aumid.Trim();
        }
        else
        {
            var path = GetProcessPath(pid);
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            key = "exe:" + path.Trim().ToLowerInvariant();
        }

        window = new RunningWindow(hwnd, key, title.Trim());
        return true;
    }

    private static string? GetProcessPath(uint pid)
    {
        var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return Native.QueryFullProcessImageName(handle, 0, buffer, ref size)
                ? buffer.ToString(0, (int)size)
                : null;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }

    private static string? GetWindowAumid(IntPtr hwnd)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (Native.SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null)
            {
                return null;
            }

            try
            {
                var key = new Native.PROPERTYKEY { FormatId = AppUserModelIdFormat, PropertyId = 5 };
                if (store.GetValue(ref key, out var value) != 0)
                {
                    return null;
                }

                try
                {
                    if (value.VarType != 31 || value.Data1 == IntPtr.Zero)
                    {
                        return null;
                    }

                    return Marshal.PtrToStringUni(value.Data1);
                }
                finally
                {
                    Native.PropVariantClear(ref value);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _poll.Stop();
        _debounce.Stop();
        foreach (var hook in _hooks)
        {
            Native.UnhookWinEvent(hook);
        }

        _hooks.Clear();
    }
}

/// <summary>Pure helpers for detecting full-screen foreground windows (hides the bar like the native taskbar does).</summary>
public static class FullscreenDetector
{
    private static readonly HashSet<string> DesktopClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "MultitaskingViewFrame",
    };

    private static readonly HashSet<string> DesktopShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW",
    };

    /// <summary>True for the shell windows that host the desktop when no application window is active.</summary>
    public static bool IsDesktopShellClass(string? className) =>
        !string.IsNullOrEmpty(className) && DesktopShellClasses.Contains(className);

    /// <summary>True when the foreground window is the desktop itself (or there is no foreground window).</summary>
    public static bool IsDesktop(IntPtr foreground) =>
        foreground == IntPtr.Zero
        || (Native.IsWindow(foreground) && IsDesktopShellClass(Native.GetClassName(foreground)));

    public static bool IsFullscreen(IntPtr foreground, IntPtr ownHwnd)
    {
        if (foreground == IntPtr.Zero || foreground == ownHwnd || !Native.IsWindow(foreground))
        {
            return false;
        }

        Native.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        var className = Native.GetClassName(foreground);
        if (className is not null && DesktopClasses.Contains(className))
        {
            return false;
        }

        if (Native.SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4)
        {
            return true; // exclusive D3D full-screen app or presentation mode
        }

        if (!Native.GetWindowRect(foreground, out var rect))
        {
            return false;
        }

        var monitor = Native.MonitorFromWindow(foreground, Native.MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var info = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        var coversMonitor = rect.Left <= info.rcMonitor.Left
                            && rect.Top <= info.rcMonitor.Top
                            && rect.Right >= info.rcMonitor.Right
                            && rect.Bottom >= info.rcMonitor.Bottom;
        if (!coversMonitor)
        {
            return false;
        }

        // A normally framed window (caption + resizable frame) that merely fills the monitor is a
        // maximized window, not a full-screen app. Treating it as full-screen would make the bars hide
        // and then never come back, because the maximized window expands into the freed work area.
        var style = Native.GetWindowLongPtr(foreground, Native.GwlStyle).ToInt64();
        var framed = (style & Native.WsCaption) == Native.WsCaption && (style & Native.WsThickFrame) != 0;
        return !framed;
    }

    /// <summary>
    /// True when the foreground window is maximized on the primary monitor (the Windows maximize
    /// button). In auto-hide mode this suppresses the top bar just like borderless full screen.
    /// </summary>
    public static bool IsMaximized(IntPtr foreground, IntPtr ownHwnd)
    {
        if (foreground == IntPtr.Zero || foreground == ownHwnd || !Native.IsWindow(foreground))
        {
            return false;
        }

        Native.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        var className = Native.GetClassName(foreground);
        if (className is not null && DesktopClasses.Contains(className))
        {
            return false;
        }

        if (!Native.IsZoomed(foreground))
        {
            return false;
        }

        var monitor = Native.MonitorFromWindow(foreground, Native.MonitorDefaultToNearest);
        var primary = Native.MonitorFromPoint(new Native.POINT(), Native.MonitorDefaultToPrimary);
        return monitor != IntPtr.Zero && monitor == primary;
    }
}

public static class WindowActions
{
    public static void Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
        {
            return;
        }

        if (Native.IsIconic(hwnd))
        {
            Native.ShowWindow(hwnd, Native.SwRestore);
        }
        else if (!Native.IsWindowVisible(hwnd))
        {
            Native.ShowWindow(hwnd, Native.SwShowNoActivate);
        }

        var currentThread = Native.GetCurrentThreadId();
        var fg = Native.GetForegroundWindow();
        var fgThread = fg == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(fg, out _);
        var targetThread = Native.GetWindowThreadProcessId(hwnd, out _);
        var attachedFg = fgThread != 0 && fgThread != currentThread
                         && Native.AttachThreadInput(currentThread, fgThread, true);
        var attachedTarget = targetThread != 0 && targetThread != currentThread
                             && Native.AttachThreadInput(currentThread, targetThread, true);
        try
        {
            Native.AllowSetForegroundWindow(unchecked((uint)-1));
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
            Native.SetFocus(hwnd);
            if (Native.GetForegroundWindow() != hwnd)
            {
                Native.SwitchToThisWindow(hwnd, true);
            }
        }
        finally
        {
            if (attachedTarget)
            {
                Native.AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedFg)
            {
                Native.AttachThreadInput(currentThread, fgThread, false);
            }
        }
    }

    public static void Minimize(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            Native.ShowWindow(hwnd, Native.SwMinimize);
        }
    }

    public static void Close(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            Native.PostMessage(hwnd, Native.WmClose, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "ShellExperienceHost", "StartMenuExperienceHost",
        "SearchHost", "dwm", "csrss", "winlogon", "sihost", "taskhostw", "RuntimeBroker",
        "LockApp", "TextInputHost", "System", "Idle", "Registry", "smss", "services", "lsass", "wininit",
    };

    public static bool IsProtectedProcessName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ProtectedProcessNames.Contains(name);

    /// <summary>Forcefully terminates a process and its child processes (used by the "Завершити" menu action).</summary>
    public static bool TerminateProcessTree(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited || IsProtectedProcessName(process.ProcessName))
            {
                return false;
            }

            process.Kill(entireProcessTree: true);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception
                                       or NotSupportedException or PlatformNotSupportedException)
        {
            AppLog.Error($"Не вдалося завершити процес {pid}", ex);
            return false;
        }
    }
}
