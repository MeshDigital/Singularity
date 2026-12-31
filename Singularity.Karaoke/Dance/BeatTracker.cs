using Singularity.Karaoke.Sync;

namespace Singularity.Karaoke.Dance;

/// <summary>
/// Finds the beats people move to, from the sound itself. A chart's own beats can't be used: its #BPM is a grid for
/// notes (often two or four times the music's, sometimes unrelated to it) and beat 0 is the first note, not a drum.
/// The tempo is the strongest repeat in the onsets at 85-170 a minute, preferring the chart's when it agrees; the beats
/// are then placed by dynamic programming (Ellis, "Beat Tracking by Dynamic Programming", 2007), so they follow a band
/// that speeds up a little.
/// </summary>
public static class BeatTracker
{
    /// <summary>The range of a danceable count: exactly one octave, so every tempo has one place in it.</summary>
    public const double MinBpm = 85, MaxBpm = 170;

    private const double StepMs = 10;

    /// <summary>The chart's tempo as a danceable count (halved or doubled into range).</summary>
    public static double FoldBpm(double bpm)
    {
        if (!(bpm > 0) || double.IsInfinity(bpm)) return 120;
        while (bpm >= MaxBpm) bpm /= 2;
        while (bpm < MinBpm) bpm *= 2;
        return bpm;
    }

    /// <summary>The beats in ms, over the whole recording; empty when it is too short or silent.</summary>
    public static double[] Track(ReadOnlySpan<float> mono, int sampleRate, double chartBpm) =>
        TrackEnvelope(VideoSync.OnsetEnvelope(mono, sampleRate), chartBpm);

    /// <summary>Evenly spaced beats from the chart's tempo, for when the sound can't be read.</summary>
    public static double[] FromChart(double chartBpm, double gapMs, double endMs)
    {
        double period = 60_000 / FoldBpm(chartBpm);
        double first = gapMs - Math.Floor(gapMs / period) * period;
        return Enumerable.Range(0, Math.Max(0, (int)((endMs - first) / period))).Select(i => first + i * period).ToArray();
    }

    internal static double[] TrackEnvelope(float[] onsets, double chartBpm)
    {
        if (onsets.Length < 1000) return Array.Empty<double>();
        double mean = onsets.Average(o => (double)o);
        double deviation = Math.Sqrt(onsets.Average(o => (o - mean) * (o - mean)));
        if (deviation < 1e-9) return Array.Empty<double>();
        // Smoothed over a few steps, so a drum a step early or late still counts.
        var x = new double[onsets.Length];
        double[] kernel = { 0.1, 0.25, 0.3, 0.25, 0.1 };
        for (int i = 2; i < x.Length - 2; i++)
            for (int k = 0; k < 5; k++) x[i] += (onsets[i + k - 2] - mean) / deviation * kernel[k];

        double period = PeriodSteps(x, chartBpm);
        return Place(x, period).Select(i => i * StepMs).ToArray();
    }

    /// <summary>The count's length in steps, to a fraction of a step.</summary>
    private static double PeriodSteps(double[] x, double chartBpm)
    {
        double hint = 60_000 / FoldBpm(chartBpm) / StepMs;
        int from = (int)(60_000 / MaxBpm / StepMs), to = (int)Math.Ceiling(60_000 / MinBpm / StepMs);
        const int multiples = 8; // agreeing over eight counts tells 120 from 121 a minute
        var auto = new double[to * multiples + 2];
        for (int lag = from; lag < auto.Length && lag < x.Length / 2; lag++)
        {
            double sum = 0;
            for (int i = lag; i < x.Length; i++) sum += x[i] * x[i - lag];
            auto[lag] = sum / (x.Length - lag);
        }
        double At(double lag)
        {
            int i = (int)lag;
            return i + 1 < auto.Length ? auto[i] + (auto[i + 1] - auto[i]) * (lag - i) : 0;
        }

        double best = hint, bestScore = double.MinValue;
        for (double p = from; p <= to; p += 0.1)
        {
            double score = 0;
            foreach (int m in new[] { 1, 2, 4, 8 }) score += At(p * m);
            if (Math.Abs(p / hint - 1) < 0.02) score += Math.Abs(score) * 0.25; // the chart agrees
            if (score > bestScore) (bestScore, best) = (score, p);
        }
        return best;
    }

    private static List<int> Place(double[] x, double period)
    {
        const double tightness = 100;
        int near = Math.Max(1, (int)(period / 2)), far = (int)(period * 2);
        var penalty = new double[far + 1];
        for (int lag = near; lag <= far; lag++) penalty[lag] = -tightness * Math.Pow(Math.Log(lag / period), 2);

        var score = new double[x.Length];
        var previous = new int[x.Length];
        for (int t = 0; t < x.Length; t++)
        {
            double best = 0;
            int from = -1;
            for (int lag = near; lag <= far && lag <= t; lag++)
            {
                double s = score[t - lag] + penalty[lag];
                if (s > best) (best, from) = (s, t - lag);
            }
            score[t] = x[t] + best;
            previous[t] = from;
        }

        int end = x.Length - 1;
        for (int t = Math.Max(0, x.Length - (int)Math.Ceiling(period)); t < x.Length; t++) if (score[t] > score[end]) end = t;
        var beats = new List<int>();
        for (int t = end; t >= 0; t = previous[t]) beats.Add(t);
        beats.Reverse();
        return beats;
    }
}
