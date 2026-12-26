using FlipDock.App.Services;

namespace FlipDock.Tests;

public sealed class WindowTerminationTests
{
    [Theory]
    [InlineData("explorer", true)]
    [InlineData("ApplicationFrameHost", true)]
    [InlineData("dwm", true)]
    [InlineData("synology-note-station", false)]
    [InlineData("notepad++", false)]
    public void Protected_process_names_are_recognized(string name, bool expected)
    {
        Assert.Equal(expected, WindowActions.IsProtectedProcessName(name));
    }

    [Fact]
    public void Terminate_process_tree_rejects_invalid_or_own_process()
    {
        Assert.False(WindowActions.TerminateProcessTree(0));
        Assert.False(WindowActions.TerminateProcessTree(-1));
        Assert.False(WindowActions.TerminateProcessTree(Environment.ProcessId));
    }
}
