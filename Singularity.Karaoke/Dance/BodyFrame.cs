using System.Numerics;

namespace Singularity.Karaoke.Dance;

/// <summary>The joints dancing uses. The numbers are the Kinect V2's joint numbers.</summary>
public enum BodyJoint
{
    SpineBase = 0, SpineMid = 1, Neck = 2, Head = 3,
    ShoulderLeft = 4, ElbowLeft = 5, WristLeft = 6, HandLeft = 7,
    ShoulderRight = 8, ElbowRight = 9, WristRight = 10, HandRight = 11,
    HipLeft = 12, KneeLeft = 13, AnkleLeft = 14, FootLeft = 15,
    HipRight = 16, KneeRight = 17, AnkleRight = 18, FootRight = 19,
    SpineShoulder = 20,
}

/// <summary>How sure the sensor is of a joint: not seen, guessed (hidden behind something), or seen.</summary>
public enum JointTracking { None = 0, Inferred = 1, Tracked = 2 }

/// <summary>
/// One person as the sensor sees them. Positions are in metres from the sensor: X towards the person's own right
/// (they face the sensor), so also to the right on a screen that works as a mirror; Y up; Z away from the sensor.
/// </summary>
public sealed class Body
{
    public const int JointCount = 25;

    public Body(ulong id, Vector3[] joints, JointTracking[] tracking)
    {
        if (joints.Length != JointCount || tracking.Length != JointCount) throw new ArgumentException("A body has 25 joints.");
        (Id, Joints, Tracking) = (id, joints, tracking);
    }

    /// <summary>Stays the same for as long as the sensor keeps seeing the person.</summary>
    public ulong Id { get; }
    public Vector3[] Joints { get; }
    public JointTracking[] Tracking { get; }

    public Vector3 this[BodyJoint joint] => Joints[(int)joint];
    public JointTracking TrackingOf(BodyJoint joint) => Tracking[(int)joint];

    /// <summary>Where the person stands (the middle of the body, the joint the sensor loses last).</summary>
    public Vector3 Position => this[BodyJoint.SpineMid];

    /// <summary>Both hands clearly above the head: how a dancer joins.</summary>
    public bool HandsUp
    {
        get
        {
            if (TrackingOf(BodyJoint.Head) == JointTracking.None || TrackingOf(BodyJoint.HandLeft) != JointTracking.Tracked
                || TrackingOf(BodyJoint.HandRight) != JointTracking.Tracked) return false;
            float over = this[BodyJoint.Head].Y + 0.10f;
            return this[BodyJoint.HandLeft].Y > over && this[BodyJoint.HandRight].Y > over;
        }
    }
}

/// <summary>What a body sensor is doing, for the dancer menu and the stage.</summary>
public enum BodySourceState { Off, NotInstalled, NoSensor, Starting, Watching, Failed }

/// <summary>A sensor that sees people: the Kinect V2, or the demo dancers. Delivers joints only, never pictures.</summary>
public interface IBodySource : IDisposable
{
    BodySourceState State { get; }

    /// <summary>Raised about 30 times a second while watching, on the source's own thread, with everyone in view.</summary>
    event Action<IReadOnlyList<Body>>? BodiesSeen;

    void Start();
    void Stop();
}
