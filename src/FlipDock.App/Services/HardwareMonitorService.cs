using FlipDock.Core.Localization;
using LibreHardwareMonitor.Hardware;

namespace FlipDock.App.Services;

public sealed record FanReading(string Hardware, string Sensor, double Rpm, bool IsGpu)
{
    /// <summary>Compact name for the bar: GPU fans become "ГП1", "ГП2"; others keep the sensor name.</summary>
    public string ShortName()
    {
        if (!IsGpu)
        {
            return Sensor;
        }

        var digits = new string(Sensor.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? Loc.T("ГП") : Loc.T("ГП") + digits;
    }
}

public sealed record HardwareSnapshot(
    double? CpuLoad,
    double? CpuTempC,
    string? GpuName,
    double? GpuLoad,
    double? GpuTempC,
    IReadOnlyList<FanReading> Fans)
{
    public static readonly HardwareSnapshot Empty = new(null, null, null, null, null, []);
}

/// <summary>
/// Background sensor polling through LibreHardwareMonitor: CPU/GPU temperatures and fan speeds (RPM).
/// GPU sensors work without elevation (NVAPI/ADL); CPU temperature and motherboard fans need admin rights.
/// </summary>
public sealed class HardwareMonitorService : IDisposable
{
    private readonly object _gate = new();
    private readonly Timer _timer;
    private Computer? _computer;
    private HardwareSnapshot _snapshot = HardwareSnapshot.Empty;
    private string? _lastError;
    private bool _disposed;

    public HardwareMonitorService()
    {
        // First poll is delayed slightly so window startup is not slowed down.
        _timer = new Timer(_ => Refresh(), null, TimeSpan.FromMilliseconds(1200), TimeSpan.FromMilliseconds(2000));
    }

    public HardwareSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public string? LastError => Volatile.Read(ref _lastError);

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _computer ??= CreateComputer();
                Volatile.Write(ref _snapshot, Read(_computer));
                Interlocked.Exchange(ref _lastError, null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                var message = ex.Message;
                if (!string.Equals(_lastError, message, StringComparison.Ordinal))
                {
                    Interlocked.Exchange(ref _lastError, message);
                    AppLog.Error("Опитування датчиків обладнання: " + message, ex);
                }
            }
        }
    }

    private static Computer CreateComputer()
    {
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
        };
        computer.Open();
        return computer;
    }

    private static HardwareSnapshot Read(Computer computer)
    {
        double? cpuLoad = null;
        double? cpuTemp = null;
        double? cpuTempFallback = null;
        double? gpuLoad = null;
        double? gpuTemp = null;
        string? gpuName = null;
        var fans = new List<FanReading>();

        foreach (var hardware in computer.Hardware)
        {
            Walk(hardware, hardware.HardwareType, ref cpuLoad, ref cpuTemp, ref cpuTempFallback, ref gpuLoad, ref gpuTemp, ref gpuName, fans);
        }

        cpuTemp ??= cpuTempFallback;
        var orderedFans = fans
            .OrderByDescending(f => f.IsGpu)
            .ThenBy(f => f.Sensor, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new HardwareSnapshot(cpuLoad, cpuTemp, gpuName, gpuLoad, gpuTemp, orderedFans);

        static void Walk(
            IHardware hardware,
            HardwareType rootType,
            ref double? cpuLoad,
            ref double? cpuTemp,
            ref double? cpuTempFallback,
            ref double? gpuLoad,
            ref double? gpuTemp,
            ref string? gpuName,
            List<FanReading> fans)
        {
            var isCpu = rootType == HardwareType.Cpu;
            var isGpu = rootType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
            if (isGpu && gpuName is null)
            {
                gpuName = hardware.Name;
            }

            hardware.Update();
            foreach (var sensor in hardware.Sensors)
            {
                var value = sensor.Value;
                if (value is null || float.IsNaN(value.Value) || float.IsInfinity(value.Value))
                {
                    continue;
                }

                var v = (double)value.Value;
                switch (sensor.SensorType)
                {
                    case SensorType.Temperature when v > 0 && v < 150:
                        if (isCpu)
                        {
                            var preferred = sensor.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                                            || sensor.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)
                                            || sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase);
                            if (preferred)
                            {
                                cpuTemp ??= v;
                            }
                            else
                            {
                                cpuTempFallback ??= v;
                            }
                        }
                        else if (isGpu && sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                        {
                            gpuTemp ??= v;
                        }

                        break;

                    case SensorType.Load when v >= 0 && v <= 100:
                        if (isCpu && sensor.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
                        {
                            cpuLoad = v;
                        }
                        else if (isGpu && sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                        {
                            gpuLoad ??= v;
                        }

                        break;

                    case SensorType.Fan when v > 0 && v < 20000:
                        fans.Add(new FanReading(hardware.Name, sensor.Name, Math.Round(v), isGpu));
                        break;
                }
            }

            foreach (var sub in hardware.SubHardware)
            {
                Walk(sub, rootType, ref cpuLoad, ref cpuTemp, ref cpuTempFallback, ref gpuLoad, ref gpuTemp, ref gpuName, fans);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer.Dispose();
            try
            {
                _computer?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("Закриття датчиків обладнання", ex);
            }

            _computer = null;
        }
    }
}
