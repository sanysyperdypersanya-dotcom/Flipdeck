namespace FlipDock.App;

/// <summary>
/// Single-instance guard: the first instance owns a mutex and listens for activation signals from later
/// launches and for "takeover" requests (used when relaunching elevated as administrator).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activation;
    private readonly EventWaitHandle _takeover;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread? _listener;

    public SingleInstance(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, $"Local\\{name}.Mutex", out var createdNew);
        IsFirstInstance = createdNew;
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{name}.Activate");
        _takeover = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{name}.Takeover");

        if (IsFirstInstance)
        {
            _listener = new Thread(ListenLoop) { IsBackground = true, Name = "FlipDock activation listener" };
            _listener.Start();
        }
    }

    public bool IsFirstInstance { get; }

    /// <summary>Raised on the listener thread when another launch wants this instance to show its settings.</summary>
    public event Action? Activated;

    /// <summary>Raised on the listener thread when an elevated relaunch asks this instance to exit.</summary>
    public event Action? TakeoverRequested;

    public static void SignalActivate(string name) => Signal($"Local\\{name}.Activate");

    public static void SignalTakeover(string name) => Signal($"Local\\{name}.Takeover");

    private static void Signal(string eventName)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(eventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Не вдалося надіслати сигнал активному екземпляру", ex);
        }
    }

    private void ListenLoop()
    {
        var handles = new WaitHandle[] { _activation, _takeover, _cts.Token.WaitHandle };
        while (true)
        {
            int index;
            try
            {
                index = WaitHandle.WaitAny(handles);
            }
            catch (Exception ex)
            {
                AppLog.Error("Помилка очікування сигналу екземпляра", ex);
                return;
            }

            if (index == 2)
            {
                return;
            }

            try
            {
                if (index == 0)
                {
                    Activated?.Invoke();
                }
                else
                {
                    TakeoverRequested?.Invoke();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Помилка обробки сигналу екземпляра", ex);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _activation.Dispose();
        _takeover.Dispose();
        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }

        _mutex.Dispose();
        _cts.Dispose();
    }
}
