using System.Text;
using Singularity.Contracts.UltraStar;

namespace Singularity.Karaoke.Dance;

/// <summary>One pose to hit at a moment of the song.</summary>
/// <param name="From">The pose before it, to tell which limbs have to move.</param>
public sealed record DanceHit(double TimeMs, DancePose Pose, DancePose From, string Move);

/// <summary>
/// A song's choreography, made from the song itself: eight-count moves laid on its beats. The same words get the same
/// move, so a chorus is danced the same way each time; a new move is often followed by its mirror image; fuller music
/// gets livelier moves. The choice depends only on the song, so everyone can learn a song's routine and dance it again.
/// </summary>
public sealed class DanceRoutine
{
    private DanceRoutine(IReadOnlyList<DanceHit> hits) => Hits = hits;

    public IReadOnlyList<DanceHit> Hits { get; }

    public double EndMs => Hits.Count > 0 ? Hits[^1].TimeMs : 0;

    /// <summary>Words shorter than this (in letters, per eight counts) don't make a block "the same words".</summary>
    private const int MinWords = 10;

    /// <param name="beatsMs">The song's beats (<see cref="BeatTracker"/>).</param>
    /// <param name="loudness">How full the music is at a moment, in any unit; null when unknown.</param>
    public static DanceRoutine Create(UltraStarSong song, IReadOnlyList<double> beatsMs, Func<double, double>? loudness = null)
    {
        var notes = song.Voices.SelectMany(v => v.Notes).Where(n => n.Type != NoteType.LineBreak).OrderBy(n => n.StartBeat).ToList();
        if (notes.Count == 0 || beatsMs.Count < DanceMove.Counts * 2) return new DanceRoutine(Array.Empty<DanceHit>());
        double lastNoteMs = song.BeatToMs(notes[^1].StartBeat + notes[^1].DurationBeats);

        int first = PhraseStart(song, beatsMs);
        var blocks = new List<int>();
        for (int b = first; b + DanceMove.Counts <= beatsMs.Count && beatsMs[b] < lastNoteMs; b += DanceMove.Counts) blocks.Add(b);
        var levels = blocks.Select(b => loudness?.Invoke((beatsMs[b] + beatsMs[b + DanceMove.Counts - 1]) / 2) ?? 0).ToList();
        var sorted = levels.OrderBy(l => l).ToList();

        var random = new Random(Seed(song));
        var byWords = new Dictionary<string, DanceMove>();
        var hits = new List<DanceHit>();
        DanceMove? last = null;
        bool lastWasNew = false;
        var pose = DancePose.Rest;
        for (int i = 0; i < blocks.Count; i++)
        {
            double from = beatsMs[blocks[i]], to = beatsMs[blocks[i] + DanceMove.Counts - 1];
            string words = Words(song, notes, from, to);
            DanceMove move;
            if (words.Length >= MinWords && byWords.TryGetValue(words, out var known))
            {
                move = known;
                lastWasNew = false;
            }
            else if (lastWasNew && last is not null && random.NextDouble() < 0.6)
            {
                move = last.Mirrored();
                lastWasNew = false;
            }
            else
            {
                var energy = loudness is null || sorted.Count < 3 ? MoveEnergy.Medium
                    : levels[i] <= sorted[sorted.Count / 4] ? MoveEnergy.Calm
                    : levels[i] >= sorted[sorted.Count * 2 / 3] ? MoveEnergy.Lively : MoveEnergy.Medium;
                var choices = DanceMoves.All.Where(m => m.Energy == energy && (last is null || !last.Name.StartsWith(m.Name, StringComparison.Ordinal))).ToList();
                move = choices[random.Next(choices.Count)];
                lastWasNew = true;
            }
            if (words.Length >= MinWords) byWords.TryAdd(words, move);
            foreach (var h in move.Hits)
            {
                hits.Add(new DanceHit(beatsMs[blocks[i] + h.Count], h.Pose, pose, move.Name));
                pose = h.Pose;
            }
            last = move;
        }
        return new DanceRoutine(hits);
    }

    /// <summary>The coach's pose at a moment: easing into each pose so that it arrives on the beat and is held briefly.</summary>
    public DancePose At(double ms)
    {
        int next = NextIndex(ms);
        if (Hits.Count == 0) return DancePose.Rest;
        if (next >= Hits.Count) return DancePose.Between(Hits[^1].Pose, DancePose.Rest, Math.Clamp((ms - Hits[^1].TimeMs - 600) / 600, 0, 1));
        var hit = Hits[next];
        double start = next > 0 ? Hits[next - 1].TimeMs : hit.TimeMs - 1000;
        // Held for the first quarter of the way, then moving.
        double t = Math.Clamp(((ms - start) / Math.Max(1, hit.TimeMs - start) - 0.25) / 0.75, 0, 1);
        return DancePose.Between(hit.From, hit.Pose, t * t * (3 - 2 * t));
    }

    /// <summary>The first hit at or after a moment (the number of hits when there is none).</summary>
    public int NextIndex(double ms)
    {
        int low = 0, high = Hits.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (Hits[mid].TimeMs < ms) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    /// <summary>Which of the first eight beats starts the count of eight: the one on which most sung lines start.</summary>
    private static int PhraseStart(UltraStarSong song, IReadOnlyList<double> beats)
    {
        var votes = new double[DanceMove.Counts];
        foreach (var voice in song.Voices)
        {
            bool lineStart = true;
            foreach (var n in voice.Notes)
            {
                if (n.Type == NoteType.LineBreak) { lineStart = true; continue; }
                if (!lineStart) continue;
                lineStart = false;
                double ms = song.BeatToMs(n.StartBeat);
                int nearest = 0;
                while (nearest + 1 < beats.Count && Math.Abs(beats[nearest + 1] - ms) <= Math.Abs(beats[nearest] - ms)) nearest++;
                votes[nearest % DanceMove.Counts] += 1;
                votes[(nearest + 4) % DanceMove.Counts] += 0.3; // the other half of the eight is still a bar line
            }
        }
        return Array.IndexOf(votes, votes.Max());
    }

    private static string Words(UltraStarSong song, List<UltraStarNote> notes, double fromMs, double toMs)
    {
        var words = new StringBuilder();
        foreach (var n in notes)
        {
            double ms = song.BeatToMs(n.StartBeat);
            if (ms < fromMs - 200) continue;
            if (ms > toMs + 200) break;
            foreach (char c in n.Syllable) if (char.IsLetterOrDigit(c)) words.Append(char.ToLowerInvariant(c));
        }
        return words.ToString();
    }

    /// <summary>The same number for the same song on every computer and run (string.GetHashCode isn't).</summary>
    private static int Seed(UltraStarSong song)
    {
        uint hash = 2166136261;
        foreach (char c in $"{song.Artist}|{song.Title}".ToLowerInvariant()) hash = (hash ^ c) * 16777619;
        return (int)(hash & int.MaxValue);
    }
}
