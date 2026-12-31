namespace Singularity.Karaoke.Dance;

/// <summary>How lively a move is, matched to how full the music is.</summary>
public enum MoveEnergy { Calm, Medium, Lively }

/// <summary>A pose to hit on a count (0-7) of an eight-count move.</summary>
public readonly record struct MoveHit(int Count, DancePose Pose);

/// <summary>An eight-count move: the poses to hit, in between which the coach (and the dancer) moves freely.</summary>
public sealed record DanceMove(string Name, MoveEnergy Energy, IReadOnlyList<MoveHit> Hits)
{
    public const int Counts = 8;

    public DanceMove Mirrored() => this with { Name = Name + " (other side)", Hits = Hits.Select(h => new MoveHit(h.Count, h.Pose.Mirrored)).ToList() };
}

/// <summary>
/// Singularity's own moves, made for one sensor in front of the dancer: poses that read from the front, with the feet
/// staying roughly in place so that several people fit side by side. No move is taken from a dance game.
/// </summary>
public static class DanceMoves
{
    // Legs: thigh and shin, left then right.
    private static DancePose Stand(double lu, double lf, double ru, double rf, double lean = 0) => new(lu, lf, ru, rf, 6, 4, 6, 4, lean);
    private static DancePose Wide(double lu, double lf, double ru, double rf, double lean = 0) => new(lu, lf, ru, rf, 24, 18, 24, 18, lean);
    private static DancePose StepRight(double lu, double lf, double ru, double rf, double lean = 0) => new(lu, lf, ru, rf, 8, 14, 34, 12, lean);
    private static DancePose StepLeft(double lu, double lf, double ru, double rf, double lean = 0) => new(lu, lf, ru, rf, 34, 12, 8, 14, lean);
    private static DancePose Low(double lu, double lf, double ru, double rf, double lean = 0) => new(lu, lf, ru, rf, 48, -4, 48, -4, lean);

    private static DanceMove Move(string name, MoveEnergy energy, params (int Count, DancePose Pose)[] hits) =>
        new(name, energy, hits.Select(h => new MoveHit(h.Count, h.Pose)).ToList());

    public static IReadOnlyList<DanceMove> All { get; } = new[]
    {
        Move("Sway", MoveEnergy.Calm,
            (0, StepRight(40, 70, 85, 100, 8)), (2, StepLeft(85, 100, 40, 70, -8)), (4, StepRight(40, 70, 85, 100, 8)), (6, StepLeft(85, 100, 40, 70, -8))),
        Move("Open wings", MoveEnergy.Calm,
            (0, Stand(15, -50, 15, -50)), (2, Wide(90, 90, 90, 90)), (4, Wide(145, 155, 145, 155)), (6, Stand(15, 10, 15, 10))),
        Move("Reach up", MoveEnergy.Calm,
            (0, StepRight(20, 10, 165, 172, 4)), (2, Stand(20, -45, 20, -45)), (4, StepLeft(165, 172, 20, 10, -4)), (6, Stand(20, -45, 20, -45))),
        Move("Slow wave", MoveEnergy.Calm,
            (0, Stand(150, 125, 150, 185, 8)), (2, Stand(150, 185, 150, 125, -8)), (4, Stand(150, 125, 150, 185, 8)), (6, Stand(150, 185, 150, 125, -8))),

        Move("Point and pull", MoveEnergy.Medium,
            (0, StepRight(45, -60, 95, 95, 4)), (2, Stand(45, -60, 60, -70)), (4, StepRight(45, -60, 140, 140, 6)), (6, Stand(45, -60, 60, -70))),
        Move("Hips and shoulders", MoveEnergy.Medium,
            (0, StepRight(50, -40, 90, 175, 8)), (2, StepLeft(90, 175, 50, -40, -8)), (4, StepRight(50, -40, 90, 175, 8)), (6, StepLeft(90, 175, 50, -40, -8))),
        Move("Windmill", MoveEnergy.Medium,
            (0, Wide(45, 45, 135, 135, 0)), (2, Wide(90, 90, 90, 90, 0)), (4, Wide(135, 135, 45, 45, 0)), (6, Wide(90, 90, 90, 90, 0))),
        Move("Side slide", MoveEnergy.Medium,
            (0, StepRight(90, 90, 90, -80, 0)), (2, Stand(15, 5, 15, 5)), (4, StepLeft(90, -80, 90, 90, 0)), (6, Stand(15, 5, 15, 5))),
        Move("Night out", MoveEnergy.Medium,
            (0, StepRight(50, -45, 140, 140, 6)), (2, StepRight(50, -45, 35, -65, -4)), (4, StepRight(50, -45, 140, 140, 6)), (6, StepRight(50, -45, 35, -65, -4))),

        Move("Raise the roof", MoveEnergy.Lively,
            (0, Low(95, 175, 95, 175)), (1, Wide(155, 175, 155, 175)), (2, Low(95, 175, 95, 175)), (3, Wide(155, 175, 155, 175)),
            (4, Low(95, 175, 95, 175)), (5, Wide(155, 175, 155, 175)), (6, Wide(90, 90, 90, 90))),
        Move("Star jumps", MoveEnergy.Lively,
            (0, Wide(135, 135, 135, 135)), (2, Stand(12, 6, 12, 6)), (4, Wide(135, 135, 135, 135)), (6, Low(50, -60, 50, -60))),
        Move("Punch it", MoveEnergy.Lively,
            (0, StepRight(50, -100, 150, 160, 6)), (2, StepLeft(150, 160, 50, -100, -6)), (4, StepRight(50, -100, 95, 95, 4)), (6, StepLeft(95, 95, 50, -100, -4))),
        Move("Clap above", MoveEnergy.Lively,
            (0, Wide(165, 200, 165, 200)), (2, Wide(90, 90, 90, 90)), (4, Wide(165, 200, 165, 200)), (6, Wide(20, 10, 20, 10))),
        Move("Lightning", MoveEnergy.Lively,
            (0, StepRight(45, 45, 140, 140, 8)), (2, StepLeft(140, 140, 45, 45, -8)), (4, Low(90, 175, 90, 175)), (6, Wide(150, 160, 150, 160))),
    };
}
