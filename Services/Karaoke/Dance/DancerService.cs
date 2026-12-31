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

/// <summary>Where the dancers on screen are: at either side over the video, large behind the notes, or in a panel of their own.</summary>
public enum DancerPlace { Sides, Behind, Panel }

/// <summary>How the dancers on screen are drawn.</summary>
public enum DancerLook { Costumes, Neon, Shadow }

/// <summary>What the dance panel shows: the dance, or why there is none yet.</summary>
/// <param name="Dance">Null while the moves are being made (a second or so at the start of a song).</param>
public sealed record DanceFrame(DanceView? Dance, BodySourceState Sensor, int PeopleSeen, DancerPlace Place, DancerLook Look, bool Recording = false);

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
    private bool _menuOpen, _setupOpen;
    private int _peopleSeen;
    private readonly SingerSpotter _singers = new();
    private IReadOnlyList<Body> _bodies = Array.Empty<Body>();
    private double _fps;
    private long _fpsSince;
    private int _fpsFrames;
    private DanceRecorder? _recorder;
    private readonly string _recordings;

    /// <param name="recordingsFolder">Where people's own dances are kept; null for the app's data folder.</param>
    public DancerService(AppConfig config, ConfigManager configManager, ILoggerFactory loggers, string? recordingsFolder = null)
    {
        _recordings = recordingsFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Singularity", "dances");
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

    /// <summary>Where the dancers on screen are; saved, and changes a song that is on at once.</summary>
    public DancerPlace Place
    {
        get => Enum.TryParse<DancerPlace>(_config.KaraokeDancerPlace, out var place) ? place : DancerPlace.Sides;
        set
        {
            if (value == Place) return;
            _config.KaraokeDancerPlace = value.ToString();
            _ = _configManager.SaveAsync(_config);
        }
    }

    /// <summary>How the dancers on screen are drawn; saved.</summary>
    public DancerLook Look
    {
        get => Enum.TryParse<DancerLook>(_config.KaraokeDancerLook, out var look) ? look : DancerLook.Costumes;
        set
        {
            if (value == Look) return;
            _config.KaraokeDancerLook = value.ToString();
            _ = _configManager.SaveAsync(_config);
        }
    }

    /// <summary>The next song records the first person to hold both hands up, instead of judging dancers. For one song.</summary>
    public bool RecordNext { get; set; }

    private string RecordingOf(UltraStarSong song)
    {
        string name = string.Concat($"{song.Artist} - {song.Title}".Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        return Path.Combine(_recordings, (name.Length > 120 ? name[..120] : name) + ".dance.json");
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

    /// <summary>The Kinect check is running: watch, also when dancers are switched off.</summary>
    public void SetSetupOpen(bool open)
    {
        lock (_sync)
        {
            _setupOpen = open;
            if (open) StartSensor();
            else if (PerSinger == 0) StopSensor();
            else if (_song is null && !_menuOpen) _linger.Change(MenuLingerMs, Timeout.Infinite);
        }
    }

    /// <summary>Body frames a second, over the last second; 0 while none come.</summary>
    public double FramesPerSecond => Sensor == BodySourceState.Watching ? _fps : 0;

    /// <summary>Everyone in view, and whether they were seen to be singing or dancing.</summary>
    public IReadOnlyList<SeenPerson> People
    {
        get
        {
            lock (_sync)
            {
                if (Sensor != BodySourceState.Watching) return Array.Empty<SeenPerson>();
                return _bodies.Select(b => _lineup?.Slots.FirstOrDefault(s => s.BodyId == b.Id) is { } slot ? new SeenPerson(b, PersonRole.Dancer, slot.Lead)
                    : new SeenPerson(b, _singers.IsSinger(b.Id) ? PersonRole.Singer : PersonRole.None, null)).ToList();
            }
        }
    }

    /// <summary>Puts a wrong guess right: this person is, or isn't, a singer.</summary>
    public void SetSinger(ulong bodyId, bool singer)
    {
        lock (_sync) _singers.Set(bodyId, singer);
    }

    /// <summary>Turns the sensor off and forgets who danced, unless a song or the Kinect check is on.</summary>
    private void StopSensor()
    {
        if (_song is not null || _setupOpen) return;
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
            _bodies = bodies;
            long now = Environment.TickCount64;
            _fpsFrames++;
            if (now - _fpsSince is >= 1000 and var passed)
            {
                _fps = passed < 3000 ? _fpsFrames * 1000.0 / passed : 0; // after a pause the first second doesn't count
                (_fpsSince, _fpsFrames) = (now, 0);
            }
            if (_song is null)
            {
                _singers.Update(bodies, now, id => _lineup?.Slots.Any(s => s.BodyId == id) == true);
                return;
            }
            _lineup?.Update(bodies, now);
            if (_paused()) return;
            if (_recorder is { } recorder)
            {
                if (_lineup?.Slots.FirstOrDefault(s => s.IsTaken) is { } slot && bodies.FirstOrDefault(b => b.Id == slot.BodyId) is { } dancer)
                    recorder.Add(_clock() - DanceSession.SensorDelayMs, dancer);
                return;
            }
            _session?.Add(bodies, _clock());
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
            if (_lineup is null || _lineupFor != wanted) (_lineup, _lineupFor) = (new DancerLineup(leads, perSinger, _singers), wanted);
            StartSensor();
            _recorder = RecordNext ? new DanceRecorder() : null;
            RecordNext = false;
            if (_recorder is null && _routine is { } known && ReferenceEquals(known.Song, song))
            {
                _session = new DanceSession(known.Routine, _lineup, startMs + 2000, endMs);
                return true;
            }
        }
        _ = Task.Run(() =>
        {
            var routine = MakeRoutine(song, audioPath, endMs);
            if (Recorded(song) is { } recording) routine = routine.With(recording);
            lock (_sync)
            {
                if (!ReferenceEquals(_song, song) || _lineup is null) return;
                _routine = (song, routine);
                _session = new DanceSession(routine, _lineup, Math.Max(startMs, _clock()) + 2000, endMs);
            }
        });
        return true;
    }

    private DanceRecording? Recorded(UltraStarSong song)
    {
        try
        {
            string path = RecordingOf(song);
            return File.Exists(path) ? DanceRecording.FromJson(File.ReadAllText(path)) : null;
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Dance: couldn't read the recorded dance");
            return null;
        }
    }

    /// <summary>Keeps what was danced, when it is long enough; the routine in memory is out of date then.</summary>
    private void SaveRecording(UltraStarSong song, DanceRecorder recorder)
    {
        if (recorder.Finish() is not { } recording)
        {
            _logger.LogInformation("Dance: nothing recorded ({Seconds:0} s)", recorder.LengthMs / 1000);
            return;
        }
        try
        {
            Directory.CreateDirectory(_recordings);
            File.WriteAllText(RecordingOf(song), recording.ToJson(song));
            _routine = null;
            _logger.LogInformation("Dance: recorded {Seconds:0} s", (recording.EndMs - recording.StartMs) / 1000);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Dance: couldn't save the recorded dance");
        }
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
            if (_recorder is { } recorder)
            {
                // The dancers on screen do what the person does.
                var live = new DanceView(recorder.Latest, recorder.Latest, _routine?.Routine.BeatPhase(songMs) ?? 0, _routine?.Routine.Style ?? 0, Array.Empty<DanceHit>(), songMs, Array.Empty<DanceTeamView>());
                return new DanceFrame(live, Sensor, PeopleSeen, Place, Look, Recording: true);
            }
            if (!_paused()) _session?.Advance(songMs);
            return new DanceFrame(_session?.View(songMs), Sensor, PeopleSeen, Place, Look);
        }
    }

    /// <summary>The song is over or was left.</summary>
    public void End()
    {
        lock (_sync)
        {
            if (_song is null) return;
            if (_recorder is { } recorder) SaveRecording(_song, recorder);
            (_song, _session, _recorder) = (null, null, null);
            if (!_menuOpen) _linger.Change(LingerMs, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        _linger.Dispose();
        lock (_sync) _source?.Dispose();
    }
}
