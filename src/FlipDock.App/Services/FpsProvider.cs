using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using FlipDock.Core.Localization;

namespace FlipDock.App.Services;

public sealed record FpsSample(double? Fps, bool FromRtss, string Source);

/// <summary>
/// FPS source for the bar. Real per-game FPS is taken from RivaTuner Statistics Server shared memory
/// ("RTSSSharedMemoryV2") when RTSS/MSI Afterburner is running and the foreground app is tracked.
/// Otherwise it falls back to the primary display's current refresh rate (clearly reported in the tooltip).
/// </summary>
public sealed class FpsProvider
{
    public FpsProvider()
    {
        RefreshRate = ReadRefreshRate();
    }

    public int RefreshRate { get; }

    public FpsSample Sample()
    {
        var rtss = RtssFpsReader.TryReadForegroundFps();
        if (rtss is > 0)
        {
            return new FpsSample(Math.Round(rtss.Value), true, "RTSS");
        }

        return new FpsSample(RefreshRate > 0 ? RefreshRate : null, false, Loc.T("частота оновлення екрана"));
    }

    private static int ReadRefreshRate()
    {
        try
        {
            var mode = new DEVMODE
            {
                dmSize = (short)Marshal.SizeOf<DEVMODE>(),
                dmDeviceName = string.Empty,
                dmFormName = string.Empty,
            };
            return EnumDisplaySettings(null, -1, ref mode) && mode.dmDisplayFrequency > 1
                ? mode.dmDisplayFrequency
                : 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Читання частоти оновлення екрана", ex);
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;

        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;

        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);
}

/// <summary>
/// Reads the current foreground application's FPS from RTSS shared memory.
/// Layout: header (signature/entry size/array offset/size at bytes 0,8,12,16) followed by fixed-size app entries:
/// pid at 0, name[260] at 4, flags at 264, time0 at 268, time1 at 272, frames at 276; FPS = frames / ((time1-time0)/1000).
/// All offsets are validated against the mapping size; any surprise simply means "no RTSS data".
/// </summary>
internal static class RtssFpsReader
{
    private const uint RtssSignature = 0x53535452; // 'RTSS'
    private const int EntryTime0Offset = 268;
    private const int EntryTime1Offset = 272;
    private const int EntryFramesOffset = 276;

    public static double? TryReadForegroundFps()
    {
        try
        {
            var foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return null;
            }

            Native.GetWindowThreadProcessId(foreground, out var pid);
            if (pid == 0)
            {
                return null;
            }

            using var map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            var length = view.Capacity;
            if (length < 1024)
            {
                return null;
            }

            if (view.ReadUInt32(0) != RtssSignature)
            {
                return null;
            }

            var entrySize = view.ReadInt32(8);
            var arrayOffset = view.ReadInt32(12);
            var arraySize = view.ReadInt32(16);
            if (entrySize < 300 || entrySize > 4096 || arraySize <= 0 || arraySize > 256 || arrayOffset < 64)
            {
                return null;
            }

            if (arrayOffset + (long)entrySize * arraySize > length)
            {
                return null;
            }

            for (var i = 0; i < arraySize; i++)
            {
                var offset = arrayOffset + i * entrySize;
                if (view.ReadInt32(offset) != (int)pid)
                {
                    continue;
                }

                var time0 = view.ReadInt32(offset + EntryTime0Offset);
                var time1 = view.ReadInt32(offset + EntryTime1Offset);
                var frames = view.ReadInt32(offset + EntryFramesOffset);
                var elapsed = time1 - time0;
                if (frames <= 0 || elapsed < 100)
                {
                    return null;
                }

                var fps = frames * 1000.0 / elapsed;
                return fps is > 0 and < 2000 ? fps : null;
            }
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }

        return null;
    }
}
