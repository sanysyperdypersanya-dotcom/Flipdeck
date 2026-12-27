using FlipDock.Core.Apps;
using FlipDock.Core.Settings;
using FlipDock.Core.Widgets;

namespace FlipDock.Tests;

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FlipDockTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public sealed class SettingsStoreTests
{
    [Fact]
    public void Missing_file_returns_defaults_with_two_faces_and_clock_widget()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);

        var result = store.Load();

        Assert.True(result.CreatedDefaults);
        Assert.Null(result.Warning);
        Assert.Equal(2, result.Settings.Faces.Count);
        Assert.Equal("Ctrl+Alt+F", result.Settings.Hotkey);
        Assert.Equal(0, result.Settings.ActiveFace);
        Assert.Contains(result.Settings.Faces[0].Widgets, w => w.Type == WidgetTypes.Clock);
        Assert.Contains(result.Settings.Faces[0].Widgets, w => w.Type == WidgetTypes.System);
        Assert.Contains(result.Settings.Faces[0].Widgets, w => w.Type == WidgetTypes.Fans);
        Assert.Contains(result.Settings.Faces[1].Widgets, w => w.Type == WidgetTypes.Clock);
        Assert.DoesNotContain(result.Settings.Faces[1].Widgets, w => w.Type == WidgetTypes.System);
        Assert.DoesNotContain(result.Settings.Faces[1].Widgets, w => w.Type == WidgetTypes.Fans);
        Assert.Equal(PanelVisualStyle.Capsule, result.Settings.Panel.TopVisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, result.Settings.Panel.BottomVisualStyle);
        Assert.True(result.Settings.Panel.AnimateReorder);
        Assert.True(result.Settings.Panel.AnimateLaunch);
    }

    [Fact]
    public void Old_settings_without_style_fields_load_as_capsules()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(store.FilePath, "{ \"version\": 1, \"panel\": { \"height\": 48 } }");

        var loaded = store.Load();

        Assert.Null(loaded.Warning);
        Assert.Equal(PanelVisualStyle.Capsule, loaded.Settings.Panel.TopVisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, loaded.Settings.Panel.BottomVisualStyle);
    }

    [Fact]
    public void Round_trip_preserves_independent_top_and_bottom_styles()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings
        {
            Panel = new PanelSettings
            {
                TopVisualStyle = PanelVisualStyle.IconTiles,
                BottomVisualStyle = PanelVisualStyle.Capsule,
            },
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(PanelVisualStyle.IconTiles, loaded.Settings.Panel.TopVisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, loaded.Settings.Panel.BottomVisualStyle);

        settings.Panel.TopVisualStyle = PanelVisualStyle.Capsule;
        settings.Panel.BottomVisualStyle = PanelVisualStyle.IconTiles;
        store.Save(settings);
        loaded = store.Load();

        Assert.Equal(PanelVisualStyle.Capsule, loaded.Settings.Panel.TopVisualStyle);
        Assert.Equal(PanelVisualStyle.IconTiles, loaded.Settings.Panel.BottomVisualStyle);
    }

    [Fact]
    public void Normalize_repairs_unknown_visual_styles_to_capsules()
    {
        var settings = new AppSettings
        {
            Panel = new PanelSettings
            {
                TopVisualStyle = (PanelVisualStyle)999,
                BottomVisualStyle = (PanelVisualStyle)(-1),
            },
        };

        var normalized = SettingsNormalizer.Normalize(settings);

        Assert.Equal(PanelVisualStyle.Capsule, normalized.Panel.TopVisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, normalized.Panel.BottomVisualStyle);
    }

    [Fact]
    public void Round_trip_preserves_faces_apps_widgets_and_panel_settings()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings
        {
            Hotkey = "Ctrl+Shift+F",
            Theme = ThemeMode.Dark,
            ActiveFace = 1,
            Panel = new PanelSettings
            {
                Height = 64,
                HideInFullscreen = false,
                ReplaceTaskbar = true,
                AutoHideTop = true,
                SeparateRunning = true,
                AnimateReorder = false,
                AnimateLaunch = false,
            },
        };
        settings.Faces[0].Title = "Робота";
        settings.Faces[0].PinnedApps.Add(new PinnedApp
        {
            Id = PinnedApp.AumidId("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
            Name = "Калькулятор",
            Target = PinnedApp.AppsFolderTargetPrefix + "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
            AppUserModelId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
        });

        store.Save(settings);
        var loaded = store.Load();

        Assert.Null(loaded.Warning);
        Assert.False(loaded.CreatedDefaults);
        Assert.Equal("Ctrl+Shift+F", loaded.Settings.Hotkey);
        Assert.Equal(ThemeMode.Dark, loaded.Settings.Theme);
        Assert.Equal(1, loaded.Settings.ActiveFace);
        Assert.Equal(64, loaded.Settings.Panel.Height);
        Assert.False(loaded.Settings.Panel.HideInFullscreen);
        Assert.True(loaded.Settings.Panel.ReplaceTaskbar);
        Assert.True(loaded.Settings.Panel.AutoHideTop);
        Assert.True(loaded.Settings.Panel.SeparateRunning);
        Assert.False(loaded.Settings.Panel.AnimateReorder);
        Assert.False(loaded.Settings.Panel.AnimateLaunch);
        Assert.False(loaded.Settings.Panel.NativeTaskbarForcedAutoHide);
        Assert.Equal("Робота", loaded.Settings.Faces[0].Title);
        var app = Assert.Single(loaded.Settings.Faces[0].PinnedApps);
        Assert.Equal("Калькулятор", app.Name);
        Assert.Equal(PinnedApp.AumidId("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"), app.Id);
    }

    [Fact]
    public void Corrupt_file_is_quarantined_and_defaults_are_returned()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(store.FilePath, "{ not valid json");

        var result = store.Load();

        Assert.NotNull(result.Warning);
        Assert.True(result.CreatedDefaults);
        Assert.True(File.Exists(store.FilePath + ".corrupt"));
        Assert.False(File.Exists(store.FilePath));
        Assert.Equal(2, result.Settings.Faces.Count);
    }

    [Fact]
    public void Unsupported_version_is_quarantined()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        File.WriteAllText(store.FilePath, "{ \"version\": 99 }");

        var result = store.Load();

        Assert.NotNull(result.Warning);
        Assert.Contains("99", result.Warning);
        Assert.True(File.Exists(store.FilePath + ".corrupt"));
    }

    [Fact]
    public void Normalize_repairs_faces_duplicates_unknown_widgets_and_height()
    {
        var settings = new AppSettings
        {
            ActiveFace = 1,
            Panel = new PanelSettings { Height = 500 },
            Faces =
            [
                new FaceConfig
                {
                    Title = "  ",
                    PinnedApps =
                    [
                        new PinnedApp { Name = "A", Target = @"C:\Apps\a.exe" },
                        new PinnedApp { Name = "A again", Target = @"C:\Apps\A.EXE" },
                    ],
                    Widgets =
                    [
                        new WidgetConfig { Id = "w1", Type = "clock" },
                        new WidgetConfig { Id = "w1", Type = "system" },
                        new WidgetConfig { Id = "w2", Type = "quantum-telemetry" },
                    ],
                },
                new FaceConfig(),
                new FaceConfig(),
            ],
        };

        var normalized = SettingsNormalizer.Normalize(settings);

        Assert.Equal(2, normalized.Faces.Count);
        Assert.Equal(1, normalized.ActiveFace);
        Assert.Equal(PanelSettings.MaxHeight, normalized.Panel.Height);
        Assert.Equal("Сторона 1", normalized.Faces[0].Title);
        var app = Assert.Single(normalized.Faces[0].PinnedApps);
        Assert.Equal(PinnedApp.ExeId(@"C:\Apps\a.exe"), app.Id);
        Assert.Equal(@"C:\Apps\a.exe", app.Target);
        Assert.Equal("A", app.Name);
        var widget = Assert.Single(normalized.Faces[0].Widgets);
        Assert.Equal("w1", widget.Id);
        Assert.Equal("clock", widget.Type);
    }

    [Fact]
    public void Normalize_keeps_two_faces_and_fills_missing_one_with_defaults()
    {
        var normalized = SettingsNormalizer.Normalize(new AppSettings { Faces = [new FaceConfig { Title = "Єдина" }] });

        Assert.Equal(2, normalized.Faces.Count);
        Assert.Equal("Єдина", normalized.Faces[0].Title);
        Assert.NotEmpty(normalized.Faces[1].Widgets);
    }

    [Fact]
    public void Normalize_pinned_app_derives_id_name_and_icon_from_aumid()
    {
        var app = new PinnedApp
        {
            Target = PinnedApp.AppsFolderTargetPrefix + "Contoso.App_123!App",
        };
        SettingsNormalizer.NormalizePinnedApp(app);

        Assert.Equal(PinnedApp.AumidId("Contoso.App_123!App"), app.Id);
        Assert.Equal("Contoso.App_123!App", app.AppUserModelId);
        Assert.Equal("Contoso.App_123!App", app.Name);
        Assert.Equal(PinnedApp.AumidPrefix + "Contoso.App_123!App", app.IconSource);
    }
}
