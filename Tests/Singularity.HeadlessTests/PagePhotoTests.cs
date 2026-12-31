using Avalonia.Controls;
using Singularity.Views.Avalonia.Karaoke;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>Every karaoke page opens in the real window without an error; with SNAP_DIR set, a photo of each is saved.</summary>
public class PagePhotoTests
{
    [Fact]
    public void SongSelect() => HeadlessUi.Run(ui =>
    {
        var vm = ui.OpenSongSelect();
        vm.SelectedSong = vm.Songs[10];
        ui.Until(() => vm.Browse.LargeCover is not null, "the large cover");
        ui.Photo("song-select");
    });

    [Fact]
    public void Projector() => HeadlessUi.Run(ui =>
    {
        var vm = ui.OpenSongSelect();
        vm.SelectedSong = vm.Songs[10];
        foreach (var (song, singer) in new[] { (2, "Sam"), (13, "Robin"), (9, "Alex") })
        {
            vm.QueueName = singer;
            vm.AddToQueueCommand.Execute(vm.Songs[song]);
        }
        var stage = new Window { Width = 1600, Height = 900, Content = new StageBrowseView { DataContext = vm.Browse } };
        stage.Show();
        ui.Until(() => vm.Browse.LargeCover is not null, "the large cover");
        ui.Photo("projector", stage);
        stage.Close();
        ui.Photo("song-select-queue");
        foreach (var queued in vm.UpNext.ToList()) vm.RemoveQueuedCommand.Execute(queued);
    });

    [Theory]
    [InlineData("AddSongs")]
    [InlineData("MicSetup")]
    [InlineData("Projects")]
    [InlineData("Settings")]
    [InlineData("Library")]
    [InlineData("Home")]
    [InlineData("Search")]
    [InlineData("Users")]
    public void Page(string page) => HeadlessUi.Run(ui =>
    {
        ui.Open(page);
        Assert.NotNull(ui.Main.CurrentPage);
        ui.Photo(page.ToLowerInvariant());
    });
}
