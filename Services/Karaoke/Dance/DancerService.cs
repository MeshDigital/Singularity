using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Configuration;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Dance;
using Singularity.Services.Audio;

namespace Singularity.Services.Karaoke.Dance;

/// <summary>What the dance panel shows: the dance, or why there is none yet.</summary>
/// <param name="Dance">Null while the moves are being made (a second or so at the start of a song).</param>
public sealed record DanceFrame(DanceView? Dance, BodySourceState Sensor, int PeopleSeen);

/// <summary>
/// Background dancers for the sing screen: the settings, the sensor, and the dance of the song being sung. Self-contained:
/// the sing screen calls <see cref="Begin"/> and <see cref="End"/> and asks for a frame and each singer's bonus. The
/// sensor is only on while dancers are switched on and a song plays (or the dancer menu is open), and stays on for a
/// moment after a song, so that the dancers keep their places for the next one and it needn't wake up again.
/// </summary>
public sealed class DancerService : IDisposable
{
    /// <summary>How long the sensor stays on after a song, and after the menu closes (a song may be about to start).</summary>
    private const int LingerMs = 90_000, MenuLingerMs = 10_000;

    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger<DancerService> _logger;
    private readonly object _sync = new();
    private readonly Timer _linger;

    private IBodySource? _source;
    private DancerLineup? _lineup;
    private (string Leads, int PerSinger) _lineupFor;
    private DanceSession? _session;
    private (UltraStarSong Song, DanceRoutine Routine)? _routine;
    private Func<double> _clock = () => 0;
    private Func<bool> _paused = () => true;
    private UltraStarSong? _song;
    private bool _menuOpen;
    private int _peopleSeen;

    public DancerService(AppConfig config, ConfigManager configManager, ILoggerFactory loggers)
    {
        (_config, _configManager, _loggers) = (config, configManager, loggers);
        _logger = loggers.CreateLogger<DancerService>();
        _linger = new Timer(_ => { lock (_sync) StopIfIdle(); });
    }

    // ── Settings ───────────────────────────────────────────────────────────

    /// <summary>Dancers per singer as chosen, 0 (off) to 3; saved.</summary>
    public int PerSinger
    {
        get => RuntimeOptions.DemoDancers ?? Math.Clamp(_config.KaraokeDancers, 0, DancerLineup.MaxPerSinger);
        set
        {
            if (value == _config.KaraokeDancers) return;
            _config.KaraokeDancers = Math.Clamp(value, 0, DancerLineup.MaxPerSinger);
            _ = _configManager.SaveAsync(_config);
        }
    }

    /// <summary>The singers stand where the sensor doesn't see them, which leaves more of its six places for dancers; saved.</summary>
    public bool SingersOutOfView
    {
        get => _config.KaraokeSingersOutOfView;
        set
        {
            if (value == _config.KaraokeSingersOutOfView) return;
            _config.KaraokeSingersOutOfView = value;
            _ = _configManager.SaveAsync(_config);
        }
    }

    public int Singers => MicAssignment.FromConfig(_config).Count;

    /// <summary>The most dancers each singer can have with the singers set up now.</summary>
    public int Limit => DancerLineup.Limit(Singers, !SingersOutOfView);

    // ── Sensor ─────────────────────────────────────────────────────────────

    public BodySourceState Sensor => _source?.State ?? BodySourceState.Off;

    /// <summary>How many people the sensor follows now, singers included.</summary>
    public int PeopleSeen => Sensor == BodySourceState.Watching ? _peopleSeen : 0;

    /// <summary>The dancer menu is open: watch, to show whether the sensor works and whom it sees.</summary>
    public void SetMenuOpen(bool open)
    {
        lock (_sync)
        {
            _menuOpen = open;
            if (open && PerSinger > 0) StartSensor();
            else if (PerSinger == 0) StopSensor();
            else if (_song is null) _linger.Change(MenuLingerMs, Timeout.Infinite);
        }
    }

    /// <summary>Turns the sensor off and forgets who danced, unless a song is on.</summary>
    private void StopSensor()
    {
        if (_song is not null) return;
        _source?.Stop();
        _lineup = null;
        _peopleSeen = 0;
    }

    private void StartSensor()
    {
        _linger.Change(Timeout.Infinite, Timeout.Infinite);
        if (_source is null)
        {
            _source = RuntimeOptions.DemoDancers is { } each
                ? new DemoBodySource(each * Singers, DemoPose)
                : new KinectBodySource(_loggers.CreateLogger<KinectBodySource>());
            _source.BodiesSeen += OnBodies;
        }
        if (_source.State is BodySourceState.NotInstalled or BodySourceState.Failed) _source.Stop(); // try again
        _source.Start();
    }

    private void StopIfIdle()
    {
        if (!_menuOpen) StopSensor();
    }

    private void OnBodies(IReadOnlyList<Body> bodies)
    {
        lock (_sync)
        {
            _peopleSeen = bodies.Count;
            if (_song is null) return;
            _lineup?.Update(bodies, Environment.TickCount64);
            if (!_paused()) _session?.Add(bodies, _clock());
        }
    }

    private DancePose? DemoPose(double inMs) => _routine is { } r && r.Song == _song ? r.Routine.At(_clock() + inMs) : null;

    // ── A song ─────────────────────────────────────────────────────────────

    /// <summary>Starts dancing to a song, when dancers are switched on. Returns whether there will be dancing.</summary>
    /// <param name="leads">The singers, by player number.</param>
    /// <param name="audioPath">What to find the beats in: the instrumental, or the whole song.</param>
    /// <param name="startMs">Where the song starts playing; poses count from two seconds later.</param>
    /// <param name="endMs">Where the last pose can be.</param>
    public bool Begin(UltraStarSong song, IReadOnlyList<int> leads, string audioPath, double startMs, double endMs, Func<double> clock, Func<bool> paused)
    {
        int perSinger = Math.Min(PerSinger, Limit);
        if (perSinger <= 0) return false;
        lock (_sync)
        {
            (_song, _clock, _paused, _session) = (song, clock, paused, null);
            var wanted = (string.Join(",", leads), perSinger);
            if (_lineup is null || _lineupFor != wanted) (_lineup, _lineupFor) = (new DancerLineup(leads, perSinger), wanted);
            StartSensor();
            if (_routine is { } known && ReferenceEquals(known.Song, song))
            {
                _session = new DanceSession(known.Routine, _lineup, startMs + 2000, endMs);
                return true;
            }
        }
        _ = Task.Run(() =>
        {
            var routine = MakeRoutine(song, audioPath, endMs);
            lock (_sync)
            {
                if (!ReferenceEquals(_song, song) || _lineup is null) return;
                _routine = (song, routine);
                _session = new DanceSession(routine, _lineup, Math.Max(startMs, _clock()) + 2000, endMs);
            }
        });
        return true;
    }

    private DanceRoutine MakeRoutine(UltraStarSong song, string audioPath, double endMs)
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            PlayableAudio.Open(audioPath, out var playable).Dispose();
            var (mono, rate) = ViewModels.Karaoke.SingViewModel.ReadMono(playable);
            var beats = BeatTracker.Track(mono, rate, song.Bpm);
            if (beats.Length > 1)
            {
                var routine = DanceRoutine.Create(song, beats, ms => Loudness(mono, rate, ms));
                _logger.LogInformation("Dance: {Poses} poses on {Beats} beats ({Bpm:0} a minute), made in {Ms} ms",
                    routine.Hits.Count, beats.Length, 60_000 * (beats.Length - 1) / (beats[^1] - beats[0]), watch.ElapsedMilliseconds);
                return routine;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Dance: couldn't find the beats in {Audio}; using the chart's tempo", audioPath);
        }
        return DanceRoutine.Create(song, BeatTracker.FromChart(song.Bpm, song.GapMs, endMs));
    }

    /// <summary>The level of the two seconds around a moment.</summary>
    private static double Loudness(float[] mono, int rate, double ms)
    {
        int from = Math.Clamp((int)((ms - 1000) * rate / 1000), 0, mono.Length), to = Math.Clamp(from + 2 * rate, 0, mono.Length);
        double sum = 0;
        for (int i = from; i < to; i++) sum += mono[i] * mono[i];
        return to > from ? Math.Sqrt(sum / (to - from)) : 0;
    }

    /// <summary>The points a singer's dancers have earned them in this song.</summary>
    public int BonusOf(int lead)
    {
        lock (_sync) return _session?.BonusOf(lead) ?? 0;
    }

    /// <summary>What to draw at a moment of the song; also judges poses when the sensor has stopped sending.</summary>
    public DanceFrame? Frame(double songMs)
    {
        lock (_sync)
        {
            if (_song is null) return null;
            if (!_paused()) _session?.Advance(songMs);
            return new DanceFrame(_session?.View(songMs), Sensor, PeopleSeen);
        }
    }

    /// <summary>The song is over or was left.</summary>
    public void End()
    {
        lock (_sync)
        {
            if (_song is null) return;
            (_song, _session) = (null, null);
            if (!_menuOpen) _linger.Change(LingerMs, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        _linger.Dispose();
        lock (_sync) _source?.Dispose();
    }
}
