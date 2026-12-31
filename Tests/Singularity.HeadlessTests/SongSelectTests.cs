using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Singularity.ViewModels.Karaoke;
using Singularity.Views.Avalonia.Controls;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>Song select's wall of covers: arrow keys, typing to search, and only building what is on screen.</summary>
public class SongSelectTests
{
    private static ListBox Wall(HeadlessUi ui) => ui.Window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SongList");
    private static CoverWallPanel Panel(HeadlessUi ui) => Wall(ui).GetVisualDescendants().OfType<CoverWallPanel>().Single();

    private static void Press(HeadlessUi ui, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        ui.Window.KeyPressQwerty(key, modifiers);
        ui.Window.KeyReleaseQwerty(key, modifiers);
        ui.Settle(40);
    }

    private static SongSelectViewModel OnFirstSong(HeadlessUi ui)
    {
        var vm = ui.OpenSongSelect();
        vm.ShowAllCommand.Execute(null);
        vm.SelectedSong = vm.Songs[0];
        ui.Settle(60);
        Wall(ui).ScrollIntoView(0);
        ui.Settle(60);
        Wall(ui).ContainerFromIndex(0)!.Focus();
        return vm;
    }

    [Fact]
    public void Arrows_MoveInAllFourDirections() => HeadlessUi.Run(ui =>
    {
        var vm = OnFirstSong(ui);
        int columns = Panel(ui).Columns;
        Assert.True(columns > 1);

        Press(ui, PhysicalKey.ArrowRight);
        Assert.Equal(vm.Songs[1], vm.SelectedSong);
        Press(ui, PhysicalKey.ArrowDown);
        Assert.Equal(vm.Songs[1 + columns], vm.SelectedSong);
        Press(ui, PhysicalKey.ArrowLeft);
        Assert.Equal(vm.Songs[columns], vm.SelectedSong);
        Press(ui, PhysicalKey.ArrowUp);
        Assert.Equal(vm.Songs[0], vm.SelectedSong);
        Press(ui, PhysicalKey.ArrowLeft); // the edge: stays
        Assert.Equal(vm.Songs[0], vm.SelectedSong);
    });

    [Fact]
    public void GoingDown_ReachesTheLastSong_AndItIsInView() => HeadlessUi.Run(ui =>
    {
        var vm = OnFirstSong(ui);
        for (int i = 0; i < vm.Songs.Count && vm.SelectedSong != vm.Songs[^1]; i++)
            Press(ui, i % 2 == 0 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowRight);
        Assert.Equal(vm.Songs[^1], vm.SelectedSong);

        var wall = Wall(ui);
        var card = wall.ContainerFromIndex(vm.Songs.Count - 1)!;
        double bottom = card.TranslatePoint(new Point(0, card.Bounds.Height), wall)!.Value.Y;
        Assert.InRange(bottom, 1, wall.Bounds.Height + 0.5);
    });

    [Fact]
    public void Typing_Searches_AndAnEmptySearchSaysSo() => HeadlessUi.Run(ui =>
    {
        var vm = OnFirstSong(ui);
        ui.Window.KeyTextInput("l");
        ui.Window.KeyTextInput("oud");
        ui.Settle(60);
        Assert.Equal("loud", vm.SearchText);
        Assert.Equal("Loud", Assert.Single(vm.Songs).Title);
        Assert.False(vm.IsEmpty);

        vm.SearchText = "nothing like this";
        ui.Settle(60);
        Assert.True(vm.IsEmpty);
        ui.Photo("song-select-empty");

        vm.ShowAllCommand.Execute(null);
        ui.Settle(60);
        Assert.Equal(DemoSongs.Count, vm.Songs.Count);
    });

    [Fact]
    public void AWallOfThousands_BuildsOnlyWhatIsOnScreen_AndCanJumpAnywhere() => HeadlessUi.Run(ui =>
    {
        var list = new ListBox
        {
            ItemsSource = Enumerable.Range(0, 5000).Select(i => $"Song {i}").ToList(),
            ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Avalonia.Controls.Panel?>(() => new CoverWallPanel()),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        var window = new Window { Width = 1000, Height = 700, Content = list };
        window.Show();
        ui.Settle();
        var panel = list.GetVisualDescendants().OfType<CoverWallPanel>().Single();
        Assert.InRange(panel.Children.Count, 1, 60);

        list.SelectedIndex = 4321;
        list.ScrollIntoView(4321);
        ui.Settle();
        Assert.NotNull(list.ContainerFromIndex(4321));
        Assert.InRange(panel.Children.Count, 1, 90);
        window.Close();
    });
}
