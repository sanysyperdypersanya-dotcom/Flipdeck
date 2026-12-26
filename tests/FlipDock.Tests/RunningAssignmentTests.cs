using FlipDock.Core.Windows;

namespace FlipDock.Tests;

public sealed class RunningAssignmentTests
{
    private static RunningWindowGroup Group(string key) => new()
    {
        Key = key,
        Title = key,
        Windows = [new RunningWindow(new IntPtr(1), key, key)],
    };

    [Fact]
    public void Unknown_and_bottom_launched_groups_go_to_bottom_while_top_launched_go_to_top()
    {
        var groups = new[] { Group("exe:c:\\a.exe"), Group("exe:c:\\b.exe"), Group("exe:c:\\c.exe") };
        var origins = new Dictionary<string, BarSide>(StringComparer.OrdinalIgnoreCase)
        {
            ["exe:c:\\a.exe"] = BarSide.Top,
            ["exe:c:\\b.exe"] = BarSide.Bottom,
        };

        var top = RunningAssignment.ForBar(groups, origins, BarSide.Top, separate: true);
        var bottom = RunningAssignment.ForBar(groups, origins, BarSide.Bottom, separate: true);

        Assert.Equal(["exe:c:\\a.exe"], top.Select(g => g.Key));
        Assert.Equal(["exe:c:\\b.exe", "exe:c:\\c.exe"], bottom.Select(g => g.Key));
        Assert.Equal(BarSide.Bottom, RunningAssignment.SideOf("exe:c:\\unknown.exe", origins));
        Assert.Equal(BarSide.Top, RunningAssignment.SideOf("EXE:C:\\A.EXE", origins));
    }

    [Fact]
    public void With_separation_disabled_every_bar_receives_all_groups()
    {
        var groups = new[] { Group("exe:c:\\a.exe"), Group("exe:c:\\b.exe") };
        var origins = new Dictionary<string, BarSide> { ["exe:c:\\a.exe"] = BarSide.Top };

        Assert.Equal(2, RunningAssignment.ForBar(groups, origins, BarSide.Top, separate: false).Count);
        Assert.Equal(2, RunningAssignment.ForBar(groups, origins, BarSide.Bottom, separate: false).Count);
    }
}
