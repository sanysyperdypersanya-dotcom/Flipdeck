using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FlipDock.App.Services;

public interface IIconProvider
{
    ImageSource? GetIcon(string? iconSource);
}

/// <summary>Shell icons for files, shortcuts and packaged apps (AUMID), cached per icon source.</summary>
public sealed class IconService : IIconProvider
{
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiLargeIcon = 0x0;
    private const int SiigbfIconOnly = 0x4;
    private const int SiigbfBiggerSizeOk = 0x1;

    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetIcon(string? iconSource)
    {
        if (string.IsNullOrWhiteSpace(iconSource))
        {
            return null;
        }

        var key = iconSource.Trim();
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        ImageSource? image = null;
        try
        {
            image = key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase)
                ? LoadAumidIcon(key["aumid:".Length..])
                : LoadFileIcon(key);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error($"Не вдалося отримати іконку для «{key}»", ex);
        }

        _cache[key] = image;
        return image;
    }

    private static ImageSource? LoadAumidIcon(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return null;
        }

        return LoadShellItemIcon("shell:AppsFolder\\" + aumid.Trim())
               ?? LoadFileIcon("shell:AppsFolder\\" + aumid.Trim());
    }

    private static ImageSource? LoadShellItemIcon(string shellPath)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        var hr = Native.SHCreateItemFromParsingName(shellPath, IntPtr.Zero, ref iid, out var item);
        if (hr != 0 || item is not IShellItemImageFactory factory)
        {
            return null;
        }

        try
        {
            var size = new Native.SIZE { cx = 32, cy = 32 };
            if (factory.GetImage(size, SiigbfIconOnly | SiigbfBiggerSizeOk, out var hbitmap) != 0 || hbitmap == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hbitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                Native.DeleteObject(hbitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static ImageSource? LoadFileIcon(string path)
    {
        var info = new Native.SHFILEINFO();
        var result = Native.SHGetFileInfo(
            path, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), ShgfiIcon | ShgfiLargeIcon);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            Native.DestroyIcon(info.hIcon);
        }
    }
}
