using System.Text.Json;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Singularity.Services.Karaoke.Ingest;
using Singularity.ViewModels.Karaoke;
using Singularity.Views.Avalonia.Karaoke;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>What the Add songs page does with songs left unfinished last time.</summary>
public class AddSongsTests
{
    [Theory]
    [InlineData(3, false)]
    [InlineData(40, true)]
    public void UnfinishedSongs_ArePausedOnlyWhenThereAreMany(int count, bool paused) => HeadlessUi.Run(ui =>
    {
        var file = Path.Combine(Path.GetTempPath(), $"singularity-pending-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(Enumerable.Range(1, count).ToDictionary(i => "song" + i,
            i => new { Artist = "Indigo Riot", Title = "Song " + i, JobIds = Array.Empty<Guid>() })));
        try
        {
            using var ingest = ActivatorUtilities.CreateInstance<KaraokeIngestService>(ui.Services, file);
            var vm = ActivatorUtilities.CreateInstance<AddSongsViewModel>(ui.Services, ingest);
            var window = new Window { Width = 1240, Height = 800, Content = new AddSongsPage(vm) };
            window.Show();
            ui.Until(() => vm.Rows.Count == count, "the unfinished songs");
            Assert.Equal(paused, vm.HasPaused);
            Assert.All(vm.Rows, r => Assert.Equal(paused ? "Paused" : "Queued", r.StateText));
            if (paused)
            {
                ui.Photo("addsongs-paused", window);
                vm.ResumePausedCommand.Execute(null);
                ui.Until(() => !vm.HasPaused, "the songs to go on");
                Assert.All(vm.Rows, r => Assert.Equal("Queued", r.StateText));
            }
            window.Close();
        }
        finally
        {
            File.Delete(file);
        }
    });
}
