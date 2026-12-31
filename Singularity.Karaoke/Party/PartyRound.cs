using Singularity.Contracts.UltraStar;

namespace Singularity.Karaoke.Party;

/// <summary>The stretch of a song played in party mode, in song ms: from <see cref="StartMs"/> to <see cref="EndMs"/>.</summary>
public readonly record struct PartyClip(double StartMs, double EndMs);

/// <summary>
/// Party mode sings a song for about <see cref="LengthMs"/> and moves on. A song starts <see cref="LeadMs"/> before
/// its first lyric, so nobody waits through an intro but there's time to see the first line coming. It ends
/// <see cref="LengthMs"/> later, or, when a line is being sung then, as that line ends (at most
/// <see cref="MaxOverrunMs"/> later), so nobody is cut off mid-word.
/// </summary>
public static class PartyRound
{
    public const double LengthMs = 90_000;
    public const double LeadMs = 5_000;
    public const double MaxOverrunMs = 10_000;

    /// <summary>A moment of music after the last word, before the next song.</summary>
    public const double TailMs = 750;

    /// <summary>The clip to play; null for a song without lyrics.</summary>
    public static PartyClip? For(UltraStarSong song)
    {
        var lines = song.Voices.SelectMany(Lines).Select(l => (Start: song.BeatToMs(l.Start), End: song.BeatToMs(l.End))).ToList();
        if (lines.Count == 0) return null;

        double start = Math.Max(0, lines.Min(l => l.Start) - LeadMs);
        double cut = start + LengthMs, end = cut;
        // A line sung across the cut (in either part of a duet) is finished first, if it ends soon enough.
        foreach (var line in lines.Where(l => l.Start < cut && l.End + TailMs > cut).OrderBy(l => l.End))
        {
            if (line.End + TailMs - cut > MaxOverrunMs) break;
            end = line.End + TailMs;
        }
        return new PartyClip(start, end);
    }

    /// <summary>Each line of a voice as (first beat, last beat).</summary>
    private static IEnumerable<(int Start, int End)> Lines(UltraStarVoice voice)
    {
        int start = -1, end = -1;
        foreach (var n in voice.Notes)
        {
            if (n.Type == NoteType.LineBreak)
            {
                if (start >= 0) yield return (start, end);
                start = end = -1;
                continue;
            }
            if (start < 0) start = n.StartBeat;
            end = Math.Max(end, n.StartBeat + n.DurationBeats);
        }
        if (start >= 0) yield return (start, end);
    }
}
