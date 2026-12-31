using System.Text;
using Singularity.Contracts.UltraStar;

namespace Singularity.Karaoke.Dance;

/// <summary>One pose to hit at a moment of the song.</summary>
/// <param name="From">The pose before it, to tell which limbs have to move.</param>
/// <param name="Word">The sung word this pose acts out, or empty.</param>
/// <param name="IsGold">One of a song's few big moments, worth <see cref="GoldWeight"/> poses.</param>
public sealed record DanceHit(double TimeMs, DancePose Pose, DancePose From, string Move, string Word = "", bool IsGold = false)
{
    public const int GoldWeight = 4;

    public int Weight => IsGold ? GoldWeight : 1;
}

/// <summary>
/// A song's choreography, made from the song itself: eight-count moves laid on its beats. The same words get the same
/// move, so a chorus is danced the same way each time, with moves the verses don't have; a new move is often followed by
/// its mirror image; fuller music gets livelier moves; and words that can be shown ("heart", "fly", "you") are acted out
/// when they are sung (<see cref="WordGestures"/>). The choice depends only on the song, so everyone can learn a song's routine and dance it again.
/// </summary>
public sealed class DanceRoutine
{
    private readonly IReadOnlyList<double> _beats;

    private readonly DanceRecording? _recording;

    private DanceRoutine(IReadOnlyList<DanceHit> hits, IReadOnlyList<double> beats, int style, DanceRecording? recording = null) =>
        (Hits, _beats, Style, _recording) = (hits, beats, style, recording);

    /// <summary>Someone's own dance is (part of) this routine.</summary>
    public bool IsRecorded => _recording is not null;

    /// <summary>
    /// This routine with someone's own dance where there is one. The screen shows their real movement; what is judged is
    /// the pose they were in on every second beat, when they had moved since the last.
    /// </summary>
    public DanceRoutine With(DanceRecording recording)
    {
        var hits = Hits.Where(h => !recording.Covers(h.TimeMs)).ToList();
        int first = Hits.Count > 0 ? Enumerable.Range(0, _beats.Count).FirstOrDefault(i => _beats[i] >= Hits[0].TimeMs) % 2 : 0;
        var last = DancePose.Rest;
        for (int i = first; i < _beats.Count; i += 2)
        {
            if (!recording.Covers(_beats[i])) continue;
            var pose = recording.At(_beats[i]);
            if (Enumerable.Range(0, 4).Max(l => DancePose.AngleBetween(last, pose, (Limb)l)) < 35) continue;
            hits.Add(new DanceHit(_beats[i], pose, last, "Recorded"));
            last = pose;
        }
        hits = hits.Select(h => h with { IsGold = false }).OrderBy(h => h.TimeMs).ToList();
        MarkGold(hits, i => Enumerable.Range(0, 4).Sum(l => DancePose.AngleBetween(hits[i].From, hits[i].Pose, (Limb)l)));
        return new DanceRoutine(hits, _beats, Style, recording);
    }

    /// <summary>Up to four gold moves, the highest ranked, well apart and with an arm that really goes somewhere.</summary>
    private static void MarkGold(List<DanceHit> hits, Func<int, double> rank)
    {
        const double apartMs = 25_000;
        var gold = new List<int>();
        foreach (int i in Enumerable.Range(0, hits.Count).OrderByDescending(rank).ThenBy(i => i))
        {
            if (gold.Count == 4) break;
            if (gold.Any(g => Math.Abs(hits[g].TimeMs - hits[i].TimeMs) < apartMs)) continue;
            if (Enumerable.Range(0, 4).Max(l => DancePose.AngleBetween(hits[i].From, hits[i].Pose, (Limb)l)) < 60) continue;
            gold.Add(i);
        }
        foreach (int i in gold) hits[i] = hits[i] with { IsGold = true };
    }

    /// <summary>A number that belongs to the song: picks the costumes, so a song always has the same crew.</summary>
    public int Style { get; }

    /// <summary>How far the music is between two beats: 0 on a beat, towards 1 just before the next.</summary>
    public double BeatPhase(double ms)
    {
        int low = 0, high = _beats.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (_beats[mid] <= ms) low = mid + 1;
            else high = mid;
        }
        return low == 0 || low == _beats.Count ? 0 : (ms - _beats[low - 1]) / Math.Max(1, _beats[low] - _beats[low - 1]);
    }

    public IReadOnlyList<DanceHit> Hits { get; }

    public double EndMs => Hits.Count > 0 ? Hits[^1].TimeMs : 0;

    /// <summary>Words shorter than this (in letters, per eight counts) don't make a block "the same words".</summary>
    private const int MinWords = 10;

    /// <param name="beatsMs">The song's beats (<see cref="BeatTracker"/>).</param>
    /// <param name="loudness">How full the music is at a moment, in any unit; null when unknown.</param>
    public static DanceRoutine Create(UltraStarSong song, IReadOnlyList<double> beatsMs, Func<double, double>? loudness = null)
    {
        var notes = song.Voices.SelectMany(v => v.Notes).Where(n => n.Type != NoteType.LineBreak).OrderBy(n => n.StartBeat).ToList();
        if (notes.Count == 0 || beatsMs.Count < DanceMove.Counts * 2) return new DanceRoutine(Array.Empty<DanceHit>(), beatsMs, Seed(song));
        double lastNoteMs = song.BeatToMs(notes[^1].StartBeat + notes[^1].DurationBeats);

        int first = PhraseStart(song, beatsMs);
        var blocks = new List<int>();
        for (int b = first; b + DanceMove.Counts <= beatsMs.Count && beatsMs[b] < lastNoteMs; b += DanceMove.Counts) blocks.Add(b);
        var levels = blocks.Select(b => loudness?.Invoke((beatsMs[b] + beatsMs[b + DanceMove.Counts - 1]) / 2) ?? 0).ToList();
        var sorted = levels.OrderBy(l => l).ToList();

        var random = new Random(Seed(song));
        var texts = blocks.Select(b => Words(song, notes, beatsMs[b], beatsMs[b + DanceMove.Counts - 1])).ToList();
        var repeated = texts.Where(t => t.Length >= MinWords).GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var chorusMoves = new HashSet<string>(); // kept for the repeated parts
        var recent = new Queue<string>();
        var gestures = WordGestures.In(song);
        var byWords = new Dictionary<string, DanceMove>();
        var hits = new List<DanceHit>();
        var ranks = new List<double>(); // of each hit, for the gold moves: the ends of choruses, where the music is fullest
        double loudest = Math.Max(1e-9, sorted.Count > 0 ? sorted[^1] : 0);
        DanceMove? last = null;
        bool lastWasNew = false;
        var pose = DancePose.Rest;
        for (int i = 0; i < blocks.Count; i++)
        {
            double from = beatsMs[blocks[i]], to = beatsMs[blocks[i] + DanceMove.Counts - 1];
            string words = texts[i];
            bool chorus = repeated.Contains(words);
            DanceMove move;
            if (words.Length >= MinWords && byWords.TryGetValue(words, out var known))
            {
                move = known;
                lastWasNew = false;
            }
            else if (lastWasNew && !chorus && last is not null && random.NextDouble() < 0.6)
            {
                move = last.Mirrored();
                lastWasNew = false;
            }
            else
            {
                var energy = loudness is null || sorted.Count < 3 ? MoveEnergy.Medium
                    : levels[i] <= sorted[sorted.Count / 4] ? MoveEnergy.Calm
                    : levels[i] >= sorted[sorted.Count * 2 / 3] ? MoveEnergy.Lively : MoveEnergy.Medium;
                if (chorus && energy != MoveEnergy.Lively) energy++;
                // Not one of the last few, and nothing from the chorus elsewhere, as far as the choice allows.
                var all = DanceMoves.All.Where(m => m.Energy == energy).ToList();
                var choices = all.Where(m => !recent.Contains(m.Name) && !chorusMoves.Contains(m.Name)).ToList();
                if (choices.Count == 0) choices = all.Where(m => !recent.Contains(m.Name)).ToList();
                move = choices[random.Next(choices.Count)];
                if (chorus && chorusMoves.Count < 2) chorusMoves.Add(move.Name);
                recent.Enqueue(move.Name);
                if (recent.Count > 3) recent.Dequeue();
                lastWasNew = true;
            }
            if (words.Length >= MinWords) byWords.TryAdd(words, move);
            int acted = 0;
            foreach (var h in move.Hits)
            {
                double at = beatsMs[blocks[i] + h.Count];
                double half = (to - from) / (DanceMove.Counts - 1); // a beat either side
                var said = gestures.Where(g => Math.Abs(g.TimeMs - at) <= half).OrderBy(g => Math.Abs(g.TimeMs - at)).FirstOrDefault();
                // Never two gestures in a row and two of eight counts at most: the move has to stay recognisable.
                if (said is not null && (acted == 2 || hits.Count > 0 && hits[^1].Word.Length > 0)) said = null;
                if (said is not null) acted++;
                var next = said is null ? h.Pose : said.Pose with { LeftThigh = h.Pose.LeftThigh, LeftShin = h.Pose.LeftShin, RightThigh = h.Pose.RightThigh, RightShin = h.Pose.RightShin };
                hits.Add(new DanceHit(at, next, pose, move.Name, said?.Word ?? ""));
                ranks.Add(levels[i] / loudest + (chorus ? 1 : 0) + (h == move.Hits[^1] ? 0.5 : 0));
                pose = next;
            }
            last = move;
        }
        MarkGold(hits, i => ranks[i]);
        return new DanceRoutine(hits, beatsMs, Seed(song));
    }

    /// <summary>The coach's pose at a moment: easing into each pose so that it arrives on the beat and is held briefly.</summary>
    public DancePose At(double ms)
    {
        if (_recording?.Covers(ms) == true) return _recording.At(ms);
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
