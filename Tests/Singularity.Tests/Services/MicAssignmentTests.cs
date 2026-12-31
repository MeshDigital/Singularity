using Singularity.Configuration;
using Singularity.Karaoke.Audio;
using Singularity.Services.Karaoke;
using Xunit;

namespace Singularity.Tests.Services;

public class MicAssignmentTests
{
    [Fact]
    public void ThreeSingers_ASingStarAdapterAndAUsbMic()
    {
        var config = new AppConfig
        {
            KaraokeMicDeviceId = "dongle", KaraokeMicChannel = "Left",
            KaraokeMic2Enabled = true, KaraokeMic2DeviceId = "dongle", KaraokeMic2Channel = "Right",
            KaraokeMic3Enabled = true, KaraokeMic3DeviceId = "usb", KaraokeMic3Channel = "Mix",
        };
        var players = MicAssignment.FromConfig(config);
        Assert.Equal(new[]
        {
            new MicAssignment(1, "dongle", MicChannel.Left),
            new MicAssignment(2, "dongle", MicChannel.Right),
            new MicAssignment(3, "usb", MicChannel.Mix),
        }, players);
        Assert.Equal(2, players.GroupBy(p => p.DeviceKey).Count()); // the dongle is opened once for both its mics
    }

    [Fact]
    public void PlayerThreeKeepsTheirNumberWithoutPlayerTwo()
    {
        var config = new AppConfig { KaraokeMic3Enabled = true, KaraokeMic3DeviceId = "usb" };
        Assert.Equal(new[] { 1, 3 }, MicAssignment.FromConfig(config).Select(p => p.Player));
    }
}
