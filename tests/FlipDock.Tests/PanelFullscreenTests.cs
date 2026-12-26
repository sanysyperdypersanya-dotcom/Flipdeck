using FlipDock.App;

namespace FlipDock.Tests;

public sealed class PanelFullscreenTests
{
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    public void Fullscreen_suppression_always_blocks_auto_hide(
        bool isFullscreen,
        bool hideInFullscreen,
        bool autoHideMode,
        bool expected)
    {
        Assert.Equal(
            expected,
            PanelWindow.ShouldSuppressForFullscreen(isFullscreen, hideInFullscreen, autoHideMode));
    }
}
