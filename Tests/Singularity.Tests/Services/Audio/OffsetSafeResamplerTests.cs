using System;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Singularity.Services.Audio;
using Xunit;

namespace Singularity.Tests.Services.Audio;

/// <summary>
/// NAudio's resampler damages the sound when it is read into the middle of a buffer, which is what
/// mixing does. The singer's vocal stem goes through it when its sample rate differs.
/// </summary>
public sealed class OffsetSafeResamplerTests
{
    /// <summary>A 440 Hz tone in both channels.</summary>
    private sealed class Tone : ISampleProvider
    {
        private long _frame;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i += 2, _frame++)
                buffer[offset + i] = buffer[offset + i + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * _frame / 44100));
            return count;
        }
    }

    [Fact]
    public void Wrapper_ReadAtOffsetsInsideOneBuffer_MatchesAPlainSequentialRead()
    {
        var safe = OffsetSafeResampler.Create(new Tone(), 48000);
        var output = new float[48000];
        for (int pos = 0; pos < output.Length; pos += 960)
        {
            safe.Read(output, pos, 512);
            safe.Read(output, pos + 512, 448); // the read NAudio's resampler gets wrong
        }

        // A clean tone obeys x[n-1] + x[n+1] = 2 cos(w) x[n]; clicks and swapped blocks break that.
        double k = 2 * Math.Cos(2 * Math.PI * 440 / 48000), worst = 0;
        for (int i = 4800; i < output.Length - 2; i += 2)
            worst = Math.Max(worst, Math.Abs(output[i - 2] + output[i + 2] - k * output[i]));
        Assert.True(worst < 0.002, $"the resampled tone has a click of {worst}");
    }
}
