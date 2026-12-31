namespace Singularity.Karaoke.Audio;

/// <summary>How loud the singers' microphones play through the speakers, over the song.</summary>
public enum MicMonitorLevel
{
    Off,
    Low,
    Mid,
    Loud,
}

/// <summary>
/// Plays the singers' microphones over the song: each singer's samples (pushed from the capture thread, at the
/// device's rate) are resampled to the song's output rate and queued, and the output mixes them in as it plays.
/// The queue is kept short, so the voice stays close to the singer (and drift between the two sound cards
/// never builds up): past <see cref="MaxQueuedMs"/>, the oldest samples are dropped down to <see cref="TargetQueuedMs"/>.
/// Thread-safe: pushed from capture threads, mixed on the audio thread.
/// </summary>
public sealed class MicMonitor
{
    public const double MaxQueuedMs = 100;
    public const double TargetQueuedMs = 30;

    private readonly object _lock = new();
    private readonly Dictionary<int, Source> _sources = new();
    private readonly int _outputRate;

    public MicMonitor(int outputRate) => _outputRate = outputRate;

    /// <summary>Gain on the microphones: 0 is off; above 1 for quiet mics (the mix is clipped to -1..1).</summary>
    public float Volume { get; set; }

    public static float VolumeOf(MicMonitorLevel level) => level switch
    {
        MicMonitorLevel.Low => 0.5f,
        MicMonitorLevel.Mid => 1.0f,
        MicMonitorLevel.Loud => 2.0f,
        _ => 0f,
    };

    /// <summary>Queues a block of one singer's microphone (<paramref name="source"/> tells singers apart).</summary>
    public void Push(int source, ReadOnlySpan<float> mono, int sampleRate)
    {
        if (Volume <= 0 || mono.Length == 0 || sampleRate <= 0) return;
        lock (_lock)
        {
            if (!_sources.TryGetValue(source, out var s)) _sources[source] = s = new Source(_outputRate);
            s.Push(mono, (double)sampleRate / _outputRate);
            int max = (int)(MaxQueuedMs * _outputRate / 1000);
            if (s.Count > max) s.Drop(s.Count - (int)(TargetQueuedMs * _outputRate / 1000));
        }
    }

    /// <summary>Adds the queued microphones to <paramref name="interleaved"/> (song samples, <paramref name="channels"/> per frame).</summary>
    public void MixInto(Span<float> interleaved, int channels)
    {
        float volume = Volume;
        if (volume <= 0 || channels <= 0) return;
        lock (_lock)
        {
            if (_sources.Count == 0) return;
            int frames = interleaved.Length / channels;
            for (int f = 0; f < frames; f++)
            {
                float mic = 0;
                foreach (var s in _sources.Values)
                    if (s.Count > 0) mic += s.Take();
                if (mic == 0) continue;
                mic *= volume;
                for (int c = 0; c < channels; c++)
                {
                    ref float x = ref interleaved[f * channels + c];
                    x = Math.Clamp(x + mic, -1f, 1f);
                }
            }
        }
    }

    /// <summary>Forgets everything queued (a new song, a pause).</summary>
    public void Clear()
    {
        lock (_lock) _sources.Clear();
    }

    /// <summary>One singer's queue: a ring of output-rate samples, and the linear resampler's state.</summary>
    private sealed class Source(int capacity)
    {
        private readonly float[] _ring = new float[Math.Max(1024, capacity)];
        private int _head, _count;
        private double _phase = -1; // the next output sample's position in the next input block; -1 = the last sample of the previous one
        private float _last;

        public int Count => _count;

        public void Push(ReadOnlySpan<float> input, double step)
        {
            double pos = _phase;
            while (pos < input.Length - 1)
            {
                int i = (int)Math.Floor(pos);
                float frac = (float)(pos - i);
                float a = i < 0 ? _last : input[i];
                float b = input[i + 1];
                Add(a + (b - a) * frac);
                pos += step;
            }
            _phase = pos - input.Length;
            _last = input[^1];
        }

        private void Add(float sample)
        {
            if (_count == _ring.Length) Drop(1);
            _ring[(_head + _count) % _ring.Length] = sample;
            _count++;
        }

        public float Take()
        {
            float sample = _ring[_head];
            _head = (_head + 1) % _ring.Length;
            _count--;
            return sample;
        }

        public void Drop(int n)
        {
            n = Math.Min(n, _count);
            _head = (_head + n) % _ring.Length;
            _count -= n;
        }
    }
}
