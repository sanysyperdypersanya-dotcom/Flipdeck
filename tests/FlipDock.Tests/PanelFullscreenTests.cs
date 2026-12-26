using FlipDock.App;

namespace FlipDock.Tests;

public sealed class PanelFullscreenTests
{
    [Theory]
    [InlineData(true, false, true, false, true)]   // borderless fullscreen, pinned bar, hide setting on
    [InlineData(true, false, true, true, true)]    // borderless fullscreen, auto-hide
    [InlineData(true, false, false, true, true)]   // borderless fullscreen, auto-hide even with setting off
    [InlineData(false, true, false, true, true)]   // maximized window, auto-hide
    [InlineData(false, true, true, true, true)]    // maximized window, auto-hide
    [InlineData(false, true, true, false, false)]  // maximized framed window in pinned mode is not fullscreen
    [InlineData(true, false, false, false, false)] // fullscreen but hide setting off in pinned mode
    [InlineData(false, false, false, true, false)] // normal window, auto-hide works
    [InlineData(false, false, false, false, false)] // normal window, pinned bar visible
    public void Foreground_window_suppression_respects_auto_hide_and_settings(
        bool isFullscreen,
        bool isMaximized,
        bool hideInFullscreen,
        bool autoHideMode,
        bool expected)
    {
        Assert.Equal(
            expected,
            PanelWindow.ShouldSuppressForForeground(isFullscreen, isMaximized, hideInFullscreen, autoHideMode));
    }
}
