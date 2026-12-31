using System.Numerics;

namespace Singularity.Karaoke.Dance;

/// <summary>
/// Pretend dancers, to try the feature without a sensor or people: they raise their hands to join, then dance the routine,
/// the first well, the second a little late, the third roughly. Also used by the tests.
/// </summary>
public sealed class DemoBodySource : IBodySource
{
    private readonly int _count;
    private readonly Func<double, DancePose?> _poseIn;
    private readonly Random _random = new(1);
    private Timer? _timer;
    private long _started;

    /// <param name="poseIn">The routine's pose this many ms from now (negative: ago); null while there is none.</param>
    public DemoBodySource(int count, Func<double, DancePose?> poseIn) => (_count, _poseIn) = (count, poseIn);

    public BodySourceState State => _timer is null ? BodySourceState.Off : BodySourceState.Watching;
    public event Action<IReadOnlyList<Body>>? BodiesSeen;

    public void Start()
    {
        if (_timer is not null) return;
        _started = Environment.TickCount64;
        _timer = new Timer(_ =>
        {
            bool joining = Environment.TickCount64 - _started < 1500;
            var bodies = new List<Body>();
            lock (_random)
                for (int i = 0; i < _count; i++)
                {
                    double late = -DanceSession.SensorDelayMs - (i % 3) switch { 1 => 170, _ => 0 };
                    var pose = joining ? new DancePose(170, 175, 170, 175) : _poseIn(late) ?? DancePose.Rest;
                    bodies.Add(BodyIn(pose, (ulong)i + 1, _count == 1 ? 0 : -1.2f + 2.4f * i / (_count - 1), 2.6f, _random, i % 3 == 2 ? 30 : 6));
                }
            BodiesSeen?.Invoke(bodies);
        }, null, 0, 33);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose() => Stop();

    /// <summary>A person of 1.75 m in a pose, each limb off by up to <paramref name="wobble"/> degrees.</summary>
    public static Body BodyIn(DancePose pose, ulong id, float x = 0, float z = 2.5f, Random? random = null, double wobble = 0)
    {
        var joints = new Vector3[Body.JointCount];
        var tracking = new JointTracking[Body.JointCount];
        void Put(BodyJoint joint, Vector3 at) => (joints[(int)joint], tracking[(int)joint]) = (at, JointTracking.Tracked);
        Vector3 Along(Limb limb, float length)
        {
            var d = pose.Direction(limb);
            double turn = random is null ? 0 : (random.NextDouble() * 2 - 1) * wobble * Math.PI / 180;
            (double sin, double cos) = Math.SinCos(turn);
            return new Vector3((float)(d.X * cos - d.Y * sin), (float)(d.X * sin + d.Y * cos), 0) * length;
        }
        var hips = new Vector3(x, 0, z);
        var spine = Along(Limb.Torso, 0.5f);
        var neck = hips + spine;
        Put(BodyJoint.SpineBase, hips);
        Put(BodyJoint.SpineMid, hips + spine / 2);
        Put(BodyJoint.SpineShoulder, neck);
        Put(BodyJoint.Neck, neck + new Vector3(0, 0.07f, 0));
        Put(BodyJoint.Head, neck + new Vector3(0, 0.22f, 0));
        foreach (int side in new[] { -1, 1 })
        {
            bool left = side < 0;
            var shoulder = neck + new Vector3(0.18f * side, -0.04f, 0);
            var elbow = shoulder + Along(left ? Limb.LeftUpperArm : Limb.RightUpperArm, 0.29f);
            var wrist = elbow + Along(left ? Limb.LeftForearm : Limb.RightForearm, 0.26f);
            Put(left ? BodyJoint.ShoulderLeft : BodyJoint.ShoulderRight, shoulder);
            Put(left ? BodyJoint.ElbowLeft : BodyJoint.ElbowRight, elbow);
            Put(left ? BodyJoint.WristLeft : BodyJoint.WristRight, wrist);
            Put(left ? BodyJoint.HandLeft : BodyJoint.HandRight, wrist + (wrist - elbow) * 0.3f);
            var hip = hips + new Vector3(0.09f * side, 0, 0);
            var knee = hip + Along(left ? Limb.LeftThigh : Limb.RightThigh, 0.42f);
            var ankle = knee + Along(left ? Limb.LeftShin : Limb.RightShin, 0.42f);
            Put(left ? BodyJoint.HipLeft : BodyJoint.HipRight, hip);
            Put(left ? BodyJoint.KneeLeft : BodyJoint.KneeRight, knee);
            Put(left ? BodyJoint.AnkleLeft : BodyJoint.AnkleRight, ankle);
        }
        return new Body(id, joints, tracking);
    }
}
