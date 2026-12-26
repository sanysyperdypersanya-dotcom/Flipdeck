using System.Threading;

namespace FlipDock.App;

/// <summary>Single-instance guard: the first instance owns a mutex and listens for activation signals from later launches.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activation;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread? _listener;

    public SingleInstance(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, $"Local\\{name}.Mutex", out var createdNew);
        IsFirstInstance = createdNew;
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{name}.Activate");

        if (IsFirstInstance)
        {
            _listener = new Thread(ListenLoop) { IsBackground = true, Name = "FlipDock activation listener" };
            _listener.Start();
        }
    }

    public bool IsFirstInstance { get; }

    public event Action? Activated;

    public void SignalExisting()
    {
        try
        {
            _activation.Set();
        }
        catch (Exception ex)
        {
            AppLog.Error("Не вдалося надіслати сигнал активному екземпляру", ex);
        }
    }

    private void ListenLoop()
    {
        var handles = new WaitHandle[] { _activation, _cts.Token.WaitHandle };
        while (true)
        {
            int index;
            try
            {
                index = WaitHandle.WaitAny(handles);
            }
            catch (Exception ex)
            {
                AppLog.Error("Помилка очікування сигналу активації", ex);
                return;
            }

            if (index == 1)
            {
                return;
            }

            try
            {
                Activated?.Invoke();
            }
            catch (Exception ex)
            {
                AppLog.Error("Помилка обробки активації", ex);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _activation.Dispose();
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
