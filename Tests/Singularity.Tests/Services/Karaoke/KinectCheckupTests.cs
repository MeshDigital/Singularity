using Singularity.Karaoke.Dance;
using Singularity.Services.Karaoke.Dance;
using Xunit;

namespace Singularity.Tests.Services.Karaoke;

public class KinectCheckupTests
{
    private static readonly KinectFacts Fine = new(true, "2.2.1811.10000", true, true, 0, "2.0.1410.18000", true, true);

    private static string[] Problems(KinectFacts facts, BodySourceState sensor = BodySourceState.Off, double fps = 0) =>
        KinectCheckup.Evaluate(facts, sensor, fps, 0).Where(c => c.Result == CheckResult.Problem).Select(c => c.Name).ToArray();

    [Fact]
    public void AWorkingKinect_IsAllGood() =>
        Assert.All(KinectCheckup.Evaluate(Fine, BodySourceState.Watching, 30, 2), c => Assert.Equal((CheckResult.Good, null), (c.Result, c.Fix)));

    [Fact]
    public void EachProblem_IsNamed_WithAFix()
    {
        Assert.Equal(new[] { "Kinect software", "Driver" }, Problems(Fine with { RuntimeVersion = null, DriverWorks = false, ServiceRuns = false }));
        Assert.Equal(new[] { "Kinect software" }, Problems(Fine with { ServiceRuns = false }));
        Assert.Equal(new[] { "Connection" }, Problems(Fine with { Connected = false, DriverWorks = false, Usb3 = null }));
        Assert.Equal(new[] { "USB port" }, Problems(Fine with { Usb3 = false }));
        Assert.Equal(new[] { "Driver" }, Problems(Fine with { DriverWorks = false, DriverProblem = 28 }));
        Assert.Equal(new[] { "Seeing people" }, Problems(Fine, BodySourceState.Watching, 8));
        Assert.Equal(new[] { "Seeing people" }, Problems(Fine, BodySourceState.NoSensor));
        Assert.All(KinectCheckup.Evaluate(Fine with { RuntimeVersion = null, Connected = false }, BodySourceState.NotInstalled, 0, 0)
            .Where(c => c.Result == CheckResult.Problem), c => Assert.NotNull(c.Fix));
    }

    [Fact]
    public void AKinectThatKeepsStopping_PointsAtTheMicrophonesEnhancements()
    {
        foreach (var state in new[] { BodySourceState.Watching, BodySourceState.Starting })
        {
            var check = KinectCheckup.Evaluate(Fine, state, 30, 1, dropouts: 2)[^1];
            Assert.Equal((CheckResult.Problem, KinectCheckup.SoundSettings), (check.Result, check.Link));
        }
    }

    [Fact]
    public void ReadingTheHardware_NeverThrows() => Assert.NotNull(KinectHardware.Read());
}
