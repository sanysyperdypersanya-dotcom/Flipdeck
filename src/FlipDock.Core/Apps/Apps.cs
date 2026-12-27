using System.Diagnostics;
using FlipDock.Core.Localization;

namespace FlipDock.Core.Apps;

/// <summary>A pinned application. Launch fields are copied at pin time so a pin survives catalog rescans.</summary>
public sealed class PinnedApp
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string? AppUserModelId { get; set; }
    public string? IconSource { get; set; }

    public const string AumidPrefix = "aumid:";
    public const string ExePrefix = "exe:";
    public const string ShortcutPrefix = "shortcut:";
    public const string AppsFolderTargetPrefix = "shell:AppsFolder\\";

    public static string AumidId(string aumid) => AumidPrefix + aumid.Trim().ToLowerInvariant();

    public static string ExeId(string path) => ExePrefix + NormalizePath(path);

    public static string ShortcutId(string path) => ShortcutPrefix + NormalizePath(path);

    public static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim()).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.Trim().ToLowerInvariant();
        }
    }

    public static string DefaultName(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return Loc.T("Без назви");
        }

        var name = target.StartsWith(AppsFolderTargetPrefix, StringComparison.OrdinalIgnoreCase)
            ? target[AppsFolderTargetPrefix.Length..]
            : target;

        try
        {
            var fileName = Path.GetFileName(name.TrimEnd('\\', '/'));
            return string.IsNullOrWhiteSpace(fileName) ? name : fileName;
        }
        catch (ArgumentException)
        {
            return name;
        }
    }

    public PinnedApp Clone() => (PinnedApp)MemberwiseClone();
}

/// <summary>An entry of the application catalog (Start Menu shortcut, AppsFolder item or a manually added file).</summary>
public sealed class CatalogApp
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string? AppUserModelId { get; set; }
    public string? IconSource { get; set; }
    public string Kind { get; set; } = "shortcut";

    public PinnedApp ToPinnedApp() => new()
    {
        Id = Id,
        Name = Name,
        Target = Target,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        AppUserModelId = AppUserModelId,
        IconSource = IconSource,
    };
}

public sealed record LaunchCommand(string FileName, string Arguments, string? WorkingDirectory);

public static class LaunchCommandBuilder
{
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();

    /// <summary>Returns null when the pinned app can be launched; otherwise a user-facing error.</summary>
    public static string? Validate(PinnedApp app)
    {
        if (string.IsNullOrWhiteSpace(app.Name) && string.IsNullOrWhiteSpace(app.Target) && string.IsNullOrWhiteSpace(app.AppUserModelId))
        {
            return Loc.T("Елемент не має назви або цілі запуску.");
        }

        if (!string.IsNullOrWhiteSpace(app.AppUserModelId))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(app.Target))
        {
            return Loc.T("«{0}» не має цілі запуску.", app.Name);
        }

        var target = app.Target.Trim();
        if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (target.IndexOfAny(InvalidPathChars) >= 0)
        {
            return Loc.T("«{0}» має некоректний шлях.", app.Name);
        }

        if (!File.Exists(target) && !Directory.Exists(target))
        {
            return Loc.T("«{0}»: ціль не знайдено — {1}", app.Name, target);
        }

        return null;
    }

    public static LaunchCommand Build(PinnedApp app)
    {
        if (!string.IsNullOrWhiteSpace(app.AppUserModelId))
        {
            return new LaunchCommand(
                "explorer.exe",
                PinnedApp.AppsFolderTargetPrefix + app.AppUserModelId.Trim(),
                null);
        }

        var workingDirectory = string.IsNullOrWhiteSpace(app.WorkingDirectory) ? null : app.WorkingDirectory.Trim();
        return new LaunchCommand(app.Target.Trim(), app.Arguments ?? string.Empty, workingDirectory);
    }
}

public sealed record LaunchResult(bool Success, string? Error);

/// <summary>Launches pinned apps through the Windows shell (default handler, arguments, working directory).</summary>
public sealed class LaunchService
{
    public LaunchResult Launch(PinnedApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var error = LaunchCommandBuilder.Validate(app);
        if (error is not null)
        {
            return new LaunchResult(false, error);
        }

        try
        {
            var command = LaunchCommandBuilder.Build(app);
            var startInfo = new ProcessStartInfo
            {
                FileName = command.FileName,
                Arguments = command.Arguments,
                UseShellExecute = true,
            };
            if (!string.IsNullOrWhiteSpace(command.WorkingDirectory) && Directory.Exists(command.WorkingDirectory))
            {
                startInfo.WorkingDirectory = command.WorkingDirectory;
            }

            Process.Start(startInfo);
            return new LaunchResult(true, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new LaunchResult(false, Loc.T("Не вдалося запустити «{0}»: {1}", app.Name, ex.Message));
        }
    }
}
