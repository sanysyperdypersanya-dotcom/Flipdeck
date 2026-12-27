using FlipDock.App;
using FlipDock.App.Services;

namespace FlipDock.Tests;

public sealed class PanelFullscreenTests
{
    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("progman", true)]
    [InlineData("Shell_TrayWnd", false)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("MultitaskingViewFrame", false)]
    [InlineData(null, false)]
    public void Desktop_shell_classes_are_recognized(string? className, bool expected)
    {
        Assert.Equal(expected, FullscreenDetector.IsDesktopShellClass(className));
    }

    [Fact]
    public void No_foreground_window_counts_as_desktop()
    {
        Assert.True(FullscreenDetector.IsDesktop(IntPtr.Zero));
    }

    [Theory]
    [InlineData(true, true, false, true)]  // desktop, auto-hide, not hidden by user
    [InlineData(true, true, true, false)]  // user explicitly hid the panel
    [InlineData(true, false, false, false)] // pinned mode does not need a desktop reveal
    [InlineData(false, true, false, false)] // normal app window keeps auto-hide retracted
    public void Auto_hide_reveals_panel_on_desktop(
        bool isDesktop,
        bool autoHideMode,
        bool userHidden,
        bool expected)
    {
        Assert.Equal(
            expected,
            PanelWindow.ShouldRevealAutoHideForDesktop(isDesktop, autoHideMode, userHidden));
    }

    [Theory]
    [InlineData(true, false, true, false, true)]   // borderless fullscreen, pinned bar, hide setting on
    [InlineData(true, false, true, true, true)]    // borderless fullscreen, auto-hide
    [InlineData(true, false, false, true, true)]   // borderless fullscreen, auto-hide even with setting off
    [InlineData(false, true, false, true, true)]   // maximized window, auto-hide
    [InlineData(false, true, true, true, true)]    // maximized window, auto-hide
    [InlineData(false, true, true, false, true)]   // maximized window (e.g. Word), pinned mode, hide setting on
    [InlineData(false, true, false, false, false)] // maximized window, pinned mode, hide setting off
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
