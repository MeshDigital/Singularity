using System.Text.Json;
using Singularity.Contracts.UltraStar;

namespace Singularity.Karaoke.Dance;

/// <summary>Someone's own dance to a song: their pose twenty times a second, by song time.</summary>
public sealed class DanceRecording
{
    public const double StepMs = 50;

    private readonly IReadOnlyList<DancePose> _poses;

    public DanceRecording(double startMs, IReadOnlyList<DancePose> poses) => (StartMs, _poses) = (startMs, poses);

    public double StartMs { get; }
    public double EndMs => StartMs + Math.Max(0, _poses.Count - 1) * StepMs;

    public bool Covers(double ms) => _poses.Count > 1 && ms >= StartMs && ms <= EndMs;

    public DancePose At(double ms)
    {
        double at = Math.Clamp((ms - StartMs) / StepMs, 0, _poses.Count - 1);
        int i = Math.Min((int)at, _poses.Count - 2);
        return DancePose.Between(_poses[i], _poses[i + 1], at - i);
    }

    private sealed record File(string Artist, string Title, double StartMs, double StepMs, double[][] Poses);

    public string ToJson(UltraStarSong song) => JsonSerializer.Serialize(new File(song.Artist, song.Title, Math.Round(StartMs), StepMs,
        _poses.Select(p => Enumerable.Range(0, DancePose.LimbCount).Select(l => Math.Round(p[(Limb)l], 1)).ToArray()).ToArray()));

    /// <summary>Null when it isn't a recording.</summary>
    public static DanceRecording? FromJson(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<File>(json);
            if (file is null || file.StepMs != StepMs || file.Poses.Length < 2 || file.Poses.Any(p => p.Length != DancePose.LimbCount || p.Any(a => !double.IsFinite(a)))) return null;
            return new DanceRecording(file.StartMs, file.Poses.Select(p => new DancePose(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7], p[8])).ToList());
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException)
        {
            return null;
        }
    }
}

/// <summary>
/// Writes down how one person dances, seen from the front as the screen shows it. A limb the sensor doesn't see, or that
/// points at it (its angle from the front means nothing then), keeps its last angle. Not thread-safe; the caller locks.
/// </summary>
public sealed class DanceRecorder
{
    /// <summary>Shorter recordings aren't worth keeping.</summary>
    public const double MinimumMs = 15_000;

    private readonly List<(double Ms, DancePose Pose)> _frames = new();

    public DancePose Latest => _frames.Count > 0 ? _frames[^1].Pose : DancePose.Rest;

    public double LengthMs => _frames.Count > 1 ? _frames[^1].Ms - _frames[0].Ms : 0;

    /// <param name="ms">When this was danced, in song time.</param>
    public void Add(double ms, Body body)
    {
        int later = _frames.FindIndex(f => f.Ms >= ms); // the song went back: record over it
        if (later >= 0) _frames.RemoveRange(later, _frames.Count - later);
        _frames.Add((ms, PoseOf(body, Latest)));
    }

    /// <summary>The recording, steadied over about a tenth of a second; null when it is too short.</summary>
    public DanceRecording? Finish()
    {
        if (LengthMs < MinimumMs) return null;
        double start = _frames[0].Ms;
        var poses = new List<DancePose>();
        int from = 0;
        for (double ms = start; ms <= _frames[^1].Ms; ms += DanceRecording.StepMs)
        {
            while (_frames[from].Ms < ms - 60 && from < _frames.Count - 1) from++;
            var sum = new double[DancePose.LimbCount];
            int count = 0;
            for (int i = from; i < _frames.Count && (_frames[i].Ms <= ms + 60 || count == 0); i++, count++)
                for (int l = 0; l < sum.Length; l++) sum[l] += _frames[i].Pose[(Limb)l];
            double L(Limb limb) => sum[(int)limb] / count;
            poses.Add(new DancePose(L(Limb.LeftUpperArm), L(Limb.LeftForearm), L(Limb.RightUpperArm), L(Limb.RightForearm),
                L(Limb.LeftThigh), L(Limb.LeftShin), L(Limb.RightThigh), L(Limb.RightShin), L(Limb.Torso)));
        }
        return new DanceRecording(start, poses);
    }

    internal static DancePose PoseOf(Body body, DancePose last)
    {
        double Angle(Limb limb, BodyJoint from, BodyJoint to)
        {
            double before = last[limb];
            var d = body[to] - body[from];
            double seen = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (Math.Min((int)body.TrackingOf(from), (int)body.TrackingOf(to)) == 0 || seen < 0.35 * d.Length() || seen < 0.02) return before;
            bool left = limb is Limb.LeftUpperArm or Limb.LeftForearm or Limb.LeftThigh or Limb.LeftShin;
            double angle = (limb == Limb.Torso ? Math.Atan2(d.X, d.Y) : Math.Atan2(left ? -d.X : d.X, -d.Y)) * 180 / Math.PI;
            // The same direction, named so that the limb turns the short way from where it was.
            return angle + 360 * Math.Round((before - angle) / 360);
        }
        return new DancePose(
            Angle(Limb.LeftUpperArm, BodyJoint.ShoulderLeft, BodyJoint.ElbowLeft), Angle(Limb.LeftForearm, BodyJoint.ElbowLeft, BodyJoint.WristLeft),
            Angle(Limb.RightUpperArm, BodyJoint.ShoulderRight, BodyJoint.ElbowRight), Angle(Limb.RightForearm, BodyJoint.ElbowRight, BodyJoint.WristRight),
            Angle(Limb.LeftThigh, BodyJoint.HipLeft, BodyJoint.KneeLeft), Angle(Limb.LeftShin, BodyJoint.KneeLeft, BodyJoint.AnkleLeft),
            Angle(Limb.RightThigh, BodyJoint.HipRight, BodyJoint.KneeRight), Angle(Limb.RightShin, BodyJoint.KneeRight, BodyJoint.AnkleRight),
            Angle(Limb.Torso, BodyJoint.SpineBase, BodyJoint.SpineShoulder));
    }
}
