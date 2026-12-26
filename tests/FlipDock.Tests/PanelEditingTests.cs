using System.Windows;
using System.Windows.Media;
using FlipDock.App;
using FlipDock.App.Services;
using FlipDock.App.ViewModels;
using FlipDock.Core.Apps;
using FlipDock.Core.Settings;
using FlipDock.Core.Windows;

namespace FlipDock.Tests;

public sealed class FaceEditingTests
{
    [Fact]
    public void AddPinned_normalizes_appends_and_rejects_duplicate_ids()
    {
        var face = new FaceConfig();
        var first = new PinnedApp { Name = "App", Target = @"C:\Apps\app.exe" };

        Assert.True(FaceEditing.AddPinned(face, first));
        Assert.Equal(PinnedApp.ExeId(@"C:\Apps\app.exe"), first.Id);
        Assert.Equal(@"C:\Apps\app.exe", first.IconSource);

        Assert.False(FaceEditing.AddPinned(face, new PinnedApp { Name = "Same", Target = @"C:\Apps\APP.EXE" }));
        Assert.Single(face.PinnedApps);

        Assert.True(FaceEditing.AddPinned(face, new PinnedApp { Name = "Other", Target = @"C:\Apps\other.exe" }));
        Assert.Equal(2, face.PinnedApps.Count);
    }
}

public sealed class PanelViewModelTests
{
    private sealed class NullIcons : IIconProvider
    {
        public ImageSource? GetIcon(string? iconSource) => null;
    }

    private static PanelViewModel CreateViewModel(AppSettings settings, Action save, Func<string, PinnedApp?>? resolver = null) =>
        new(
            settings,
            new LaunchService(),
            new NullIcons(),
            _ => null,
            resolver ?? (_ => null),
            save);

    [Fact]
    public void Dropping_files_pins_programs_to_the_visible_face_and_reports_unsupported_files()
    {
        var settings = new AppSettings { ActiveFace = 1 };
        settings.Faces[0].PinnedApps.Clear();
        settings.Faces[1].PinnedApps.Clear();
        var saves = 0;
        var errors = new List<string>();
        var vm = CreateViewModel(
            settings,
            () => saves++,
            path => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? new PinnedApp { Name = Path.GetFileNameWithoutExtension(path), Target = path }
                : null);
        vm.ErrorOccurred += errors.Add;

        vm.AddDroppedFiles([@"C:\Apps\First.exe", @"C:\Docs\readme.txt", @"C:\Apps\Second.exe"]);

        Assert.Equal(2, settings.Faces[1].PinnedApps.Count);
        Assert.Empty(settings.Faces[0].PinnedApps);
        Assert.Equal(["First", "Second"], settings.Faces[1].PinnedApps.Select(p => p.Name));
        Assert.Equal(1, saves);
        Assert.Contains(errors, e => e.Contains("readme.txt"));

        errors.Clear();
        vm.AddDroppedFiles([@"C:\Apps\first.EXE"]);
        Assert.Equal(2, settings.Faces[1].PinnedApps.Count);
        Assert.Equal(1, saves);
        Assert.Empty(errors);
    }

    [Fact]
    public void Each_bar_exposes_its_own_visual_style_and_tracks_updated_settings()
    {
        var settings = new AppSettings();
        settings.Panel.TopVisualStyle = PanelVisualStyle.IconTiles;
        settings.Panel.BottomVisualStyle = PanelVisualStyle.Capsule;
        var top = new PanelViewModel(
            settings,
            new LaunchService(),
            new NullIcons(),
            _ => null,
            _ => null,
            () => { },
            DockEdge.Top);
        var bottom = new PanelViewModel(
            settings,
            new LaunchService(),
            new NullIcons(),
            _ => null,
            _ => null,
            () => { },
            DockEdge.Bottom);

        Assert.Equal(PanelVisualStyle.IconTiles, top.VisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, bottom.VisualStyle);
        Assert.Equal(PanelVisualStyle.IconTiles, top.ActiveFaceViewModel!.VisualStyle);

        var next = settings.Clone();
        next.Panel.TopVisualStyle = PanelVisualStyle.Capsule;
        next.Panel.BottomVisualStyle = PanelVisualStyle.IconTiles;
        var changed = new List<string?>();
        top.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        top.ApplySettings(next);

        Assert.Equal(PanelVisualStyle.Capsule, top.VisualStyle);
        Assert.Equal(PanelVisualStyle.Capsule, top.ActiveFaceViewModel!.VisualStyle);
        Assert.Contains(nameof(PanelViewModel.VisualStyle), changed);
    }

    [Fact]
    public void Hover_badges_reflect_running_and_pinned_state_and_pinning_keeps_only_close_badge()
    {
        var settings = new AppSettings();
        settings.Faces[0].PinnedApps.Clear();
        var saves = 0;
        var vm = CreateViewModel(settings, () => saves++);
        var group = new RunningWindowGroup
        {
            Key = @"exe:c:\apps\x.exe",
            Title = "X",
            Windows = [new RunningWindow(new IntPtr(1), @"exe:c:\apps\x.exe", "X")],
        };

        vm.RefreshRunning([group], new IntPtr(1));
        var running = Assert.Single(vm.Faces[0].Items);
        Assert.False(running.Model.IsPinned);
        Assert.Equal(Visibility.Visible, running.PinBadgeVisibility);
        Assert.Equal(Visibility.Visible, running.CloseBadgeVisibility);
        Assert.Equal("Закрити вікно", running.CloseBadgeToolTip);

        vm.Pin(running, 0);

        var pinned = Assert.Single(settings.Faces[0].PinnedApps);
        Assert.Equal(@"exe:c:\apps\x.exe", pinned.Id);
        Assert.Equal("X", pinned.Name);
        var after = Assert.Single(vm.Faces[0].Items);
        Assert.True(after.Model.IsPinned);
        Assert.Equal(Visibility.Collapsed, after.PinBadgeVisibility);
        Assert.Equal(Visibility.Visible, after.CloseBadgeVisibility);

        vm.Unpin(after);
        Assert.Empty(settings.Faces[0].PinnedApps);
        var unpinnedAgain = Assert.Single(vm.Faces[0].Items);
        Assert.False(unpinnedAgain.Model.IsPinned);
        Assert.True(saves >= 2);
    }
}
