using System.Windows.Media;
using FlipDock.App;
using FlipDock.App.Services;
using FlipDock.App.ViewModels;
using FlipDock.Core.Apps;
using FlipDock.Core.Settings;

namespace FlipDock.Tests;

public sealed class FaceReorderTests
{
    [Fact]
    public void Move_pinned_reorders_to_final_index()
    {
        var face = new FaceConfig
        {
            PinnedApps =
            [
                new PinnedApp { Id = @"exe:c:\apps\a.exe", Name = "A", Target = @"C:\Apps\a.exe" },
                new PinnedApp { Id = @"exe:c:\apps\b.exe", Name = "B", Target = @"C:\Apps\b.exe" },
                new PinnedApp { Id = @"exe:c:\apps\c.exe", Name = "C", Target = @"C:\Apps\c.exe" },
            ],
        };
        var b = face.PinnedApps[1];

        Assert.True(FaceEditing.MovePinned(face, b.Id, 2));
        Assert.Equal(["A", "C", "B"], face.PinnedApps.Select(p => p.Name));

        Assert.True(FaceEditing.MovePinned(face, b.Id, 0));
        Assert.Equal(["B", "A", "C"], face.PinnedApps.Select(p => p.Name));

        Assert.False(FaceEditing.MovePinned(face, b.Id, 0));
        Assert.False(FaceEditing.MovePinned(face, "exe:c:\\apps\\missing.exe", 1));
    }
}

public sealed class PanelReorderTests
{
    private sealed class NullIcons : IIconProvider
    {
        public ImageSource? GetIcon(string? iconSource) => null;
    }

    [Fact]
    public void MovePinned_reorders_active_face_saves_and_notifies()
    {
        var settings = new AppSettings();
        settings.Faces[0].PinnedApps =
        [
            new PinnedApp { Id = @"exe:c:\apps\a.exe", Name = "A", Target = @"C:\Apps\a.exe" },
            new PinnedApp { Id = @"exe:c:\apps\b.exe", Name = "B", Target = @"C:\Apps\b.exe" },
            new PinnedApp { Id = @"exe:c:\apps\c.exe", Name = "C", Target = @"C:\Apps\c.exe" },
        ];
        var saves = 0;
        var changes = 0;
        var vm = new PanelViewModel(
            settings,
            new LaunchService(),
            new NullIcons(),
            _ => null,
            _ => null,
            () => saves++,
            DockEdge.Top);
        vm.PinnedAppsChanged += () => changes++;

        var items = vm.Faces[0].Items;
        vm.MovePinned(items[1], 2);

        Assert.Equal(["A", "C", "B"], settings.Faces[0].PinnedApps.Select(p => p.Name));
        Assert.Equal(["A", "C", "B"], vm.Faces[0].Items.Select(i => i.Title));
        Assert.Equal(1, saves);
        Assert.Equal(1, changes);

        vm.MovePinned(vm.Faces[0].Items[1], 1);
        Assert.Equal(1, saves);
        Assert.Equal(1, changes);
    }
}
