using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Party;
using Singularity.Tests.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace Singularity.Tests.Karaoke;

public class PartyRoundTests(ITestOutputHelper output)
{
    /// <summary>60 BPM grid: 250 ms per beat, no gap. Each line is (first beat, length in beats), one note long.</summary>
    private static UltraStarSong Song(params (int Start, int Beats)[] lines)
    {
        var notes = new List<UltraStarNote>();
        foreach (var (start, beats) in lines)
        {
            if (notes.Count > 0) notes.Add(UltraStarNote.LineBreak(start));
            notes.Add(new UltraStarNote(NoteType.Regular, start, beats, 60, "la"));
        }
        return new UltraStarSong { Title = "t", Artist = "a", AudioFile = "a.mp3", Bpm = 60, Voices = new[] { new UltraStarVoice(notes) } };
    }

    [Fact]
    public void StartsFiveSecondsBeforeTheFirstLyric()
    {
        var clip = PartyRound.For(Song((120, 8), (200, 8)))!.Value; // first lyric at 30 s
        Assert.Equal(25_000, clip.StartMs);
        Assert.Equal(115_000, clip.EndMs);
    }

    [Fact]
    public void ALyricInTheFirstSecondsStartsAtZero() =>
        Assert.Equal(0, PartyRound.For(Song((8, 8)))!.Value.StartMs);

    [Fact]
    public void ALineSungAtTheCutIsFinished()
    {
        // Cut at 25 + 90 = 115 s = beat 460; a line runs from beat 450 to 470 (117.5 s).
        var clip = PartyRound.For(Song((120, 8), (450, 20)))!.Value;
        Assert.Equal(117_500 + PartyRound.TailMs, clip.EndMs);
    }

    [Fact]
    public void AVeryLongLineIsCutAnyway()
    {
        // A line from 112.5 s to 150 s: too long to wait for.
        var clip = PartyRound.For(Song((120, 8), (450, 150)))!.Value;
        Assert.Equal(115_000, clip.EndMs);
    }

    [Fact]
    public void NoLyricsNoClip() =>
        Assert.Null(PartyRound.For(new UltraStarSong { Title = "t", Artist = "a", AudioFile = "a.mp3", Bpm = 60 }));

    [RequiresSongCollectionFact]
    public void EveryChartInTheCollectionGetsAClip()
    {
        int songs = 0, extended = 0;
        var leads = new List<double>();
        foreach (var txt in Directory.EnumerateFiles(UltraStarCorpusTests.SongsDir!, "*.txt", SearchOption.AllDirectories))
        {
            var song = UltraStarSerializer.ReadFile(txt);
            if (song.Voices.All(v => v.Notes.All(n => n.Type == NoteType.LineBreak))) continue;
            songs++;
            var clip = PartyRound.For(song)!.Value;
            double first = song.Voices.SelectMany(v => v.Notes).Where(n => n.Type != NoteType.LineBreak).Min(n => song.BeatToMs(n.StartBeat));
            Assert.True(clip.StartMs <= first && clip.StartMs >= first - PartyRound.LeadMs - 1, txt);
            double length = clip.EndMs - clip.StartMs;
            Assert.InRange(length, PartyRound.LengthMs, PartyRound.LengthMs + PartyRound.MaxOverrunMs);
            if (length > PartyRound.LengthMs) extended++;
            leads.Add(first - clip.StartMs);
        }
        output.WriteLine($"{songs} charts; {extended} wait for a line to end; intro skipped to {leads.Average() / 1000:0.0} s before the lyrics on average");
        Assert.True(songs > 0);
    }
}
