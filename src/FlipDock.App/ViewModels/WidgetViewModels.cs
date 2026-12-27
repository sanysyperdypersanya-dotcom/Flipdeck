using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using FlipDock.App.Services;
using FlipDock.Core.Localization;
using FlipDock.Core.Widgets;

namespace FlipDock.App.ViewModels;

/// <summary>Base class for live widgets shown in the bar's right-hand strip.</summary>
public abstract class WidgetViewModelBase : ObservableObject, IDisposable
{
    public abstract string TypeId { get; }

    protected bool IsActive { get; private set; }

    public void SetActive(bool active)
    {
        if (IsActive == active)
        {
            return;
        }

        IsActive = active;
        OnActiveChanged(active);
    }

    protected abstract void OnActiveChanged(bool active);

    public virtual void Dispose() => SetActive(false);
}

public sealed class ClockWidgetViewModel : WidgetViewModelBase
{
    private readonly DispatcherTimer _timer;
    private string _timeText = string.Empty;
    private string _dateText = string.Empty;
    private bool _isCalendarOpen;

    public ClockWidgetViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Update();
        Update();
    }

    public override string TypeId => WidgetTypes.Clock;

    public string TimeText
    {
        get => _timeText;
        private set => SetProperty(ref _timeText, value);
    }

    public string DateText
    {
        get => _dateText;
        private set => SetProperty(ref _dateText, value);
    }

    /// <summary>True while the calendar flyout is open; auto-hide keeps the bar visible meanwhile.</summary>
    public bool IsCalendarOpen
    {
        get => _isCalendarOpen;
        set => SetProperty(ref _isCalendarOpen, value);
    }

    protected override void OnActiveChanged(bool active)
    {
        if (active)
        {
            Update();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void Update()
    {
        var now = DateTime.Now;
        var culture = Loc.Culture;
        TimeText = now.ToString("HH:mm", culture);
        DateText = now.ToString("ddd, d MMM", culture);
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>
/// System widget: CPU load &amp; temperature, GPU load &amp; temperature, FPS and ping on the bar;
/// RAM, battery and data sources in the tooltip.
/// </summary>
public sealed class SystemWidgetViewModel : WidgetViewModelBase
{
    public const string PingTarget = "1.1.1.1";

    private readonly CpuSampler _cpu = new();
    private readonly HardwareMonitorService _hardware;
    private readonly FpsProvider _fps;
    private readonly DispatcherTimer _timer;
    private readonly Ping _ping = new();
    private int? _pingMs;
    private bool _pingInFlight;
    private bool _pingAttempted;
    private DateTime _lastPingAttempt = DateTime.MinValue;
    private string _line1Text = string.Empty;
    private string _line2Text = string.Empty;
    private string _toolTipText = string.Empty;

    public SystemWidgetViewModel(HardwareMonitorService hardware, FpsProvider fps)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _fps = fps ?? throw new ArgumentNullException(nameof(fps));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) =>
        {
            Update();
            _ = PingIfDueAsync();
        };
        Update();
    }

    public override string TypeId => WidgetTypes.System;

    public string Line1Text
    {
        get => _line1Text;
        private set => SetProperty(ref _line1Text, value);
    }

    public string Line2Text
    {
        get => _line2Text;
        private set => SetProperty(ref _line2Text, value);
    }

    public string ToolTipText
    {
        get => _toolTipText;
        private set => SetProperty(ref _toolTipText, value);
    }

    protected override void OnActiveChanged(bool active)
    {
        if (active)
        {
            Update();
            _timer.Start();
            _ = PingIfDueAsync();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void Update()
    {
        var cpu = _cpu.Sample();
        var snapshot = _hardware.Snapshot;
        var fps = _fps.Sample();

        var cpuTempText = snapshot.CpuTempC is > 0 ? $"{snapshot.CpuTempC.Value:0}°" : "—";
        string gpuPart;
        if (snapshot.GpuName is null)
        {
            gpuPart = Loc.T("ГП —");
        }
        else
        {
            var gpuTempText = snapshot.GpuTempC is > 0 ? $"{snapshot.GpuTempC.Value:0}°" : "—";
            gpuPart = Loc.T("ГП {0:0}% {1}", snapshot.GpuLoad ?? 0, gpuTempText);
        }

        Line1Text = Loc.T("ЦП {0:0}% {1}   {2}", cpu, cpuTempText, gpuPart);

        var fpsText = fps.Fps is { } f ? $"{f:0}" : "—";
        var pingText = _pingMs is { } ms ? Loc.T("{0} мс", ms) : (_pingAttempted ? "—" : "…");
        Line2Text = Loc.T("FPS {0} · Пінг {1}", fpsText, pingText);
        ToolTipText = BuildToolTip(cpu, snapshot, fps, pingText);
    }

    private static string BuildToolTip(double cpuLoad, HardwareSnapshot snapshot, FpsSample fps, string pingText)
    {
        var cpuTemp = snapshot.CpuTempC is > 0 ? $"{snapshot.CpuTempC.Value:0} °C" : Loc.T("температура —");
        var lines = new List<string>
        {
            Loc.T("ЦП: {0:0}% · {1}", cpuLoad, cpuTemp),
        };

        if (snapshot.GpuName is not null)
        {
            var gpuTemp = snapshot.GpuTempC is > 0 ? $"{snapshot.GpuTempC.Value:0} °C" : Loc.T("температура —");
            lines.Add(Loc.T("ГП: {0} · {1:0}% · {2}", snapshot.GpuName, snapshot.GpuLoad ?? 0, gpuTemp));
        }

        var (used, total) = SystemMetrics.Memory();
        var (batteryPresent, batteryPercent, charging) = SystemMetrics.Battery();
        var memoryLine = total > 0 ? Loc.T("RAM: {0:0.0}/{1:0.0} ГБ", used, total) : "RAM: —";
        if (batteryPresent)
        {
            memoryLine += Loc.T(" · Батарея: {0}%", batteryPercent) + (charging ? Loc.T(" (заряджання)") : string.Empty);
        }

        lines.Add(memoryLine);
        lines.Add(fps.FromRtss
            ? Loc.T("FPS: {0:0} — RTSS (активна гра)", fps.Fps ?? 0)
            : Loc.T("FPS: {0:0} — {1}; реальний FPS гри показується, коли запущено RTSS / MSI Afterburner", fps.Fps ?? 0, fps.Source));
        lines.Add(Loc.T("Пінг {0}: {1}", PingTarget, pingText));

        if (snapshot.CpuTempC is null)
        {
            lines.Add(Loc.T("Температура ЦП і кулери материнської плати: перезапустіть FlipDock від імені адміністратора (трей → «Перезапустити від імені адміністратора…»)."));
        }

        return string.Join("\n", lines);
    }

    private async Task PingIfDueAsync()
    {
        if (_pingInFlight)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (now - _lastPingAttempt < TimeSpan.FromMilliseconds(2500))
        {
            return;
        }

        _lastPingAttempt = now;
        _pingInFlight = true;
        _pingAttempted = true;
        try
        {
            var reply = await _ping.SendPingAsync(PingTarget, 1200);
            _pingMs = reply.Status == IPStatus.Success ? (int)Math.Round((double)reply.RoundtripTime) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _pingMs = null;
        }
        finally
        {
            _pingInFlight = false;
        }

        if (IsActive)
        {
            Update();
        }
    }

    public override void Dispose()
    {
        _timer.Stop();
        _ping.Dispose();
        base.Dispose();
    }
}

/// <summary>Fan speeds widget: GPU fans first, then motherboard/CPU/case fans when available.</summary>
public sealed class FansWidgetViewModel : WidgetViewModelBase
{
    private readonly HardwareMonitorService _hardware;
    private readonly DispatcherTimer _timer;
    private string _line1Text = Loc.T("Кулери —");
    private string _line2Text = string.Empty;
    private string _toolTipText = string.Empty;

    public FansWidgetViewModel(HardwareMonitorService hardware)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _timer.Tick += (_, _) => Update();
        Update();
    }

    public override string TypeId => WidgetTypes.Fans;

    public string Line1Text
    {
        get => _line1Text;
        private set => SetProperty(ref _line1Text, value);
    }

    public string Line2Text
    {
        get => _line2Text;
        private set => SetProperty(ref _line2Text, value);
    }

    public string ToolTipText
    {
        get => _toolTipText;
        private set => SetProperty(ref _toolTipText, value);
    }

    protected override void OnActiveChanged(bool active)
    {
        if (active)
        {
            Update();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void Update()
    {
        var fans = _hardware.Snapshot.Fans;
        if (fans.Count == 0)
        {
            Line1Text = Loc.T("Кулери —");
            Line2Text = Loc.T("немає даних");
            ToolTipText = Loc.T(
                "Оберти кулерів не знайдено. Якщо вентилятори підключені до материнської плати, перезапустіть FlipDock від імені адміністратора (трей → «Перезапустити від імені адміністратора…»), щоб драйвер датчиків їх побачив.");
            return;
        }

        var parts = fans.Select(f => $"{f.ShortName()} {f.Rpm:0}").ToList();
        Line1Text = string.Join(" · ", parts.Take(2));
        Line2Text = parts.Count > 2 ? string.Join(" · ", parts.Skip(2).Take(2)) : string.Empty;

        var text = Loc.T("Оберти кулерів (об/хв):\n") +
                   string.Join("\n", fans.Select(f => $"• {f.ShortName()} — {f.Rpm:0}  ({f.Hardware}: {f.Sensor})"));
        if (!fans.Any(f => !f.IsGpu))
        {
            text += "\n" + Loc.T("Кулери материнської плати (ЦП/корпус) недоступні без прав адміністратора: трей → «Перезапустити від імені адміністратора…».");
        }

        ToolTipText = text;
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>Month grid shown in the clock flyout.</summary>
public sealed class CalendarFlyoutViewModel : ObservableObject
{
    private readonly DateTime _today;
    private DateTime _month;

    public CalendarFlyoutViewModel(DateTime today)
    {
        _today = today.Date;
        _month = new DateTime(today.Year, today.Month, 1);
        Rebuild();
    }

    public ObservableCollection<CalendarDay> Days { get; } = [];

    public string MonthTitle
    {
        get
        {
            var culture = Loc.Culture;
            var text = _month.ToString("LLLL yyyy", culture);
            return text.Length == 0 ? text : char.ToUpper(text[0], culture) + text[1..];
        }
    }

    public void ResetToToday()
    {
        _month = new DateTime(_today.Year, _today.Month, 1);
        Rebuild();
    }

    public void Move(int months)
    {
        _month = _month.AddMonths(months);
        Rebuild();
    }

    private void Rebuild()
    {
        Days.Clear();
        foreach (var day in CalendarMonth.Build(_month.Year, _month.Month, _today))
        {
            Days.Add(day);
        }

        OnPropertyChanged(nameof(MonthTitle));
    }
}
