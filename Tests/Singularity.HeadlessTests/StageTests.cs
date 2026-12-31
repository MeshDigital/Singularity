using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke;
using Singularity.Karaoke.Dance;
using Singularity.Karaoke.Display;
using Singularity.Karaoke.Library;
using Singularity.Karaoke.Pitch;
using Singularity.Karaoke.Scoring;
using Singularity.Services.Karaoke.Dance;
using Singularity.ViewModels.Karaoke;
using Singularity.Views.Avalonia.Karaoke;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>The singing screen: it takes the whole window, and gives it back.</summary>
public class StageTests
{
    private static (SingViewModel Vm, SongEntry Entry) StartSong(HeadlessUi ui, int song)
    {
        var entry = ui.OpenSongSelect().Songs[song].Entry;
        var vm = ui.Services.GetRequiredService<SingViewModel>();
        vm.Start(entry); // without a sound card the audio doesn't open; the page still shows
        ui.Open("Sing");
        ui.Until(() => vm.Backdrop is not null, "the backdrop");
        return (vm, entry);
    }

    private static SingStage StageOf(HeadlessUi ui) => ui.Window.GetVisualDescendants().OfType<SingStage>().Single();

    /// <summary>A moment in the middle of the second line, sung well by player 1 and less so by player 2.</summary>
    private static StageSnapshot Moment(SongEntry entry, int players)
    {
        var song = entry.Song;
        var lyrics = new LyricsTimeline(song.Voices[0]);
        double beat = lyrics.At(0).Next!.StartBeat + 30;
        var frame = lyrics.At(beat);
        var lane = new NoteLaneLayout(frame.Current!, song.Voices[0].Notes);
        PlayerSnapshot Singer(int player)
        {
            var hits = lane.Notes
                .SelectMany(n => Enumerable.Range(n.StartBeat, n.DurationBeats).Select(b => new BeatJudgement(n, b, 1, player == 1 ? 0.05 : 0.4)))
                .Where(h => h.Beat < beat && (player == 1 || h.Beat % 9 < 6)).ToList();
            double midi = (lane.TargetAt(beat)?.MidiTone ?? 60) + (player == 1 ? 0 : 1);
            var reading = new PitchReading(beat, new PitchEstimate(440 * Math.Pow(2, (midi - 69) / 12), 0.98, -18));
            return new PlayerSnapshot(player, 0, frame, lane, hits, reading, player switch { 1 => 8730, 2 => 5210, _ => 7340 },
                new LineResult(0, 0.95, player == 1 ? LineRating.Perfect : LineRating.Good, 90), 3);
        }
        var map = SongMap.For(song, song.MillisecondsPerBeat * lyrics.LineCount * 56);
        return new StageSnapshot(beat, Enumerable.Range(1, players).Select(Singer).ToList(), false, null, 1, SongProgress: 0.3, Map: map,
            PositionMs: beat * song.MillisecondsPerBeat, MsPerBeat: song.MillisecondsPerBeat);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 9)]
    [InlineData(3, 4)]
    public void Stage(int players, int song) => HeadlessUi.Run(ui =>
    {
        var (vm, entry) = StartSong(ui, song);
        StageOf(ui).Still = Moment(entry, players);
        ui.Settle();
        vm.Status = ""; // no sound device where the photos are usually taken
        ui.Photo($"stage-{players}");
        if (players == 1)
        {
            vm.IsPaused = true;
            ui.Photo("stage-paused");
            vm.IsPaused = false;
        }
        vm.BackCommand.Execute(null);
        ui.Settle();
    });

    [Fact]
    public void Lyrics_AreDrawnOverTheVideo_InItsColours() => HeadlessUi.Run(ui =>
    {
        var (vm, entry) = StartSong(ui, 0);
        var pixels = ColourTests.Frame();
        vm.Colours.Follow(pixels, 640, 360);
        StageOf(ui).Still = Moment(entry, 1) with { Video = ColourTests.Picture(pixels) };
        vm.Status = "";
        ui.Settle();
        ui.Photo("stage-video");
        try
        {
            vm.Colours.Selected = vm.Colours.Choices.Single(c => c.Key == "Ocean");
            ui.Settle();
            ui.Photo("stage-video-ocean");
            // The hardest case for the text: a nearly white scene.
            var white = ColourTests.Frame(Avalonia.Media.Color.FromRgb(235, 235, 230));
            vm.Colours.Selected = vm.Colours.Choices[0];
            for (int i = 0; i < 100; i++) vm.Colours.Follow(white, 640, 360);
            Assert.Equal(1, vm.Colours.ShadeOverVideo);
            StageOf(ui).Still = Moment(entry, 1) with { Video = ColourTests.Picture(white) };
            ui.Photo("stage-video-white");
        }
        finally { vm.Colours.Selected = vm.Colours.Choices[0]; }
        vm.BackCommand.Execute(null);
        ui.Settle();
        Assert.Equal(StageColours.FromSong, vm.Colours.Selected.Key);
    });

    /// <summary>Background dancers around the song, in each of the places the user can pick.</summary>
    [Theory]
    [InlineData(DancerPlace.Sides, 1)]
    [InlineData(DancerPlace.Sides, 3)]
    [InlineData(DancerPlace.Behind, 1)]
    [InlineData(DancerPlace.Behind, 2)]
    [InlineData(DancerPlace.Panel, 2)]
    public void Dancers_FitAroundTheSong(DancerPlace place, int players) => HeadlessUi.Run(ui =>
    {
        var (vm, entry) = StartSong(ui, 9);
        var pixels = ColourTests.Frame();
        vm.Colours.Follow(pixels, 640, 360);
        var song = entry.Song;
        var routine = DanceRoutine.Create(song, BeatTracker.FromChart(song.Bpm, song.GapMs, 60_000));
        var hit = routine.Hits[routine.Hits.Count / 2];
        var ratings = new[] { DanceRating.Perfect, DanceRating.Good, DanceRating.Miss };
        var teams = Enumerable.Range(1, players).Select(p => new DanceTeamView(p, 640 - p * 90,
            Enumerable.Range(0, 2).Select(d => new DancerView(p < 3 || d == 0, ratings[(p + d) % 3], 420, 0.86 - 0.1 * d)).ToList())).ToList();
        vm.DanceFrame = new DanceFrame(new DanceView(hit.Pose, hit.From, 0.2, routine.Style,
            routine.Hits.Where(h => h.TimeMs >= hit.TimeMs - 200 && h.TimeMs < hit.TimeMs + 4000).ToList(), hit.TimeMs, teams), BodySourceState.Watching, 2 * players, place, DancerLook.Costumes);
        vm.HasDancers = true;
        vm.Status = "";
        var stage = StageOf(ui);
        stage.Still = Moment(entry, players) with { Video = ColourTests.Picture(pixels) };
        ui.Settle();
        Assert.Equal(place == DancerPlace.Sides, stage.SideRoom > 0);
        Assert.Equal(place == DancerPlace.Panel, stage.Margin.Right > 0);
        Assert.Equal(players == 2, stage.HasTwoLanes);
        ui.Photo($"dancers-{place.ToString().ToLowerInvariant()}-{players}");
        vm.HasDancers = false;
        ui.Settle();
        Assert.Equal(0, stage.SideRoom); // the notes take the room back
        vm.BackCommand.Execute(null);
        ui.Settle();
    });

    [Fact]
    public void Results_NameTheWinner_AndADrawHasNone() => HeadlessUi.Run(ui =>
    {
        var (vm, _) = StartSong(ui, 9);
        PlayerResult Of(string name, int score, int player) =>
            new(name, score, ScoreTitles.For(score), $"{score - 2230:N0}", "1,360", "870", "6 perfect, 39 great of 46 lines · 92% on time", player == 1 ? "New high score!" : "", player);

        vm.PublishResults(new[] { Of("Sam", 8730, 1), Of("Robin", 5210, 2) });
        Assert.Equal(new[] { true, false }, vm.Results.Select(r => r.Won));
        ui.Settle(2200);
        ui.Photo("results-2");

        vm.PublishResults(new[] { Of("Sam", 7000, 1), Of("Robin", 7000, 2) });
        Assert.DoesNotContain(vm.Results, r => r.Won);

        vm.PublishResults(new[] { Of("Sam", 8730, 1) });
        Assert.False(vm.Results.Single().Won); // nobody to beat
        ui.Settle(2200);
        ui.Photo("results-1");

        vm.PublishResults(new[] { Of("Sam", 8730, 1) with { Dance = "+640" }, Of("Robin", 5210, 2) with { Dance = "+210" }, Of("Alex", 7340, 3) with { Dance = "+0" } });
        Assert.Equal(new[] { true, false, false }, vm.Results.Select(r => r.Won));
        Assert.Contains(vm.Results[0].Rows, r => r is { Label: "Dancers", Value: "+640" });
        ui.Settle(2200);
        ui.Photo("results-3");
        vm.BackCommand.Execute(null);
        ui.Settle();
    });

    [Fact]
    public void Singing_TakesTheWholeWindow_AndTheMenuComesBackAsItWas() => HeadlessUi.Run(ui =>
    {
        ui.OpenSongSelect();
        ui.Main.IsNavigationMini = true;
        var (vm, _) = StartSong(ui, 3);

        Assert.True(ui.Main.IsSinging);
        Assert.False(ui.Main.ShowTopBar);
        Assert.Equal(ui.Window.ClientSize.Width, StageOf(ui).Bounds.Width);
        Assert.Equal(ui.Window.ClientSize.Height, StageOf(ui).Bounds.Height);

        vm.BackCommand.Execute(null);
        ui.Settle();
        Assert.False(ui.Main.IsSinging);
        Assert.True(ui.Main.ShowTopBar);
        Assert.True(ui.Main.IsNavigationMini);
        Assert.False(ui.Main.IsNavigationCollapsed);

        ui.Main.IsNavigationMini = false;
        ui.Settle();
    });
}
