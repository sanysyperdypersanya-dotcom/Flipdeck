using FlipDock.Core.Localization;
using FlipDock.Core.Settings;

namespace FlipDock.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void English_translates_ui_keys_and_ukrainian_keeps_source()
    {
        Assert.Equal("Додаткова панель", Loc.Translate(AppLanguage.Ukrainian, "Додаткова панель"));
        Assert.Equal("Additional panel", Loc.Translate(AppLanguage.English, "Додаткова панель"));
        Assert.Equal("Невідомий ключ", Loc.Translate(AppLanguage.English, "Невідомий ключ"));
    }

    [Fact]
    public void English_formats_dynamic_templates()
    {
        Assert.Equal("Face 2 — Work", Loc.Translate(AppLanguage.English, "Сторона {0} — {1}", 2, "Work"));
        Assert.Equal("50 px", Loc.Translate(AppLanguage.English, "{0} пікс.", 50));
        Assert.Equal("Close all windows (3)", Loc.Translate(AppLanguage.English, "Закрити всі вікна ({0})", 3));
    }

    [Fact]
    public void Language_defaults_to_Ukrainian_and_round_trips_English()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings { Language = AppLanguage.English };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Null(loaded.Warning);
        Assert.Equal(AppLanguage.English, loaded.Settings.Language);
        Assert.Equal(AppLanguage.Ukrainian, new AppSettings().Language);
    }

    [Fact]
    public void Invalid_language_normalizes_to_Ukrainian()
    {
        var normalized = SettingsNormalizer.Normalize(new AppSettings
        {
            Language = (AppLanguage)999,
        });

        Assert.Equal(AppLanguage.Ukrainian, normalized.Language);
    }
}
