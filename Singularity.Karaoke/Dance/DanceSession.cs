namespace Singularity.Karaoke.Dance;

/// <summary>A dancer as the stage shows them.</summary>
/// <param name="LastRatingAgeMs">Since the last judged pose, in song time.</param>
/// <param name="LastWasGold">The last judged pose was a gold move.</param>
public sealed record DancerView(bool Present, DanceRating LastRating, double LastRatingAgeMs, double Accuracy, bool LastWasGold = false);

/// <summary>A singer's dancers and the points they earned the singer so far.</summary>
public sealed record DanceTeamView(int Lead, int Bonus, IReadOnlyList<DancerView> Dancers);

/// <summary>Everything the dance panel draws for a frame.</summary>
/// <param name="Upcoming">The next poses, soonest first; a pose stays for a moment after its beat.</param>
/// <param name="Trailing">The coach a moment ago, for hair and cloth that follow the body.</param>
/// <param name="BeatPhase">0 on a beat, towards 1 just before the next.</param>
/// <param name="Style">Picks the costumes (<see cref="DanceRoutine.Style"/>).</param>
public sealed record DanceView(DancePose Coach, DancePose Trailing, double BeatPhase, int Style, IReadOnlyList<DanceHit> Upcoming, double PositionMs, IReadOnlyList<DanceTeamView> Teams);

/// <summary>
/// Dancing to one song: follows the line-up, judges every dancer on every pose, and adds up what each singer gets.
/// A singer's dancers together can add <see cref="MaxBonus"/> points: all of it when every place is taken and every
/// pose is perfect. The places are shared equally, so one dancer or three can earn a singer the same, and singers with
/// different numbers of people behind them compete fairly. Not thread-safe; the caller locks.
/// </summary>
public sealed class DanceSession
{
    /// <summary>On top of the 10,000 points for singing: worth dancing for, but never enough to beat clearly better singing.</summary>
    public const int MaxBonus = 1000;

    /// <summary>From a movement to its body frame arriving: the sensor's own delay.</summary>
    public const double SensorDelayMs = 70;

    /// <summary>How far ahead the coming poses show.</summary>
    public const double PreviewMs = 4000;

    private readonly DancerLineup _lineup;
    private readonly DanceRoutine _routine;
    private readonly List<Dancer> _dancers;
    private readonly double _endMs;
    private readonly int _total;
    private int _next;

    private sealed class Dancer(DancerSlot slot)
    {
        public DancerSlot Slot { get; } = slot;
        public DancerScorer Scorer { get; } = new();
        public double Credit { get; set; }
        public int Judged { get; set; }
        public DanceJudgement? Last { get; set; }
    }

    /// <param name="startMs">Poses before this don't count (the song started here).</param>
    /// <param name="endMs">Poses after this don't count (the song or the party round is over).</param>
    public DanceSession(DanceRoutine routine, DancerLineup lineup, double startMs, double endMs)
    {
        (_routine, _lineup, _endMs) = (routine, lineup, endMs);
        _next = routine.NextIndex(startMs);
        _total = routine.Hits.Skip(_next).Take(Math.Max(0, routine.NextIndex(endMs) - _next)).Sum(h => h.Weight);
        _dancers = lineup.Slots.Select(s => new Dancer(s)).ToList();
    }

    /// <summary>The people in view, as they were <see cref="SensorDelayMs"/> before <paramref name="songMs"/>. The line-up is updated by the caller.</summary>
    public void Add(IReadOnlyList<Body> bodies, double songMs)
    {
        foreach (var d in _dancers)
            if (bodies.FirstOrDefault(b => b.Id == d.Slot.BodyId) is { } body) d.Scorer.Add(songMs - SensorDelayMs, body);
        Advance(songMs);
    }

    /// <summary>Judges the poses whose time is over.</summary>
    public void Advance(double songMs)
    {
        while (_next < _routine.Hits.Count && _routine.Hits[_next] is var hit && hit.TimeMs < _endMs
               && songMs - SensorDelayMs > hit.TimeMs + DancerScorer.WindowMs)
        {
            foreach (var d in _dancers.Where(d => d.Slot.IsTaken))
            {
                var judged = d.Scorer.Judge(hit);
                d.Last = judged;
                d.Credit += judged.Credit * hit.Weight;
                d.Judged += hit.Weight;
            }
            _next++;
        }
    }

    public int BonusOf(int lead)
    {
        var team = _dancers.Where(d => d.Slot.Lead == lead).ToList();
        return team.Count == 0 || _total == 0 ? 0 : (int)Math.Round(MaxBonus * team.Sum(d => d.Credit) / (team.Count * _total) / 10) * 10;
    }

    public DanceView View(double songMs)
    {
        var coming = new List<DanceHit>();
        for (int i = _routine.NextIndex(songMs - 400); i < _routine.Hits.Count && _routine.Hits[i].TimeMs < songMs + PreviewMs; i++) coming.Add(_routine.Hits[i]);
        return new DanceView(_routine.At(songMs), _routine.At(songMs - 110), _routine.BeatPhase(songMs), _routine.Style, coming, songMs, _dancers.GroupBy(d => d.Slot.Lead)
            .Select(g => new DanceTeamView(g.Key, BonusOf(g.Key), g.Select(d => new DancerView(d.Slot.IsTaken,
                d.Last?.Rating ?? DanceRating.Miss, d.Last is { } l ? songMs - l.Hit.TimeMs : double.MaxValue, d.Judged > 0 ? d.Credit / d.Judged : 0, d.Last?.Hit.IsGold == true)).ToList())).ToList());
    }
}
