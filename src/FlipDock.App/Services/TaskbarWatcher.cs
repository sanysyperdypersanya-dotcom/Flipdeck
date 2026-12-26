using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace FlipDock.App.Services;

/// <summary>
/// Global low-level mouse hook that detects a double-click on the native Windows taskbar
/// (empty area or task buttons, but never the notification area / tray, where double-click opens tray apps).
/// The hook never swallows input; it only reports the gesture to the UI dispatcher.
/// </summary>
public sealed class TaskbarWatcher : IDisposable
{
    private const int WhMouseLl = 14;
    private const int WmLeftButtonDown = 0x0201;
    private const uint GaRoot = 2;
    private const int SmCxDoubleClk = 36;
    private const int SmCyDoubleClk = 37;
    private const string NativeTaskbarClass = "Shell_TrayWnd";

    private static readonly string[] ExcludedTaskbarClasses =
    [
        "TrayNotifyWnd", "SysPager", "ToolbarWindow32", "Start", "StartButton",
    ];

    private readonly Dispatcher _dispatcher;
    private readonly HookProc _procedure;
    private readonly IntPtr _hook;
    private readonly uint _doubleClickTime;
    private readonly int _doubleClickWidth;
    private readonly int _doubleClickHeight;
    private uint _lastDownTick;
    private POINT _lastDownPoint;
    private bool _hasLastDown;

    public TaskbarWatcher(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _doubleClickTime = Math.Max(200, GetDoubleClickTime());
        _doubleClickWidth = Math.Max(2, GetSystemMetrics(SmCxDoubleClk));
        _doubleClickHeight = Math.Max(2, GetSystemMetrics(SmCyDoubleClk));
        _procedure = Callback;

        var moduleName = Process.GetCurrentProcess().MainModule?.ModuleName;
        var module = string.IsNullOrEmpty(moduleName) ? IntPtr.Zero : GetModuleHandle(moduleName);
        _hook = SetWindowsHookEx(WhMouseLl, _procedure, module, 0);
        if (_hook == IntPtr.Zero)
        {
            AppLog.Error($"Не вдалося встановити хук миші для подвійного кліку по панелі завдань (код {Marshal.GetLastWin32Error()}). " +
                         "Перемикання режиму доступне через трей і налаштування.");
        }
    }

    public bool IsActive => _hook != IntPtr.Zero;

    public event Action? DoubleClicked;

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WmLeftButtonDown)
        {
            try
            {
                var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                var now = unchecked((uint)Environment.TickCount);
                var isSecondClick = _hasLastDown
                                    && unchecked(now - _lastDownTick) <= _doubleClickTime
                                    && Math.Abs(info.Point.X - _lastDownPoint.X) <= _doubleClickWidth
                                    && Math.Abs(info.Point.Y - _lastDownPoint.Y) <= _doubleClickHeight;

                if (isSecondClick)
                {
                    _hasLastDown = false;
                    if (IsNativeTaskbar(info.Point))
                    {
                        // Never do real work inside the hook callback: queue it to the UI dispatcher.
                        _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(RaiseDoubleClicked));
                    }
                }
                else
                {
                    _hasLastDown = true;
                    _lastDownTick = now;
                    _lastDownPoint = info.Point;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("Помилка хука миші", ex);
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void RaiseDoubleClicked()
    {
        try
        {
            DoubleClicked?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Помилка обробки подвійного кліку по панелі завдань", ex);
        }
    }

    private static bool IsNativeTaskbar(POINT point)
    {
        var hit = WindowFromPoint(point);
        if (hit == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hit, GaRoot);
        if (root == IntPtr.Zero)
        {
            return false;
        }

        if (!string.Equals(ClassName(root), NativeTaskbarClass, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        for (var current = hit; current != IntPtr.Zero && current != root; current = GetParent(current))
        {
            var className = ClassName(current);
            if (ExcludedTaskbarClasses.Any(excluded =>
                    string.Equals(className, excluded, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        return true;
    }

    private static string ClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(128);
        var length = GetClassName(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
        }

        GC.KeepAlive(_procedure);
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public POINT Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
