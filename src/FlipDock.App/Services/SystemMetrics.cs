namespace FlipDock.App.Services;

/// <summary>Samples CPU load between two calls (GetSystemTimes deltas).</summary>
public sealed class CpuSampler
{
    private ulong _idle;
    private ulong _kernel;
    private ulong _user;
    private bool _hasPrevious;

    public double Sample()
    {
        if (!Native.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return 0;
        }

        var idle = idleTime.ToUInt64();
        var kernel = kernelTime.ToUInt64();
        var user = userTime.ToUInt64();

        if (!_hasPrevious || idle < _idle || kernel < _kernel || user < _user)
        {
            _idle = idle;
            _kernel = kernel;
            _user = user;
            _hasPrevious = true;
            return 0;
        }

        var idleDelta = idle - _idle;
        var totalDelta = (kernel - _kernel) + (user - _user);
        _idle = idle;
        _kernel = kernel;
        _user = user;

        if (totalDelta == 0)
        {
            return 0;
        }

        var busy = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        return Math.Clamp(100.0 * busy / totalDelta, 0, 100);
    }
}

public static class SystemMetrics
{
    public static (double UsedGb, double TotalGb) Memory()
    {
        var status = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
        {
            return (0, 0);
        }

        const double Gb = 1024.0 * 1024 * 1024;
        var total = status.ullTotalPhys / Gb;
        var used = (status.ullTotalPhys - status.ullAvailPhys) / Gb;
        return (used, total);
    }

    public static (bool Present, int Percent, bool Charging) Battery()
    {
        if (!Native.GetSystemPowerStatus(out var status))
        {
            return (false, 0, false);
        }

        var present = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
        var charging = (status.BatteryFlag & 8) != 0 || status.ACLineStatus == 1;
        return (present, status.BatteryLifePercent, charging);
    }
}
