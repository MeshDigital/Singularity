using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Configuration;
using Singularity.Services.Karaoke.Dance;
using Xunit;

namespace Singularity.Tests.Services.Karaoke;

public class DancerServiceTests
{
    [Fact]
    public async Task TheDancerSettings_SurviveARestart_AndAreOffAtFirst()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dancers-{Guid.NewGuid():N}.ini");
        try
        {
            var manager = new ConfigManager(path);
            Assert.Equal(0, new AppConfig().KaraokeDancers);
            await manager.SaveAsync(new AppConfig { KaraokeDancers = 2, KaraokeSingersOutOfView = true, KaraokeDancerPlace = "Behind", KaraokeDancerLook = "Neon" });
            var loaded = new ConfigManager(path).Load();
            Assert.Equal(2, loaded.KaraokeDancers);
            Assert.True(loaded.KaraokeSingersOutOfView);
            using var dancers = new DancerService(loaded, manager, NullLoggerFactory.Instance);
            Assert.Equal((DancerPlace.Behind, DancerLook.Neon), (dancers.Place, dancers.Look));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SwitchedOff_NothingStarts()
    {
        using var dancers = new DancerService(new AppConfig(), new ConfigManager(Path.Combine(Path.GetTempPath(), "unused.ini")), NullLoggerFactory.Instance);
        var song = new Singularity.Contracts.UltraStar.UltraStarSong { Title = "T", Artist = "A", Bpm = 120, AudioFile = "a.mp3" };
        Assert.False(dancers.Begin(song, new[] { 1 }, "a.mp3", 0, 1000, () => 0, () => false));
        Assert.Equal(Singularity.Karaoke.Dance.BodySourceState.Off, dancers.Sensor);
        Assert.Null(dancers.Frame(0));
        Assert.Equal(0, dancers.BonusOf(1));
    }

    [Fact]
    public void TheMostDancers_FollowTheSingersSetUp()
    {
        var config = new AppConfig { KaraokeMic2Enabled = true };
        using var dancers = new DancerService(config, new ConfigManager(Path.Combine(Path.GetTempPath(), "unused.ini")), NullLoggerFactory.Instance);
        Assert.Equal(2, dancers.Limit);
        config.KaraokeSingersOutOfView = true;
        Assert.Equal(3, dancers.Limit);
    }
}
