using FlipDock.Core.Apps;
using FlipDock.Core.Input;
using FlipDock.Core.Settings;
using FlipDock.Core.Widgets;
using FlipDock.Core.Windows;

namespace FlipDock.Tests;

public sealed class HotkeyGestureTests
{
    [Fact]
    public void Default_is_ctrl_alt_f()
    {
        Assert.Equal("Ctrl+Alt+F", HotkeyGesture.DefaultText);
        Assert.Equal("Ctrl+Alt+F", HotkeyGesture.Default.Format());
    }

    [Theory]
    [InlineData("ctrl + alt + f", "Ctrl+Alt+F")]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Shift+Space")]
    [InlineData("Win+Alt+1", "Alt+Win+1")]
    [InlineData("Alt+F4", "Alt+F4")]
    [InlineData("Control+Return", "Ctrl+Enter")]
    public void Parse_formats_canonically(string input, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(input, out var gesture, out var error), error);
        Assert.Equal(expected, gesture!.Format());
    }

    [Theory]
    [InlineData("")]
    [InlineData("F")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Nope")]
    [InlineData("Ctrl+Alt")]
    public void Parse_rejects_invalid_text(string input)
    {
        Assert.False(HotkeyGesture.TryParse(input, out var gesture, out var error));
        Assert.Null(gesture);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void From_virtual_key_requires_modifier_and_known_key()
    {
        Assert.True(HotkeyGesture.TryFromVirtualKey(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x46, out var gesture, out _));
        Assert.Equal("Ctrl+Alt+F", gesture!.Format());

        Assert.False(HotkeyGesture.TryFromVirtualKey(HotkeyModifiers.None, 0x46, out _, out var error1));
        Assert.NotNull(error1);

        Assert.False(HotkeyGesture.TryFromVirtualKey(HotkeyModifiers.Control, 0x07, out _, out var error2));
        Assert.NotNull(error2);
    }
}

public sealed class FaceComposerTests
{
    private static PinnedApp Pin(string id, string name) => new() { Id = id, Name = name, Target = @"C:\x\" + name + ".exe" };

    [Fact]
    public void Pinned_apps_come_first_in_their_order_and_merge_with_matching_running_group()
    {
        var face = new FaceConfig
        {
            PinnedApps = [Pin("exe:c:\\apps\\code.exe", "VS Code"), Pin("exe:c:\\apps\\todo.exe", "Todo")],
        };
        var groups = new List<RunningWindowGroup>
        {
            new() { Key = "exe:c:\\apps\\code.exe", Title = "main.cs", Windows = [new RunningWindow(new IntPtr(1), "exe:c:\\apps\\code.exe", "main.cs")] },
            new() { Key = "exe:c:\\apps\\notepad.exe", Title = "нотатка.txt", Windows = [new RunningWindow(new IntPtr(2), "exe:c:\\apps\\notepad.exe", "нотатка.txt")] },
        };

        var items = FaceComposer.Build(face, groups);

        Assert.Equal(["VS Code", "Todo", "нотатка.txt"], items.Select(i => i.Title));
        Assert.True(items[0].IsPinned);
        Assert.NotNull(items[0].Group);
        Assert.Equal(1, items[0].WindowCount);
        Assert.Null(items[1].Group);
        Assert.False(items[2].IsPinned);
        Assert.Equal("exe:c:\\apps\\notepad.exe", items[2].GroupKey);
    }

    [Fact]
    public void Matching_is_case_insensitive_and_duplicate_pins_are_ignored()
    {
        var face = new FaceConfig
        {
            PinnedApps =
            [
                Pin("EXE:C:\\Apps\\Code.exe", "Code"),
                Pin("exe:c:\\apps\\code.exe", "Code duplicate"),
                Pin("exe:c:\\apps\\other.exe", "Other"),
            ],
        };
        var groups = new List<RunningWindowGroup>
        {
            new() { Key = "exe:c:\\apps\\code.exe", Title = "w", Windows = [new RunningWindow(new IntPtr(1), "exe:c:\\apps\\code.exe", "w")] },
        };

        var items = FaceComposer.Build(face, groups);

        Assert.Equal(["Code", "Other"], items.Select(i => i.Title));
        Assert.NotNull(items[0].Group);
    }

    [Fact]
    public void Empty_face_still_lists_running_groups()
    {
        var groups = new List<RunningWindowGroup>
        {
            new() { Key = "aumid:contoso.app_1!app", Title = "Contoso", Windows = [new RunningWindow(new IntPtr(1), "aumid:contoso.app_1!app", "Contoso")] },
        };

        var items = FaceComposer.Build(new FaceConfig(), groups);

        var item = Assert.Single(items);
        Assert.Equal("Contoso", item.Title);
    }

    [Fact]
    public void Grouping_windows_by_key_preserves_first_seen_order_and_title()
    {
        var windows = new[]
        {
            new RunningWindow(new IntPtr(1), "exe:c:\\a.exe", "Перше"),
            new RunningWindow(new IntPtr(2), "exe:c:\\b.exe", "Інше"),
            new RunningWindow(new IntPtr(3), "EXE:C:\\A.EXE", "Друге"),
            new RunningWindow(new IntPtr(4), "  ", "Без ключа"),
        };

        var groups = WindowGrouping.Group(windows);

        Assert.Equal(2, groups.Count);
        Assert.Equal("Перше", groups[0].Title);
        Assert.Equal(2, groups[0].Windows.Count);
        Assert.Equal("Інше", groups[1].Title);
    }
}

public sealed class LaunchCommandBuilderTests
{
    [Fact]
    public void Aumid_launches_through_explorer_appsfolder_and_needs_no_existing_file()
    {
        var app = new PinnedApp
        {
            Id = PinnedApp.AumidId("Contoso.App_1!App"),
            Name = "Contoso",
            Target = @"C:\does\not\exist.lnk",
            AppUserModelId = "Contoso.App_1!App",
        };

        Assert.Null(LaunchCommandBuilder.Validate(app));
        var command = LaunchCommandBuilder.Build(app);
        Assert.Equal("explorer.exe", command.FileName);
        Assert.Equal(@"shell:AppsFolder\Contoso.App_1!App", command.Arguments);
        Assert.Null(command.WorkingDirectory);
    }

    [Fact]
    public void Existing_exe_keeps_arguments_working_directory_and_icon()
    {
        using var dir = new TempDir();
        var exe = Path.Combine(dir.Path, "App.exe");
        File.WriteAllText(exe, "stub");
        var app = new PinnedApp
        {
            Id = PinnedApp.ExeId(exe),
            Name = "App",
            Target = exe,
            Arguments = "--flag \"a b\"",
            WorkingDirectory = dir.Path,
        };

        Assert.Null(LaunchCommandBuilder.Validate(app));
        var command = LaunchCommandBuilder.Build(app);
        Assert.Equal(exe, command.FileName);
        Assert.Equal("--flag \"a b\"", command.Arguments);
        Assert.Equal(dir.Path, command.WorkingDirectory);
        Assert.Equal(PinnedApp.ExePrefix + exe.ToLowerInvariant(), app.Id);
    }

    [Fact]
    public void Missing_target_reports_readable_error()
    {
        var app = new PinnedApp { Id = "exe:c:\\missing\\ghost.exe", Name = "Ghost", Target = @"C:\missing\ghost.exe" };

        var error = LaunchCommandBuilder.Validate(app);

        Assert.NotNull(error);
        Assert.Contains("Ghost", error);
        Assert.Contains("ghost.exe", error);
    }

    [Fact]
    public void Shell_and_web_targets_are_allowed_without_existing_file()
    {
        Assert.Null(LaunchCommandBuilder.Validate(new PinnedApp { Name = "Settings", Target = "shell:AppsFolder\\x" }));
        Assert.Null(LaunchCommandBuilder.Validate(new PinnedApp { Name = "Site", Target = "https://example.com" }));
    }

    [Fact]
    public void Empty_app_is_rejected()
    {
        Assert.NotNull(LaunchCommandBuilder.Validate(new PinnedApp()));
    }
}

public sealed class CalendarMonthTests
{
    [Fact]
    public void December_2026_starts_on_tuesday_and_has_42_cells_starting_with_november_30()
    {
        var days = CalendarMonth.Build(2026, 12, new DateTime(2026, 12, 26));

        Assert.Equal(42, days.Count);
        Assert.Equal(30, days[0].Day);
        Assert.False(days[0].InMonth);
        Assert.Equal(1, days[1].Day);
        Assert.True(days[1].InMonth);
        Assert.Equal(26, days[26].Day);
        Assert.True(days[26].IsToday);
        Assert.Single(days, d => d.IsToday);
        Assert.Equal(31, days.Single(d => d.InMonth && d.Day == 31).Day);
        Assert.All(days.Skip(32), d => Assert.False(d.InMonth));
    }

    [Fact]
    public void Month_starting_on_monday_has_no_leading_days()
    {
        var days = CalendarMonth.Build(2026, 6, new DateTime(2026, 6, 15));

        Assert.Equal(1, days[0].Day);
        Assert.True(days[0].InMonth);
        Assert.Equal(30, days.Count(d => d.InMonth));
    }
}
