using System.Numerics;

namespace Singularity.Karaoke.Dance;

/// <summary>A dancer's place behind a singer; empty until someone takes it.</summary>
public sealed class DancerSlot(int lead, int index)
{
    /// <summary>The singer (1-3) this dancer earns points for.</summary>
    public int Lead { get; } = lead;
    public int Index { get; } = index;
    public ulong? BodyId { get; internal set; }
    public bool IsTaken => BodyId is not null;
    internal Vector3 LastPosition { get; set; }
    internal double LastSeenMs { get; set; }
}

/// <summary>
/// Who dances for whom. The sensor sees everyone in the room, the singers too, so nobody is a dancer by just standing
/// there: holding both hands above the head for a moment takes a free place. With several singers the floor is divided as
/// it looks on screen, player 1's dancers on the left; when that singer is full, the nearest singer with room. Someone
/// the sensor loses for a moment (behind another dancer) keeps their place; after a few seconds it is free again.
/// Singers (<see cref="SingerSpotter"/>) don't take places: one who had a place loses it, and one who raises both hands
/// only joins after a time no singer keeps them up.
/// </summary>
public sealed class DancerLineup
{
    /// <summary>The most people a Kinect V2 follows at once.</summary>
    public const int SensorLimit = 6;
    public const int MaxPerSinger = 3;

    /// <summary>How long both hands must be up.</summary>
    public const double JoinMs = 800;

    /// <summary>The same for someone taken for a singer, who may well raise both hands in a chorus.</summary>
    public const double SingerJoinMs = 4000;

    /// <summary>How long a lost dancer keeps their place, and how close to it they must reappear.</summary>
    public const double KeepMs = 4000;
    private const float ReturnMetres = 0.7f;

    /// <summary>The part of the floor that is divided, in metres: what the sensor sees at about 2.5 m.</summary>
    private const float FloorWidth = 3f;

    private readonly IReadOnlyList<int> _leads;
    private readonly Dictionary<ulong, double> _handsUpSince = new();

    private readonly SingerSpotter _singers;
    private double? _lastMs;

    /// <param name="leads">The singers by player number, in the order they are on screen.</param>
    /// <param name="singers">Who was already seen to be a singer.</param>
    public DancerLineup(IReadOnlyList<int> leads, int perSinger, SingerSpotter? singers = null)
    {
        _singers = singers ?? new SingerSpotter();
        _leads = leads;
        Slots = leads.SelectMany(l => Enumerable.Range(0, perSinger).Select(i => new DancerSlot(l, i))).ToList();
    }

    public IReadOnlyList<DancerSlot> Slots { get; }

    /// <summary>
    /// The most dancers each singer can have: three, or fewer when more people than the sensor can follow would be in
    /// front of it. Singers standing in its view take up a place too.
    /// </summary>
    public static int Limit(int singers, bool singersInView) =>
        singers <= 0 ? 0 : Math.Min(MaxPerSinger, (SensorLimit - (singersInView ? singers : 0)) / singers);

    /// <summary>Follows everyone in view at a moment of a steady clock (not the song's, which can jump).</summary>
    public void Update(IReadOnlyList<Body> bodies, double nowMs)
    {
        if (_lastMs is { } last && nowMs - last > 500)
        {
            // The sensor itself was away for a moment: nobody left, so that time doesn't count.
            foreach (var slot in Slots) slot.LastSeenMs += nowMs - last;
            _handsUpSince.Clear();
        }
        _lastMs = nowMs;
        _singers.Update(bodies, nowMs, id => Slots.Any(s => s.BodyId == id));
        foreach (var slot in Slots)
        {
            if (slot.BodyId is { } id && _singers.IsSinger(id)) slot.BodyId = null;
            if (bodies.FirstOrDefault(b => b.Id == slot.BodyId) is { } body) Take(slot, body, nowMs);
        }

        foreach (var slot in Slots.Where(s => s.IsTaken && s.LastSeenMs < nowMs))
        {
            // The sensor gives someone it lost a new number: the nearest newcomer to where they were.
            var back = Unassigned(bodies).Where(b => !_singers.IsSinger(b.Id)).Select(b => (Body: b, Distance: Vector3.Distance(b.Position, slot.LastPosition)))
                .Where(c => c.Distance < ReturnMetres).OrderBy(c => c.Distance).Select(c => c.Body).FirstOrDefault();
            if (nowMs - slot.LastSeenMs > KeepMs) slot.BodyId = null;
            else if (back is not null) Take(slot, back, nowMs);
        }

        foreach (var gone in _handsUpSince.Keys.Where(id => bodies.All(b => b.Id != id || !b.HandsUp)).ToList()) _handsUpSince.Remove(gone);
        foreach (var body in Unassigned(bodies).Where(b => b.HandsUp && !_singers.IsSetSinger(b.Id)))
        {
            if (!_handsUpSince.TryGetValue(body.Id, out double since)) _handsUpSince[body.Id] = since = nowMs;
            if (nowMs - since < (_singers.IsSinger(body.Id) ? SingerJoinMs : JoinMs)) continue;
            int zone = Zone(body.Position.X);
            var free = Slots.Where(s => !s.IsTaken).OrderBy(s => Math.Abs(IndexOf(s.Lead) - zone)).ThenBy(s => s.Index).FirstOrDefault();
            if (free is null) continue;
            _singers.Release(body.Id);
            Take(free, body, nowMs);
        }
    }

    private List<Body> Unassigned(IReadOnlyList<Body> bodies) => bodies.Where(b => Slots.All(s => s.BodyId != b.Id)).ToList();

    private int Zone(float x) => Math.Clamp((int)Math.Floor((x + FloorWidth / 2) / FloorWidth * _leads.Count), 0, _leads.Count - 1);

    private int IndexOf(int lead)
    {
        for (int i = 0; i < _leads.Count; i++) if (_leads[i] == lead) return i;
        return 0;
    }

    private static void Take(DancerSlot slot, Body body, double nowMs) => (slot.BodyId, slot.LastPosition, slot.LastSeenMs) = (body.Id, body.Position, nowMs);
}
