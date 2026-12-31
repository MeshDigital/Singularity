using Singularity.Karaoke.Audio;
using Xunit;

namespace Singularity.Tests.Karaoke;

public class MicMonitorTests
{
    [Fact]
    public void OffMixesNothing()
    {
        var monitor = new MicMonitor(48_000) { Volume = 0 };
        monitor.Push(1, Enumerable.Repeat(0.5f, 480).ToArray(), 48_000);
        var song = new float[960];
        monitor.MixInto(song, 2);
        Assert.All(song, x => Assert.Equal(0f, x));
    }

    [Fact]
    public void TheMicIsAddedToEveryChannelAtTheVolume()
    {
        var monitor = new MicMonitor(48_000) { Volume = 0.5f };
        monitor.Push(1, Enumerable.Repeat(0.4f, 480).ToArray(), 48_000);
        var song = Enumerable.Repeat(0.1f, 200).ToArray(); // 100 stereo frames
        monitor.MixInto(song, 2);
        // The first sample blends from silence (the resampler starts from the previous block's last sample).
        Assert.All(song.Skip(2), x => Assert.Equal(0.3f, x, 4));
    }

    [Fact]
    public void TwoSingersAreSummedAndClipped()
    {
        var monitor = new MicMonitor(48_000) { Volume = 2f };
        monitor.Push(1, Enumerable.Repeat(0.3f, 480).ToArray(), 48_000);
        monitor.Push(2, Enumerable.Repeat(0.3f, 480).ToArray(), 48_000);
        var song = new float[100];
        monitor.MixInto(song, 1);
        Assert.Equal(1f, song[50]);
    }

    [Fact]
    public void ResamplesToTheOutputRate()
    {
        var monitor = new MicMonitor(48_000) { Volume = 1f };
        // 10 ms at 24 kHz is 10 ms at 48 kHz: about 480 samples, then nothing.
        monitor.Push(1, Enumerable.Repeat(0.25f, 240).ToArray(), 24_000);
        var song = new float[600];
        monitor.MixInto(song, 1);
        int heard = song.Count(x => x != 0);
        Assert.InRange(heard, 470, 480);
    }

    [Fact]
    public void TheQueueStaysShort()
    {
        var monitor = new MicMonitor(48_000) { Volume = 1f };
        // A second of microphone that nobody played (the song was paused, or the sound cards drift apart).
        for (int i = 0; i < 50; i++) monitor.Push(1, Enumerable.Repeat(0.25f, 960).ToArray(), 48_000);
        var song = new float[48_000];
        monitor.MixInto(song, 1);
        int heard = song.Count(x => x != 0);
        Assert.True(heard <= MicMonitor.MaxQueuedMs * 48, $"{heard} samples queued");
    }
}
