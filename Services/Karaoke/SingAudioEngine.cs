using System;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Singularity.Karaoke.Audio;
using Singularity.Services.Audio;

namespace Singularity.Services.Karaoke;

/// <summary>
/// Plays one song for the sing screen and is its master clock. <see cref="PositionMs"/> comes from
/// the output device's own audio clock (WASAPI's IAudioClock via <see cref="IWavePosition"/>): the
/// samples the speakers have actually played, not the ones decoded or queued. Notes, lyrics and mic
/// readings are all placed on this clock, so UI frame timing never moves anything.
/// Separate from the library player on purpose: no queue, crossfade or normalisation in the way.
/// </summary>
public sealed class SingAudioEngine : IDisposable
{
    private readonly ILogger<SingAudioEngine> _logger;
    private WasapiOut? _output;
    private AudioFileReader? _reader;
    private double _baseMs; // song position where the device clock last restarted from zero
    private AudioFileReader? _vocalsReader;
    private VolumeSampleProvider? _vocals;
    private float _vocalsVolume;
    private MicMonitor? _monitor;
    private float _micVolume;

    public SingAudioEngine(ILogger<SingAudioEngine> logger) => _logger = logger;

    public bool IsLoaded => _output is not null;
    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;
    public double DurationMs => _reader?.TotalTime.TotalMilliseconds ?? 0;

    /// <summary>Raised when playback reaches the end of the file (on an NAudio thread).</summary>
    public event Action? Ended;

    /// <summary>Song position the listener is hearing now, in ms.</summary>
    public double PositionMs
    {
        get
        {
            var output = _output;
            if (output is null) return 0;
            var position = (IWavePosition)output;
            double played = position.GetPosition() * 1000.0 / position.OutputWaveFormat.AverageBytesPerSecond;
            return _baseMs + played;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> on the default output device, ready to play from <paramref name="startMs"/>.
    /// With <paramref name="stems"/> it plays the instrumental and the vocals instead, mixed live, so the
    /// original vocals can be turned down (<see cref="VocalsVolume"/>) without touching the timing.
    /// </summary>
    public void Load(string path, double startMs = 0, (string Vocals, string Instrumental)? stems = null)
    {
        Stop();
        _vocals = null;
        _vocalsReader = null;
        _reader = PlayableAudio.Open(stems?.Instrumental ?? path, out var playable);
        _reader.CurrentTime = TimeSpan.FromMilliseconds(Math.Max(0, startMs));
        _baseMs = _reader.CurrentTime.TotalMilliseconds;

        ISampleProvider source = _reader;
        if (stems is { } st)
        {
            _vocalsReader = PlayableAudio.Open(st.Vocals, out _);
            _vocalsReader.CurrentTime = _reader.CurrentTime;
            ISampleProvider vocals = _vocalsReader;
            // Both stems come from the same separation, but be safe: match the instrumental's format.
            if (vocals.WaveFormat.Channels != source.WaveFormat.Channels)
                vocals = vocals.WaveFormat.Channels == 1 ? new MonoToStereoSampleProvider(vocals) : new StereoToMonoSampleProvider(vocals);
            if (vocals.WaveFormat.SampleRate != source.WaveFormat.SampleRate)
                vocals = Singularity.Services.Audio.OffsetSafeResampler.Create(vocals, source.WaveFormat.SampleRate);
            _vocals = new VolumeSampleProvider(vocals) { Volume = _vocalsVolume };
            var mixer = new MixingSampleProvider(new[] { source, _vocals }) { ReadFully = false };
            source = mixer;
        }

        // The singers' microphones, over the song (MicVolume); wrapped around the song so its end still ends playback.
        _monitor = new MicMonitor(source.WaveFormat.SampleRate) { Volume = _micVolume };
        source = new MonitoredSampleProvider(source, _monitor);

        // Shared mode, 50 ms buffer: low enough that pause/seek feel immediate, safe on any device.
        _output = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: 50);
        _output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) _logger.LogWarning(e.Exception, "Sing playback stopped with an error");
            else if (_reader is { } r && r.Position >= r.Length) Ended?.Invoke();
        };
        _output.Init(source);
        _logger.LogInformation("Sing audio loaded: {File} ({Seconds:0.0}s){Stems}", playable, DurationMs / 1000,
            stems is null ? "" : " with separated vocals");
    }

    /// <summary>True when the song plays as instrumental + vocals stems, so the vocals can be turned down.</summary>
    public bool HasStems => _vocals is not null;

    /// <summary>Original vocals volume, 0 (real karaoke) to 1; only effective with stems.</summary>
    public float VocalsVolume
    {
        get => _vocalsVolume;
        set
        {
            _vocalsVolume = Math.Clamp(value, 0f, 1f);
            if (_vocals is { } v) v.Volume = _vocalsVolume;
        }
    }

    /// <summary>How loud the microphones play over the song (see <see cref="MicMonitor.VolumeOf"/>); 0 = not at all.</summary>
    public float MicVolume
    {
        get => _micVolume;
        set
        {
            _micVolume = Math.Max(0f, value);
            if (_monitor is { } m)
            {
                m.Volume = _micVolume;
                if (_micVolume == 0) m.Clear();
            }
        }
    }

    /// <summary>A block of a singer's microphone to play over the song (capture thread).</summary>
    public void MonitorMic(int player, ReadOnlySpan<float> mono, int sampleRate) => _monitor?.Push(player, mono, sampleRate);

    public void Play()
    {
        _monitor?.Clear(); // nothing sung during a pause comes out late
        _output?.Play();
    }

    public void Pause() => _output?.Pause();

    public void Stop()
    {
        var output = _output;
        _output = null;
        output?.Stop();
        output?.Dispose();
        _reader?.Dispose();
        _reader = null;
        _vocalsReader?.Dispose();
        _vocalsReader = null;
        _vocals = null;
        _monitor = null;
        _baseMs = 0;
    }

    public void Dispose() => Stop();

    /// <summary>The song, with the microphones mixed in; it ends when the song does.</summary>
    private sealed class MonitoredSampleProvider(ISampleProvider song, MicMonitor monitor) : ISampleProvider
    {
        public WaveFormat WaveFormat => song.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            int read = song.Read(buffer, offset, count);
            monitor.MixInto(buffer.AsSpan(offset, read), WaveFormat.Channels);
            return read;
        }
    }
}
