using Avalonia.Controls;
using Avalonia.VisualTree;
using Singularity.Services.Karaoke.Dance;
using Singularity.ViewModels.Karaoke.Dance;
using Singularity.Views.Avalonia.Karaoke;
using Singularity.Views.Avalonia.Karaoke.Dance;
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

    /// <summary>The Kinect check at the bottom of the microphone page says what is missing, and stops with the page.</summary>
    [Fact]
    public void KinectCheck() => HeadlessUi.Run(ui =>
    {
        ui.Open("MicSetup");
        var panel = ui.Window.GetVisualDescendants().OfType<KinectPanel>().Single();
        var vm = Assert.IsType<KinectSetupViewModel>(panel.DataContext);
        vm.ToggleCommand.Execute(null);
        ui.Until(() => vm.Rows.Count > 0, "the checks");
        panel.GetVisualAncestors().OfType<ScrollViewer>().First().ScrollToEnd();
        ui.Settle();
        Assert.True(panel.Bounds.Width > 0);
        ui.Photo("micsetup-kinect");
        ui.Open("Settings");
        ui.Until(() => !vm.IsRunning, "the check to stop");
    });
}
