using FlipDock.Core.Localization;

namespace FlipDock.Core.Widgets;

public static class WidgetTypes
{
    public const string Clock = "clock";
    public const string System = "system";
    public const string Fans = "fans";

    public static readonly IReadOnlyList<string> All = [Clock, System, Fans];

    public static bool IsKnown(string? type) =>
        type is not null && All.Contains(type, StringComparer.OrdinalIgnoreCase);

    public static string DisplayName(string type) => type.ToLowerInvariant() switch
    {
        Clock => Loc.T("Годинник і календар"),
        System => Loc.T("Система (ЦП, ГП, FPS, пінг)"),
        Fans => Loc.T("Кулери ПК (об/хв)"),
        _ => type,
    };

    /// <summary>Builds the default widget instance for a catalog type id, or null for an unknown type.</summary>
    public static WidgetConfig? CreateDefault(string type) => IsKnown(type)
        ? new WidgetConfig { Id = Guid.NewGuid().ToString("N"), Type = type.ToLowerInvariant() }
        : null;
}

public sealed class WidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => WidgetTypes.DisplayName(Type);
}

public sealed record CalendarDay(int Day, bool InMonth, bool IsToday);

/// <summary>Pure month-grid builder: 6 weeks starting on Monday, including the current month's days.</summary>
public static class CalendarMonth
{
    public const int CellCount = 42;

    public static IReadOnlyList<CalendarDay> Build(int year, int month, DateTime today)
    {
        var first = new DateTime(year, month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7; // Monday = 0
        var start = first.AddDays(-offset);
        var list = new List<CalendarDay>(CellCount);

        for (var i = 0; i < CellCount; i++)
        {
            var date = start.AddDays(i);
            list.Add(new CalendarDay(date.Day, date.Month == month && date.Year == year, date.Date == today.Date));
        }

        return list;
    }
}
