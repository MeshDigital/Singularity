using System.Numerics;

namespace Singularity.Karaoke.Dance;

/// <summary>What someone in front of the sensor is doing.</summary>
public enum PersonRole { None, Dancer, Singer }

/// <summary>Someone in view, for showing whom the sensor sees.</summary>
/// <param name="Lead">The singer a dancer earns points for.</param>
public sealed record SeenPerson(Body Body, PersonRole Role, int? Lead);

/// <summary>
/// Picks out the singers among the people in view, so that they are never taken for dancers: a singer holds one hand
/// still near the mouth, with the microphone in it. The outermost people are believed sooner, as singers usually stand at
/// the sides. Once a singer, always a singer: lowering the microphone or dancing along changes nothing. A wrong guess is
/// put right by hand (<see cref="Set"/>), or by a "singer" who keeps both hands up (<see cref="DancerLineup"/>).
/// Not thread-safe; the caller locks.
/// </summary>
public sealed class SingerSpotter
{
    /// <summary>How long a microphone must be held, in all, by someone at either side, in the middle, and by a dancer.</summary>
    public const double SideMs = 1500, MiddleMs = 2500, DancerMs = 4000;

    /// <summary>How long a singer who is out of sight is remembered, and how close to their spot they must come back.</summary>
    public const double KeepMs = 15_000;
    private const float ReturnMetres = 0.6f;

    /// <summary>From the mouth to the hand round a microphone, at most; and how far that hand may drift from where it was.</summary>
    private const float MicMetres = 0.24f, SteadyMetres = 0.10f;

    private sealed class Person
    {
        public double HeldMs, LastMs;
        public Vector3? Grip;
        public bool IsSinger;
        public bool? ByHand;
        public Vector3 Position;
    }

    private readonly Dictionary<ulong, Person> _people = new();

    public bool IsSinger(ulong id) => _people.TryGetValue(id, out var p) && (p.ByHand ?? p.IsSinger);

    /// <summary>Someone was made a singer by hand, which only <see cref="Set"/> changes.</summary>
    public bool IsSetSinger(ulong id) => _people.TryGetValue(id, out var p) && p.ByHand == true;

    /// <summary>Says by hand whether someone is a singer; the guess no longer counts for them.</summary>
    public void Set(ulong id, bool singer)
    {
        if (_people.TryGetValue(id, out var p)) p.ByHand = singer;
    }

    /// <summary>They turn out to be a dancer after all: start watching them afresh.</summary>
    internal void Release(ulong id)
    {
        if (_people.TryGetValue(id, out var p)) (p.IsSinger, p.HeldMs, p.Grip) = (false, 0, null);
    }

    /// <summary>Looks at everyone in view at a moment of a steady clock.</summary>
    /// <param name="isDancer">Who has a dancer's place: they need to hold a microphone for longer to lose it.</param>
    public void Update(IReadOnlyList<Body> bodies, double nowMs, Func<ulong, bool>? isDancer = null)
    {
        foreach (var body in bodies.Where(b => !_people.ContainsKey(b.Id)))
        {
            // The sensor gives someone it lost a new number; singers stay about where they are.
            var back = _people.Where(p => bodies.All(b => b.Id != p.Key) && Vector3.Distance(p.Value.Position, body.Position) < ReturnMetres)
                .OrderBy(p => Vector3.Distance(p.Value.Position, body.Position)).Select(p => (ulong?)p.Key).FirstOrDefault();
            if (back is { } old && _people.Remove(old, out var known)) _people[body.Id] = known;
            else _people[body.Id] = new Person { LastMs = nowMs };
        }

        float left = bodies.Count > 0 ? bodies.Min(b => b.Position.X) : 0, right = bodies.Count > 0 ? bodies.Max(b => b.Position.X) : 0;
        foreach (var body in bodies)
        {
            var p = _people[body.Id];
            double passed = Math.Clamp(nowMs - p.LastMs, 0, 100); // after a gap, only what was seen counts
            (p.LastMs, p.Position) = (nowMs, body.Position);
            if (p.IsSinger) continue;
            // A hand that only passes by fades again as fast; a short look away or a lost hand doesn't start all over.
            p.HeldMs = HoldsMicrophone(body, p) ? p.HeldMs + passed : Math.Max(0, p.HeldMs - passed);
            bool atSide = bodies.Count > 1 && (body.Position.X == left || body.Position.X == right);
            p.IsSinger = p.HeldMs >= (isDancer?.Invoke(body.Id) == true ? DancerMs : atSide ? SideMs : MiddleMs);
        }
        foreach (var gone in _people.Where(p => nowMs - p.Value.LastMs > KeepMs).Select(p => p.Key).ToList()) _people.Remove(gone);
    }

    /// <summary>A hand near the mouth that stays where it is, seen from the head (which may move along with the music).</summary>
    private static bool HoldsMicrophone(Body body, Person p)
    {
        if (body.TrackingOf(BodyJoint.Head) != JointTracking.None)
        {
            // The head joint is the middle of the head; the hand is under the mouth and a little in front of it.
            var head = body[BodyJoint.Head];
            var mouth = head + new Vector3(0, -0.10f, -0.10f);
            foreach (var hand in new[] { BodyJoint.HandRight, BodyJoint.HandLeft }.Where(h => body.TrackingOf(h) != JointTracking.None)
                         .OrderBy(h => Vector3.Distance(body[h], mouth)))
            {
                var at = body[hand] - head;
                if (Vector3.Distance(body[hand], mouth) > MicMetres || at.Y > 0.05f) continue;
                if (p.Grip is { } grip && Vector3.Distance(grip, at) < SteadyMetres) return true;
                p.Grip = at; // just raised, or moved: from here on it must stay
                return false;
            }
        }
        p.Grip = null;
        return false;
    }
}
