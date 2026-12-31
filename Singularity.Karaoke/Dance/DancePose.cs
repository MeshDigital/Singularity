using System.Numerics;

namespace Singularity.Karaoke.Dance;

/// <summary>The limbs a pose is made of and judged by.</summary>
public enum Limb { LeftUpperArm, LeftForearm, RightUpperArm, RightForearm, LeftThigh, LeftShin, RightThigh, RightShin, Torso }

/// <summary>
/// A dance pose seen from the front, as an angle in degrees per limb: 0 hangs straight down, 90 points straight out to
/// that limb's own side, 180 straight up, and negative crosses the body. Left and right are the dancer's own; on screen
/// the coach is a mirror, so the dancer's right is on the right. The torso leans to the dancer's right when positive.
/// </summary>
public readonly record struct DancePose(
    double LeftUpperArm, double LeftForearm, double RightUpperArm, double RightForearm,
    double LeftThigh = 6, double LeftShin = 4, double RightThigh = 6, double RightShin = 4, double Torso = 0)
{
    public const int LimbCount = 9;

    /// <summary>Standing with the arms hanging: what a coach does between moves.</summary>
    public static readonly DancePose Rest = new(12, 6, 12, 6);

    public double this[Limb limb] => limb switch
    {
        Limb.LeftUpperArm => LeftUpperArm, Limb.LeftForearm => LeftForearm,
        Limb.RightUpperArm => RightUpperArm, Limb.RightForearm => RightForearm,
        Limb.LeftThigh => LeftThigh, Limb.LeftShin => LeftShin,
        Limb.RightThigh => RightThigh, Limb.RightShin => RightShin,
        _ => Torso,
    };

    /// <summary>The same pose with left and right swapped.</summary>
    public DancePose Mirrored => new(RightUpperArm, RightForearm, LeftUpperArm, LeftForearm, RightThigh, RightShin, LeftThigh, LeftShin, -Torso);

    /// <summary>The limb's direction: X to the dancer's right, Y up.</summary>
    public Vector2 Direction(Limb limb)
    {
        double a = this[limb] * Math.PI / 180;
        return limb switch
        {
            Limb.Torso => new((float)Math.Sin(a), (float)Math.Cos(a)),
            Limb.LeftUpperArm or Limb.LeftForearm or Limb.LeftThigh or Limb.LeftShin => new(-(float)Math.Sin(a), -(float)Math.Cos(a)),
            _ => new((float)Math.Sin(a), -(float)Math.Cos(a)),
        };
    }

    /// <summary>Part of the way (0..1) from one pose to another, each limb turning by its angle.</summary>
    public static DancePose Between(DancePose a, DancePose b, double t)
    {
        double L(double x, double y) => x + (y - x) * t;
        return new(L(a.LeftUpperArm, b.LeftUpperArm), L(a.LeftForearm, b.LeftForearm), L(a.RightUpperArm, b.RightUpperArm), L(a.RightForearm, b.RightForearm),
            L(a.LeftThigh, b.LeftThigh), L(a.LeftShin, b.LeftShin), L(a.RightThigh, b.RightThigh), L(a.RightShin, b.RightShin), L(a.Torso, b.Torso));
    }

    /// <summary>The angle in degrees between a limb in two poses.</summary>
    public static double AngleBetween(DancePose a, DancePose b, Limb limb) => Degrees(a.Direction(limb), b.Direction(limb));

    private static double Degrees(Vector2 a, Vector2 b) => Math.Acos(Math.Clamp(Vector2.Dot(a, b), -1f, 1f)) * 180 / Math.PI;
}

/// <summary>The limb directions of a real person, from the sensor's joints.</summary>
public readonly struct BodyLimbs
{
    /// <summary>Depth counts half: a sensor on a shelf looks down a little, and arms are never quite in one plane.</summary>
    private const float DepthWeight = 0.5f;

    private readonly Vector3[] _directions;
    private readonly double[] _trust;

    private BodyLimbs(Vector3[] directions, double[] trust) => (_directions, _trust) = (directions, trust);

    public Vector3 this[Limb limb] => _directions[(int)limb];

    /// <summary>How well the limb was seen: 1 both ends seen, 0.5 when one is a guess, 0 not at all.</summary>
    public double Trust(Limb limb) => _trust[(int)limb];

    private static readonly (BodyJoint From, BodyJoint To)[] Ends =
    {
        (BodyJoint.ShoulderLeft, BodyJoint.ElbowLeft), (BodyJoint.ElbowLeft, BodyJoint.WristLeft),
        (BodyJoint.ShoulderRight, BodyJoint.ElbowRight), (BodyJoint.ElbowRight, BodyJoint.WristRight),
        (BodyJoint.HipLeft, BodyJoint.KneeLeft), (BodyJoint.KneeLeft, BodyJoint.AnkleLeft),
        (BodyJoint.HipRight, BodyJoint.KneeRight), (BodyJoint.KneeRight, BodyJoint.AnkleRight),
        (BodyJoint.SpineBase, BodyJoint.SpineShoulder),
    };

    public static BodyLimbs Of(Body body)
    {
        var directions = new Vector3[DancePose.LimbCount];
        var trust = new double[DancePose.LimbCount];
        for (int i = 0; i < Ends.Length; i++)
        {
            var (from, to) = Ends[i];
            var d = body[to] - body[from];
            d.Z *= DepthWeight;
            int worst = Math.Min((int)body.TrackingOf(from), (int)body.TrackingOf(to));
            if (d.LengthSquared() < 1e-6f || !float.IsFinite(d.LengthSquared())) continue;
            directions[i] = Vector3.Normalize(d);
            trust[i] = worst / 2.0;
        }
        return new BodyLimbs(directions, trust);
    }

    /// <summary>Degrees between the person's limb and the pose's.</summary>
    public double AngleTo(DancePose pose, Limb limb)
    {
        var d = pose.Direction(limb);
        return Math.Acos(Math.Clamp(Vector3.Dot(this[limb], new Vector3(d, 0)), -1f, 1f)) * 180 / Math.PI;
    }

    public double AngleTo(BodyLimbs other, Limb limb) => Math.Acos(Math.Clamp(Vector3.Dot(this[limb], other[limb]), -1f, 1f)) * 180 / Math.PI;
}
