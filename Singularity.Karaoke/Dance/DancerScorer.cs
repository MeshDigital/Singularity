namespace Singularity.Karaoke.Dance;

/// <summary>How a pose was hit.</summary>
public enum DanceRating { Miss, Ok, Good, Super, Perfect }

/// <summary>A judged pose: its credit from 0 to 1.</summary>
public readonly record struct DanceJudgement(DanceHit Hit, double Credit)
{
    public DanceRating Rating => Credit switch
    {
        >= 0.80 => DanceRating.Perfect,
        >= 0.62 => DanceRating.Super,
        >= 0.42 => DanceRating.Good,
        >= 0.22 => DanceRating.Ok,
        _ => DanceRating.Miss,
    };
}

/// <summary>
/// Judges one dancer. For each pose it looks at how close every limb is, on the beat and at the best moment within a
/// quarter of a second of it, which counts less the earlier or later it is. Limbs that have to move for the pose count most, and they must
/// really move: standing still in a pose that happens to fit earns next to nothing. Legs count less than arms, and
/// limbs the sensor can't see (a table in front of the legs) are left out rather than counted as wrong.
/// </summary>
public sealed class DancerScorer
{
    /// <summary>How far from the beat a pose still counts.</summary>
    public const double WindowMs = 250;

    /// <summary>Within this the timing is perfect; from here to <see cref="WindowMs"/> it falls to 30%.</summary>
    public const double OnTimeMs = 80;

    /// <summary>A limb this close (degrees) is right; nothing is left at <see cref="WrongDegrees"/>.</summary>
    public const double RightDegrees = 25, WrongDegrees = 75;

    private const double KeepMs = 2500, MustMoveDegrees = 30;

    private static readonly double[] Weights = { 1.0, 1.0, 1.0, 1.0, 0.35, 0.2, 0.35, 0.2, 0.3 };

    private readonly List<(double Ms, BodyLimbs Limbs)> _seen = new();

    /// <summary>The dancer at a moment of the song (already corrected for the sensor's delay).</summary>
    public void Add(double ms, Body body)
    {
        if (_seen.Count > 0 && ms < _seen[^1].Ms) _seen.Clear(); // the song went back
        _seen.Add((ms, BodyLimbs.Of(body)));
        int old = _seen.FindIndex(s => s.Ms >= ms - KeepMs);
        if (old > 0) _seen.RemoveRange(0, old);
    }

    public DanceJudgement Judge(DanceHit hit)
    {
        double best = 0, onBeat = 0;
        int frames = 0;
        foreach (var (ms, limbs) in _seen)
        {
            double off = Math.Abs(ms - hit.TimeMs);
            if (off > WindowMs) continue;
            double close = Closeness(limbs, hit);
            double timing = off <= OnTimeMs ? 1 : 1 - 0.7 * (off - OnTimeMs) / (WindowMs - OnTimeMs);
            best = Math.Max(best, close * timing);
            if (off <= OnTimeMs) (onBeat, frames) = (onBeat + close, frames + 1);
        }
        if (best <= 0) return new DanceJudgement(hit, 0);
        // Half for the best moment, half for being there on the beat itself (when the sensor saw it).
        double credit = frames > 0 ? (best + onBeat / frames) / 2 : best;
        return new DanceJudgement(hit, credit * Moved(hit));
    }

    private static double Closeness(BodyLimbs limbs, DanceHit hit)
    {
        double sum = 0, seen = 0, all = 0;
        for (int i = 0; i < DancePose.LimbCount; i++)
        {
            var limb = (Limb)i;
            double weight = Weights[i] * (0.35 + 0.65 * Math.Min(1, DancePose.AngleBetween(hit.From, hit.Pose, limb) / 60));
            double trusted = weight * limbs.Trust(limb);
            all += weight;
            seen += trusted;
            if (trusted > 0) sum += trusted * Math.Clamp((WrongDegrees - limbs.AngleTo(hit.Pose, limb)) / (WrongDegrees - RightDegrees), 0, 1);
        }
        return seen < all * 0.4 ? 0 : sum / seen;
    }

    /// <summary>How much of the movement into the pose was made (0..1): half of the way or more is all of it.</summary>
    private double Moved(DanceHit hit)
    {
        double sum = 0, all = 0;
        for (int i = 0; i < DancePose.LimbCount; i++)
        {
            var limb = (Limb)i;
            double expected = DancePose.AngleBetween(hit.From, hit.Pose, limb);
            if (expected < MustMoveDegrees) continue;
            BodyLimbs? start = null;
            double travelled = 0;
            foreach (var (ms, limbs) in _seen)
            {
                if (ms < hit.TimeMs - 900 || ms > hit.TimeMs + WindowMs || limbs.Trust(limb) == 0) continue;
                if (start is null) start = limbs;
                else travelled = Math.Max(travelled, limbs.AngleTo(start.Value, limb));
            }
            double weight = Weights[i];
            all += weight;
            sum += weight * Math.Min(1, travelled / (expected * 0.5));
        }
        return all <= 0 ? 1 : sum / all;
    }
}
