using System.Text.Json;
using FlipDock.Core.Apps;
using FlipDock.Core.Input;
using FlipDock.Core.Localization;
using FlipDock.Core.Storage;
using FlipDock.Core.Widgets;

namespace FlipDock.Core.Settings;

public enum ThemeMode
{
    System,
    Dark,
    Light,
}

public enum AppLanguage
{
    Ukrainian,
    English,
}

public enum PanelVisualStyle
{
    /// <summary>One compact rounded capsule with app icons and widgets together.</summary>
    Capsule,

    /// <summary>Each app icon sits on its own rounded tile; widgets keep their separate block.</summary>
    IconTiles,
}

public sealed class PanelSettings
{
    public const int MinHeight = 36;
    public const int MaxHeight = 96;

    /// <summary>Bar height in DIPs.</summary>
    public int Height { get; set; } = 52;

    /// <summary>Visual style of the upper panel.</summary>
    public PanelVisualStyle TopVisualStyle { get; set; } = PanelVisualStyle.Capsule;

    /// <summary>Visual style of the lower dock (kept for settings compatibility; the bottom dock is removed).</summary>
    public PanelVisualStyle BottomVisualStyle { get; set; } = PanelVisualStyle.Capsule;

    /// <summary>Animate icon reordering on the panel.</summary>
    public bool AnimateReorder { get; set; } = true;

    /// <summary>Animate app launch with a macOS-style icon bounce.</summary>
    public bool AnimateLaunch { get; set; } = true;

    public bool HideInFullscreen { get; set; } = true;

    /// <summary>When true FlipDock retracts the top bar (no work-area reservation) and reveals it on top-edge hover.</summary>
    public bool AutoHideTop { get; set; }

    /// <summary>
    /// When true (and the bottom dock exists) open windows are split between the two FlipDock bars:
    /// apps launched from the top bar are shown only there; everything else (bottom dock, desktop, Start)
    /// is shown only on the bottom dock. When false every bar lists all running windows.
    /// </summary>
    public bool SeparateRunning { get; set; }

    /// <summary>When true the FlipDock dock replaces the native taskbar at the bottom (native taskbar is auto-hidden).</summary>
    public bool ReplaceTaskbar { get; set; }

    /// <summary>Whether the native taskbar was already auto-hidden before FlipDock enabled the replace mode.</summary>
    public bool NativeTaskbarWasAutoHide { get; set; }

    /// <summary>True while FlipDock has switched the native taskbar to auto-hide; used to restore it safely.</summary>
    public bool NativeTaskbarForcedAutoHide { get; set; }
}

public sealed class FaceConfig
{
    public const int MaxTitleLength = 40;

    public string Title { get; set; } = string.Empty;
    public List<PinnedApp> PinnedApps { get; set; } = [];
    public List<WidgetConfig> Widgets { get; set; } = [];

    public static FaceConfig CreateDefault(int index) => index == 1
        ? new FaceConfig
        {
            Title = Loc.T("Сторона 2"),
            Widgets = [WidgetTypes.CreateDefault(WidgetTypes.Clock)!],
        }
        : new FaceConfig
        {
            Title = Loc.T("Сторона 1"),
            Widgets =
            [
                WidgetTypes.CreateDefault(WidgetTypes.Clock)!,
                WidgetTypes.CreateDefault(WidgetTypes.System)!,
                WidgetTypes.CreateDefault(WidgetTypes.Fans)!,
            ],
        };
}

public class AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public string Hotkey { get; set; } = HotkeyGesture.DefaultText;
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public AppLanguage Language { get; set; } = AppLanguage.Ukrainian;
    public int ActiveFace { get; set; }
    public PanelSettings Panel { get; set; } = new();
    public List<FaceConfig> Faces { get; set; } =
    [
        FaceConfig.CreateDefault(0),
        FaceConfig.CreateDefault(1),
    ];

    /// <summary>Deep copy through the same JSON contract, used by the settings editor for staged edits.</summary>
    public AppSettings Clone()
    {
        var json = JsonSerializer.Serialize(this, AtomicJsonFile.Options);
        return JsonSerializer.Deserialize<AppSettings>(json, AtomicJsonFile.Options) ?? new AppSettings();
    }
}

/// <summary>Edits a face's pinned list; shared by the settings window, panel badges and drag-and-drop.</summary>
public static class FaceEditing
{
    /// <summary>Normalizes the app and appends it unless an app with the same id is already pinned on the face.</summary>
    public static bool AddPinned(FaceConfig face, PinnedApp app)
    {
        ArgumentNullException.ThrowIfNull(face);
        ArgumentNullException.ThrowIfNull(app);
        SettingsNormalizer.NormalizePinnedApp(app);
        if (face.PinnedApps.Any(p => string.Equals(p.Id, app.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        face.PinnedApps.Add(app);
        return true;
    }

    /// <summary>Moves a pinned app to its final index (0-based) on the face. Returns false when nothing changes.</summary>
    public static bool MovePinned(FaceConfig face, string id, int targetIndex)
    {
        ArgumentNullException.ThrowIfNull(face);
        var from = face.PinnedApps.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (from < 0)
        {
            return false;
        }

        var to = Math.Clamp(targetIndex, 0, face.PinnedApps.Count - 1);
        if (to == from)
        {
            return false;
        }

        var app = face.PinnedApps[from];
        face.PinnedApps.RemoveAt(from);
        face.PinnedApps.Insert(to, app);
        return true;
    }
}

/// <summary>Repairs loaded or edited settings: exactly two faces, valid ids and known widget types, clamped sizes.</summary>
public static class SettingsNormalizer
{
    public static AppSettings Normalize(AppSettings? settings)
    {
        var value = settings ?? new AppSettings();
        value.Version = AppSettings.CurrentVersion;
        value.Hotkey = string.IsNullOrWhiteSpace(value.Hotkey) ? HotkeyGesture.DefaultText : value.Hotkey.Trim();
        if (!Enum.IsDefined(value.Theme))
        {
            value.Theme = ThemeMode.System;
        }

        if (!Enum.IsDefined(value.Language))
        {
            value.Language = AppLanguage.Ukrainian;
        }

        value.ActiveFace = value.ActiveFace == 1 ? 1 : 0;
        value.Panel ??= new PanelSettings();
        value.Panel.Height = Math.Clamp(value.Panel.Height, PanelSettings.MinHeight, PanelSettings.MaxHeight);
        if (!Enum.IsDefined(value.Panel.TopVisualStyle))
        {
            value.Panel.TopVisualStyle = PanelVisualStyle.Capsule;
        }

        if (!Enum.IsDefined(value.Panel.BottomVisualStyle))
        {
            value.Panel.BottomVisualStyle = PanelVisualStyle.Capsule;
        }

        value.Faces ??= [];
        while (value.Faces.Count < 2)
        {
            value.Faces.Add(FaceConfig.CreateDefault(value.Faces.Count));
        }

        if (value.Faces.Count > 2)
        {
            value.Faces.RemoveRange(2, value.Faces.Count - 2);
        }

        for (var i = 0; i < value.Faces.Count; i++)
        {
            NormalizeFace(value.Faces[i], i);
        }

        return value;
    }

    public static AppSettings NormalizeDeep(AppSettings? settings) => Normalize(settings?.Clone() ?? new AppSettings());

    private static void NormalizeFace(FaceConfig face, int index)
    {
        face.Title = string.IsNullOrWhiteSpace(face.Title) ? Loc.T("Сторона {0}", index + 1) : face.Title.Trim();
        if (face.Title.Length > FaceConfig.MaxTitleLength)
        {
            face.Title = face.Title[..FaceConfig.MaxTitleLength];
        }

        face.PinnedApps ??= [];
        var pinned = new List<PinnedApp>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in face.PinnedApps)
        {
            if (app is null)
            {
                continue;
            }

            NormalizePinnedApp(app);
            if (app.Target.Length == 0 && string.IsNullOrWhiteSpace(app.AppUserModelId))
            {
                continue;
            }

            if (seenIds.Add(app.Id))
            {
                pinned.Add(app);
            }
        }

        face.PinnedApps = pinned;

        face.Widgets ??= [];
        var widgets = new List<WidgetConfig>();
        var seenWidgetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var widget in face.Widgets)
        {
            if (widget is null || !WidgetTypes.IsKnown(widget.Type))
            {
                continue;
            }

            widget.Type = widget.Type.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(widget.Id))
            {
                widget.Id = Guid.NewGuid().ToString("N");
            }
            else
            {
                widget.Id = widget.Id.Trim();
            }

            if (seenWidgetIds.Add(widget.Id))
            {
                widgets.Add(widget);
            }
        }

        face.Widgets = widgets;
    }

    public static void NormalizePinnedApp(PinnedApp app)
    {
        app.Target = (app.Target ?? string.Empty).Trim();
        app.Name = (app.Name ?? string.Empty).Trim();
        app.Arguments ??= string.Empty;
        app.WorkingDirectory = (app.WorkingDirectory ?? string.Empty).Trim();
        app.AppUserModelId = string.IsNullOrWhiteSpace(app.AppUserModelId) ? null : app.AppUserModelId.Trim();

        var aumid = app.AppUserModelId;
        if (aumid is null && app.Target.StartsWith(PinnedApp.AppsFolderTargetPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var rel = app.Target[PinnedApp.AppsFolderTargetPrefix.Length..].Trim();
            if (rel.Length > 0)
            {
                aumid = rel;
            }
        }

        if (aumid is not null)
        {
            app.AppUserModelId = aumid;
            if (app.Target.Length == 0)
            {
                app.Target = PinnedApp.AppsFolderTargetPrefix + aumid;
            }
        }

        if (string.IsNullOrWhiteSpace(app.Id))
        {
            app.Id = aumid is not null
                ? PinnedApp.AumidId(aumid)
                : app.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? PinnedApp.ShortcutId(app.Target)
                    : PinnedApp.ExeId(app.Target);
        }
        else
        {
            app.Id = app.Id.Trim();
        }

        if (app.Name.Length == 0)
        {
            app.Name = aumid ?? PinnedApp.DefaultName(app.Target);
        }

        if (app.Name.Length > 80)
        {
            app.Name = app.Name[..80];
        }

        if (string.IsNullOrWhiteSpace(app.IconSource))
        {
            app.IconSource = aumid is not null ? PinnedApp.AumidPrefix + aumid : app.Target;
        }
    }
}

public sealed record SettingsLoadResult(AppSettings Settings, string? Warning, bool CreatedDefaults);

/// <summary>Loads and atomically writes settings.json, recovering from corrupt or unsupported files.</summary>
public sealed class SettingsStore
{
    public SettingsStore(string? directory = null)
    {
        var dataDirectory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FlipDock");
        FilePath = Path.Combine(dataDirectory, "settings.json");
    }

    public string FilePath { get; }

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new SettingsLoadResult(SettingsNormalizer.Normalize(new AppSettings()), null, CreatedDefaults: true);
        }

        try
        {
            var settings = AtomicJsonFile.Read<AppSettings>(FilePath);
            if (settings is null)
            {
                return Recover(Loc.T("файл порожній"));
            }

            if (settings.Version != AppSettings.CurrentVersion)
            {
                return Recover(Loc.T("непідтримувана версія {0}", settings.Version));
            }

            return new SettingsLoadResult(SettingsNormalizer.Normalize(settings), null, CreatedDefaults: false);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return Recover(Loc.T("помилка читання: {0}", ex.Message));
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsNormalizer.Normalize(settings);
        AtomicJsonFile.Write(FilePath, normalized);
    }

    private SettingsLoadResult Recover(string reason)
    {
        var backup = AtomicJsonFile.TryQuarantine(FilePath);
        var warning = backup is null
            ? Loc.T("Не вдалося прочитати settings.json ({0}). Застосовано типові налаштування.", reason)
            : Loc.T("Файл settings.json пошкоджено ({0}). Його перенесено в {1}, застосовано типові налаштування.", reason, Path.GetFileName(backup));
        return new SettingsLoadResult(SettingsNormalizer.Normalize(new AppSettings()), warning, CreatedDefaults: true);
    }

    private static bool IsRecoverable(Exception ex) =>
        ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException;
}
