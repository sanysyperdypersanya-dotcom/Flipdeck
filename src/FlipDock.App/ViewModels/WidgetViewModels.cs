using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using FlipDock.App.Services;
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
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");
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
        TimeText = now.ToString("HH:mm", Culture);
        DateText = now.ToString("ddd, d MMM", Culture);
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

public sealed class SystemWidgetViewModel : WidgetViewModelBase
{
    private readonly CpuSampler _cpu = new();
    private readonly DispatcherTimer _timer;
    private string _cpuText = "ЦП —";
    private string _memoryText = string.Empty;
    private string _batteryText = string.Empty;
    private Visibility _batteryVisibility = Visibility.Collapsed;

    public SystemWidgetViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Update();
        Update();
    }

    public override string TypeId => WidgetTypes.System;

    public string CpuText
    {
        get => _cpuText;
        private set => SetProperty(ref _cpuText, value);
    }

    public string MemoryText
    {
        get => _memoryText;
        private set => SetProperty(ref _memoryText, value);
    }

    public string BatteryText
    {
        get => _batteryText;
        private set => SetProperty(ref _batteryText, value);
    }

    public Visibility BatteryVisibility
    {
        get => _batteryVisibility;
        private set => SetProperty(ref _batteryVisibility, value);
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
        var cpu = _cpu.Sample();
        CpuText = $"ЦП {cpu:0}%";
        var (used, total) = SystemMetrics.Memory();
        if (total > 0)
        {
            MemoryText = $"RAM {used:0.0}/{total:0.0} ГБ";
        }

        var (present, percent, charging) = SystemMetrics.Battery();
        BatteryVisibility = present ? Visibility.Visible : Visibility.Collapsed;
        if (present)
        {
            BatteryText = charging ? $"Бат. {percent}% ⚡" : $"Бат. {percent}%";
        }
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
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");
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
            var text = _month.ToString("LLLL yyyy", Culture);
            return text.Length == 0 ? text : char.ToUpper(text[0], Culture) + text[1..];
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
