using FlipDock.Core.Apps;
using FlipDock.Core.Settings;

namespace FlipDock.Core.Windows;

public sealed record RunningWindow(IntPtr Handle, string GroupKey, string Title);

/// <summary>A group of top-level windows belonging to one application (AppUserModelID or executable path).</summary>
public sealed class RunningWindowGroup
{
    public string Key { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public IReadOnlyList<RunningWindow> Windows { get; init; } = [];
}

/// <summary>One button on a face: a pinned app (possibly with running windows) or an unpinned running group.</summary>
public sealed class FaceBarItem
{
    public PinnedApp? Pinned { get; init; }
    public RunningWindowGroup? Group { get; init; }
    public string GroupKey => Pinned?.Id ?? Group?.Key ?? string.Empty;
    public string Title => Pinned?.Name ?? Group?.Title ?? string.Empty;
    public bool IsPinned => Pinned is not null;
    public int WindowCount => Group?.Windows.Count ?? 0;
}

public static class WindowGrouping
{
    /// <summary>Groups windows by group key (case-insensitive), preserving first-seen order.</summary>
    public static IReadOnlyList<RunningWindowGroup> Group(IEnumerable<RunningWindow> windows)
    {
        var order = new List<string>();
        var byKey = new Dictionary<string, List<RunningWindow>>(StringComparer.OrdinalIgnoreCase);

        foreach (var window in windows)
        {
            var key = window.GroupKey.Trim();
            if (key.Length == 0)
            {
                continue;
            }

            if (!byKey.TryGetValue(key, out var list))
            {
                list = [];
                byKey[key] = list;
                order.Add(key);
            }

            list.Add(window);
        }

        return order
            .Select(key => new RunningWindowGroup
            {
                Key = key,
                Title = byKey[key][0].Title,
                Windows = byKey[key],
            })
            .ToList();
    }
}

/// <summary>Which FlipDock bar an open window belongs to when open windows are split between the bars.</summary>
public enum BarSide
{
    Top,
    Bottom,
}

/// <summary>
/// Splits running window groups between the top bar and the bottom dock.
/// Apps launched from the top bar go to Top; everything else (bottom dock, desktop, Start, unknown) goes to Bottom.
/// With splitting disabled every group is listed on every bar.
/// </summary>
public static class RunningAssignment
{
    public static IReadOnlyList<RunningWindowGroup> ForBar(
        IEnumerable<RunningWindowGroup> groups,
        IReadOnlyDictionary<string, BarSide> origins,
        BarSide side,
        bool separate)
    {
        if (!separate)
        {
            return groups as IReadOnlyList<RunningWindowGroup> ?? groups.ToList();
        }

        return groups
            .Where(group => SideOf(group.Key, origins) == side)
            .ToList();
    }

    public static BarSide SideOf(string groupKey, IReadOnlyDictionary<string, BarSide> origins) =>
        origins.TryGetValue(groupKey, out var origin) ? origin : BarSide.Bottom;
}

/// <summary>Builds the ordered button list of a face from its pinned apps and the current running window groups.</summary>
public static class FaceComposer
{
    public static IReadOnlyList<FaceBarItem> Build(FaceConfig face, IReadOnlyList<RunningWindowGroup> runningGroups)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<FaceBarItem>();

        // Later duplicates of the same pin are ignored; the normalizer already removes stored duplicates.
        var pinnedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pinned in face.PinnedApps)
        {
            if (string.IsNullOrWhiteSpace(pinned.Id) || !pinnedKeys.Add(pinned.Id))
            {
                continue;
            }

            var group = runningGroups.FirstOrDefault(g =>
                string.Equals(g.Key, pinned.Id, StringComparison.OrdinalIgnoreCase));
            if (group is not null)
            {
                used.Add(group.Key);
            }

            items.Add(new FaceBarItem { Pinned = pinned, Group = group });
        }

        foreach (var group in runningGroups)
        {
            if (used.Contains(group.Key))
            {
                continue;
            }

            items.Add(new FaceBarItem { Group = group });
        }

        return items;
    }
}
