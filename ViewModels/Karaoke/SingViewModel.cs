using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using Singularity.Configuration;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke;
using Singularity.Karaoke.Audio;
using Singularity.Karaoke.Display;
using Singularity.Karaoke.Library;
using Singularity.Karaoke.Party;
using Singularity.Karaoke.Scoring;
using Singularity.Services;
using Singularity.Services.Karaoke;
using Singularity.Views;

namespace Singularity.ViewModels.Karaoke;

/// <summary>One singer's part of a frame.</summary>
/// <param name="Voice">The chart voice this singer sings (0 = P1, 1 = P2).</param>
public sealed record PlayerSnapshot(
    int Player,
    int Voice,
    LyricsFrame Lyrics,
    NoteLaneLayout? Lane,
    IReadOnlyList<BeatJudgement> HitBeats,
    PitchReading? Pitch,
    int Score,
    LineResult? LastLine,
    double LastLineAgeBeats);

/// <summary>Everything the stage draws for one frame, taken under the lock in <see cref="SingViewModel.Tick"/>.</summary>
/// <param name="VideoAmbient">The video isn't synced to the song: draw it dimmed, as scenery.</param>
/// <param name="SongProgress">How far through the song, 0..1.</param>
/// <param name="Jukebox">Played for listening: draw the lyrics only, no lanes or scores.</param>
/// <param name="Map">Where the singing is: for the progress bar and the lane's "not scored" and "other part" labels.</param>
/// <param name="PositionMs">The song position, in ms.</param>
/// <param name="MsPerBeat">How long a beat lasts, to turn the lyrics' countdown into seconds.</param>
/// <param name="PartyLeftMs">Party mode: how long until the next song, in ms; null otherwise.</param>
public sealed record StageSnapshot(double Beat, IReadOnlyList<PlayerSnapshot> Players, bool Finished, WriteableBitmap? Video, double TextScale,
    bool VideoAmbient = false, double SongProgress = 0, bool Jukebox = false, SongMap? Map = null, double PositionMs = 0, double MsPerBeat = 0,
    double? PartyLeftMs = null);

/// <summary>A singer's line on the results screen.</summary>
/// <param name="HighScoreText">"New high score!", "3rd best on this song", or empty.</param>
/// <param name="Player">1 to 3: picks the singer's lane colour.</param>
/// <param name="Dance">The points from the singer's background dancers ("+640", part of the score), or empty.</param>
public sealed record PlayerResult(string Name, int Score, string Title, string Notes, string Golden, string LineBonus, string Lines,
    string HighScoreText = "", int Player = 1, string Dance = "", bool Won = false)
{
    /// <summary>What the score is made of, top to bottom; anything else that earns points gets a row here.</summary>
    public IReadOnlyList<ResultRow> Rows
    {
        get
        {
            var rows = new List<ResultRow> { new("Notes", Notes), new("Golden notes", Golden, IsGold: true), new("Line bonus", LineBonus) };
            if (Dance.Length > 0) rows.Add(new ResultRow("Dancers", Dance));
            return rows;
        }
    }

    public bool HasName => Name.Length > 0;

    public bool HasHighScore => HighScoreText.Length > 0;

    /// <summary>The singer's colour on the stage, for the card's accent and score meter.</summary>
    public Avalonia.Media.IBrush Accent => new Avalonia.Media.SolidColorBrush(PlayerColours.Of(Player));

    /// <summary>The score meter's width: the score out of 10,000 on the card's track.</summary>
    public double MeterWidth => Math.Clamp(Score / 10_000.0, 0, 1) * MeterTrack;
    public const double MeterTrack = 480;
}

/// <summary>One line of a singer's score on the results screen.</summary>
public sealed record ResultRow(string Label, string Value, bool IsGold = false);

/// <summary>Each singer's colour on the stage and the results: player 1 blue, player 2 red, player 3 green.</summary>
public static class PlayerColours
{
    private static readonly Avalonia.Media.Color[] Colours =
    {
        Avalonia.Media.Color.FromRgb(60, 170, 255),
        Avalonia.Media.Color.FromRgb(255, 90, 100),
        Avalonia.Media.Color.FromRgb(110, 220, 100),
    };

    public static Avalonia.Media.Color Of(int player) => Colours[(Math.Max(1, player) - 1) % Colours.Length];
}

/// <summary>
/// The sing screen for one to three singers: plays the song, scores each microphone, and gives the
/// stage a snapshot per frame. In a duet, player 1 sings voice P1 and player 2 voice P2 (a third singer joins P1).
/// With a solo song, everyone sings the same part. Each capture device is opened once, so two players on one two-mic
/// adapter share a capture and are split by channel. Microphone audio arrives on capture threads;
/// all scoring state is guarded by one lock and the UI only reads snapshots. Positions come from
/// <see cref="SingAudioEngine.PositionMs"/>, the device's played-sample clock, never from frame timing.
/// </summary>
public sealed class SingViewModel : ReactiveObject, IDisposable
{
    /// <summary>How long after the last note the results show, in beats.</summary>
    private const int OutroBeats = 16;

    private readonly AppConfig _config;
    private readonly SingAudioEngine _audio;
    private readonly StageScreenService _stage;
    private readonly StemStore _stems;
    private readonly StemBatchQueue _batch;
    private readonly Services.Karaoke.Ingest.KaraokeIngestService _ingest;
    private readonly ConfigManager _configManager;
    private readonly ILoggerFactory _loggers;
    private readonly INavigationService _navigation;
    private readonly ILogger<SingViewModel> _logger;
    private readonly object _sync = new();
    private readonly Dictionary<string, MicrophoneCapture> _captures = new();
    private readonly List<Player> _players = new();

    private UltraStarSong? _song;
    private SongEntry? _entry;
    private int _lastNoteEndBeat;
    private bool _finished;
    private bool _resultsShown;
    private VideoFrameSource? _video;
    private bool _videoAmbient;
    private Avalonia.Media.Color _glow = Avalonia.Media.Color.FromRgb(0x1A, 0x14, 0x30);
    private int _glowLoad;
    private WriteableBitmap? _videoBitmap;
    private bool _hasVideoFrame;
    private long _lastDiagnosticTicks;

    private string _title = "";
    private string _artist = "";
    private string _status = "";
    private Bitmap? _backdrop;
    private bool _isPaused;
    private bool _showResults;

    public SingViewModel(SingAudioEngine audio, StageScreenService stage, StemStore stems, StemBatchQueue batch, Services.Karaoke.Ingest.KaraokeIngestService ingest, ConfigManager configManager,
        ILoggerFactory loggers, INavigationService navigation, AppConfig config, ILogger<SingViewModel> logger,
        HighScoreStore? highScores = null, Services.Karaoke.Dance.DancerService? dancers = null, Dance.DancersViewModel? dancersMenu = null)
    {
        _dancers = dancers;
        Dancers = dancersMenu;
        _highScores = highScores;
        _batch = batch;
        _ingest = ingest;
        _stems = stems;
        _stage = stage;
        _configManager = configManager;
        _config = config;
        _audio = audio;
        _loggers = loggers;
        _navigation = navigation;
        _logger = logger;
        Colours = new StageColours(config.KaraokeColours, saved =>
        {
            _config.KaraokeColours = saved;
            _ = _configManager.SaveAsync(_config);
        });
        BackCommand = new RelayCommand(Back);
        PauseCommand = new RelayCommand(TogglePause);
        RestartCommand = new RelayCommand(() => { if (_entry is { } e) Start(e, null, jukebox: false); }); // keeps a queued singer's name
        SkipIntroCommand = new RelayCommand(SkipIntro);
        NextSongCommand = new RelayCommand(() => { if (IsJukebox || IsParty) PlayNextSong(); });
        CycleVocalsCommand = new RelayCommand(CycleVocals);
        CycleMicMonitorCommand = new RelayCommand(() => MicMonitor = MicMonitor == MicMonitorLevel.Loud ? MicMonitorLevel.Off : MicMonitor + 1);
        BiggerTextCommand = new RelayCommand(() => TextScale += 0.1);
        SmallerTextCommand = new RelayCommand(() => TextScale -= 0.1);
    }

    // ── Background dancers ─────────────────────────────────────────────────
    private readonly Services.Karaoke.Dance.DancerService? _dancers;
    private bool _hasDancers;

    /// <summary>The dancer menu, for song select.</summary>
    public Dance.DancersViewModel? Dancers { get; }

    /// <summary>This song has background dancers: the stage shows their panel.</summary>
    public bool HasDancers { get => _hasDancers; internal set => this.RaiseAndSetIfChanged(ref _hasDancers, value); }

    /// <summary>What the dancers' panel draws, renewed by <see cref="Tick"/>.</summary>
    public Services.Karaoke.Dance.DanceFrame? DanceFrame { get; internal set; }

    private void StartDancers(SongEntry entry, UltraStarSong song, double startMs, PartyClip? party)
    {
        // The last pose comes before the results do, or the next song in party mode.
        double endMs = Math.Min(song.BeatToMs(_lastNoteEndBeat + OutroBeats), party?.EndMs ?? double.MaxValue);
        if (_audio.DurationMs > 0) endMs = Math.Min(endMs, _audio.DurationMs);
        string audio = _stems.Find(entry)?.Instrumental ?? entry.AudioPath!;
        HasDancers = _dancers?.Begin(song, _players.Select(p => p.Mic.Player).ToList(), audio, startMs, endMs - 500, () => _audio.PositionMs, () => IsPaused) ?? false;
    }

    private int DanceBonus(int player) => HasDancers ? _dancers?.BonusOf(player) ?? 0 : 0;

    // ── Projector ──────────────────────────────────────────────────────────
    private bool _isOnProjector;
    private string _projectorText = "";
    private string _liveScores = "";
    private long _lastLiveScoreTicks;

    /// <summary>The stage is full screen on another display; this window shows the operator view.</summary>
    public bool IsOnProjector { get => _isOnProjector; private set => this.RaiseAndSetIfChanged(ref _isOnProjector, value); }
    public string ProjectorText { get => _projectorText; private set => this.RaiseAndSetIfChanged(ref _projectorText, value); }
    public string LiveScores { get => _liveScores; private set => this.RaiseAndSetIfChanged(ref _liveScores, value); }

    // ── Display size ───────────────────────────────────────────────────────
    public const double MinTextScale = 0.75, MaxTextScale = 2.0;

    /// <summary>Size of all stage text and note bars, 0.75-2.0 (1 = default); saved to config.</summary>
    /// <summary>The difficulty songs are scored at (saved); applies from the next song.</summary>
    public Difficulty Difficulty
    {
        get => Enum.TryParse<Difficulty>(_config.KaraokeDifficulty, out var d) ? d : Difficulty.Medium;
        set
        {
            if (value == Difficulty) return;
            _config.KaraokeDifficulty = value.ToString();
            _ = _configManager.SaveAsync(_config);
            this.RaisePropertyChanged();
        }
    }

    public double TextScale
    {
        get => _config.KaraokeTextScale is > 0 ? _config.KaraokeTextScale : 1.0;
        set
        {
            value = Math.Round(Math.Clamp(value, MinTextScale, MaxTextScale), 2);
            if (Math.Abs(value - TextScale) < 0.001) return;
            _config.KaraokeTextScale = value;
            _ = _configManager.SaveAsync(_config);
            this.RaisePropertyChanged();
        }
    }

    public ICommand BiggerTextCommand { get; }
    public ICommand SmallerTextCommand { get; }

    // ── Original vocals ────────────────────────────────────────────────────
    public ICommand CycleVocalsCommand { get; }

    /// <summary>Button text: the current original-vocals setting.</summary>
    public string VocalsText => !_audio.HasStems ? "Vocals: original mix" : $"Vocals: {VocalsMode.ToLowerInvariant()}";

    private string VocalsMode => _config.KaraokeVocals is "Guide" or "Full" ? _config.KaraokeVocals : "Off";

    private void CycleVocals()
    {
        if (!_audio.HasStems)
        {
            Status = "This song has no separated vocals yet, so the original mix plays. Use \"Separate vocals\" in song select.";
            return;
        }
        _config.KaraokeVocals = VocalsMode switch { "Off" => "Guide", "Guide" => "Full", _ => "Off" };
        _ = _configManager.SaveAsync(_config);
        ApplyVocals();
    }

    private void ApplyVocals()
    {
        _audio.VocalsVolume = IsJukebox ? 1f : VocalsMode switch { "Full" => 1f, "Guide" => 0.3f, _ => 0f };
        this.RaisePropertyChanged(nameof(VocalsText));
    }

    // ── Microphones through the speakers ──────────────────────────────────
    public ICommand CycleMicMonitorCommand { get; }

    /// <summary>How loud the singers' microphones play over the song (saved); applies at once.</summary>
    public MicMonitorLevel MicMonitor
    {
        get => Enum.TryParse<MicMonitorLevel>(_config.KaraokeMicMonitor, out var level) ? level : MicMonitorLevel.Off;
        set
        {
            if (value == MicMonitor) return;
            _config.KaraokeMicMonitor = value.ToString();
            _ = _configManager.SaveAsync(_config);
            ApplyMicMonitor();
            this.RaisePropertyChanged();
        }
    }

    /// <summary>Button text: the current microphone level.</summary>
    public string MicMonitorText => $"Mic: {MicMonitor.ToString().ToLowerInvariant()}";

    private void ApplyMicMonitor()
    {
        _audio.MicVolume = IsJukebox ? 0f : Singularity.Karaoke.Audio.MicMonitor.VolumeOf(MicMonitor);
        this.RaisePropertyChanged(nameof(MicMonitorText));
    }

    public string Title { get => _title; private set => this.RaiseAndSetIfChanged(ref _title, value); }
    public string Artist { get => _artist; private set => this.RaiseAndSetIfChanged(ref _artist, value); }

    /// <summary>Microphone / playback notices shown in the corner.</summary>
    public string Status { get => _status; internal set => this.RaiseAndSetIfChanged(ref _status, value); }

    /// <summary>The song's background or cover, already blurred: behind the stage when there is no video, and behind the results.</summary>
    public Bitmap? Backdrop { get => _backdrop; private set => this.RaiseAndSetIfChanged(ref _backdrop, value); }

    /// <summary>The colours behind the stage, song select and the results, as the user chose them.</summary>
    public StageColours Colours { get; }

    /// <summary>The cover's colour, darkened, glowing behind a song without a synced video.</summary>
    public Avalonia.Media.Color Glow { get => _glow; private set => this.RaiseAndSetIfChanged(ref _glow, value); }
    public bool IsPaused { get => _isPaused; internal set => this.RaiseAndSetIfChanged(ref _isPaused, value); }
    public bool IsActive => _song is not null;

    public ICommand BackCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand RestartCommand { get; }

    /// <summary>Jumps to <see cref="IntroLeadMs"/> before the first note (S); nothing is scored in an intro.</summary>
    public ICommand SkipIntroCommand { get; }

    private const double IntroLeadMs = 3000;

    private bool _canSkipIntro;

    /// <summary>True while more than a few seconds of intro are left.</summary>
    public bool CanSkipIntro { get => _canSkipIntro; private set => this.RaiseAndSetIfChanged(ref _canSkipIntro, value); }

    /// <summary>When the first note starts, in song ms; null without notes.</summary>
    private double? FirstNoteMs
    {
        get
        {
            if (!ReferenceEquals(_firstNoteSong, _song))
            {
                _firstNoteSong = _song;
                _firstNoteMs = _song?.Voices.SelectMany(v => v.Notes).Where(n => n.Type != NoteType.LineBreak)
                    .Select(n => (double?)_song.BeatToMs(n.StartBeat)).Min();
            }
            return _firstNoteMs;
        }
    }

    private UltraStarSong? _firstNoteSong;
    private double? _firstNoteMs;

    private void SkipIntro()
    {
        if (_entry is not { } entry || ShowResults || FirstNoteMs is not { } first) return;
        double target = first - IntroLeadMs;
        if (target - _audio.PositionMs < 2000) return; // nothing worth skipping
        Start(entry, target, IsJukebox);
    }

    public bool ShowResults { get => _showResults; private set => this.RaiseAndSetIfChanged(ref _showResults, value); }
    public ObservableCollection<PlayerResult> Results { get; } = new();

    /// <param name="startMs">Where to start playing; null = the song's #START (or the beginning).</param>
    public void Start(SongEntry entry, double? startMs = null)
    {
        _queuedSinger = null;
        Start(entry, startMs, jukebox: false);
    }

    /// <summary>Sings a song from the party queue: player 1 is the singer who queued it (results, high scores).</summary>
    public void StartQueued(SongEntry entry, string singer)
    {
        _queuedSinger = singer;
        Start(entry, null, jukebox: false);
    }

    private string? _queuedSinger;

    /// <summary>
    /// Plays a song for listening: lyrics and video, the original vocals, no microphones or scoring; when it
    /// ends, <see cref="NextRandomSong"/> picks the next one.
    /// </summary>
    public void StartJukebox(SongEntry entry) => Start(entry, null, jukebox: true);

    /// <summary>
    /// Party mode: everyone sings about 90 s of each song (<see cref="PartyRound"/>): it starts a few seconds before the
    /// lyrics and moves on to the next random song, without results in between. Scores don't count for the high scores.
    /// </summary>
    public void StartParty(SongEntry entry)
    {
        _queuedSinger = null;
        if (PartyRound.For(entry.Song) is { } clip) Start(entry, clip.StartMs, jukebox: false, clip);
        else Start(entry, null, jukebox: false, new PartyClip(0, PartyRound.LengthMs)); // no lyrics: 90 s of music
    }

    /// <summary>Picks the next song for the jukebox and party mode (song select shuffles its list); null ends them.</summary>
    public Func<SongEntry?>? NextRandomSong { get; set; }

    private bool _isJukebox;
    public bool IsJukebox { get => _isJukebox; private set => this.RaiseAndSetIfChanged(ref _isJukebox, value); }

    private PartyClip? _party;

    public bool IsParty => _party is not null;

    /// <summary>The jukebox or party mode is on: N moves on to the next song.</summary>
    public bool HasNextSong => IsJukebox || IsParty;

    public ICommand NextSongCommand { get; private set; } = null!;

    private void PlayNextSong()
    {
        bool party = IsParty;
        if (NextRandomSong?.Invoke() is { } next)
        {
            if (party) StartParty(next);
            else StartJukebox(next);
        }
        else Back();
    }

    private void Start(SongEntry entry, double? startMs, bool jukebox, PartyClip? party = null)
    {
        StopPlayback();
        Colours.StartSong();
        IsJukebox = jukebox;
        _party = party;
        this.RaisePropertyChanged(nameof(IsParty));
        this.RaisePropertyChanged(nameof(HasNextSong));
        _entry = entry;
        _resultsShown = false;
        ShowResults = false;
        var song = entry.Song;
        Title = song.Title;
        Artist = song.Artist;
        LoadArt(entry.CoverPath ?? entry.BackgroundPath, entry.BackgroundPath ?? entry.CoverPath);

        // Background vocal removal and song import give the GPU to the singers until the song ends (not for
        // the jukebox: nobody is singing).
        if (!jukebox)
        {
            _batch.Hold();
            _ingest.Queue.Hold();
        }

        var mics = MicAssignment.FromConfig(_config);
        lock (_sync)
        {
            _song = song;
            _finished = false;
            _players.Clear();
            foreach (var mic in mics)
            {
                // Duet: each singer their own part. Solo song: everyone sings the one part.
                int voice = song.IsDuet ? (mic.Player - 1) % song.Voices.Count : 0;
                _players.Add(new Player(mic, voice, song));
            }
            _lastNoteEndBeat = _players.Select(p => p.Voice).Distinct()
                .SelectMany(v => song.Voices[v].Notes).Where(n => n.Type != NoteType.LineBreak)
                .Select(n => n.StartBeat + n.DurationBeats).DefaultIfEmpty(0).Max();
        }

        // Only a whole song counts for the high scores: started before the first note (skip intro still does),
        // and sung by people, not by --demo-singer.
        _countsForHighScores = !Singularity.Configuration.RuntimeOptions.DemoSinger && party is null
            && (startMs is not { } from || FirstNoteMs is not { } firstNote || from <= firstNote);

        try
        {
            // With separated stems the original vocals can be turned down (V); otherwise the original mix plays.
            _audio.Load(entry.AudioPath!, startMs ?? song.StartMs ?? 0, _stems.Find(entry));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not open {Audio}", entry.AudioPath);
            Status = "Can't play this song's audio: " + ex.Message;
            return;
        }

        if (jukebox) Status = "Jukebox";
        else StartMicrophones(song);
        if (party is not null) Status = "Party mode · " + Status;

        // UltraStar's #VIDEOGAP: video position = audio position + gap.
        if (entry.VideoPath is { } videoPath)
        {
            _video = VideoFrameSource.Open(videoPath, (startMs ?? song.StartMs ?? 0) + song.VideoGapMs, _logger);
            _hasVideoFrame = false;
            _videoAmbient = IsUnsyncedVideo(entry.Folder);
        }

        _map = null;
        _unscored = null;
        _reference = null;
        ChartWarning = null;
        AnalyseVocals(entry, song);

        ApplyVocals();
        ApplyMicMonitor();
        IsPaused = false;
        if (!jukebox) StartDancers(entry, song, startMs ?? song.StartMs ?? 0, party);
        _audio.Play();
        this.RaisePropertyChanged(nameof(IsActive));

        var screen = _stage.Open(this);
        IsOnProjector = screen is not null;
        ProjectorText = screen is null ? "" : $"Singing on {screen}. Esc or Back ends the song.";
    }

    /// <summary>Opens each distinct capture device once and gives every player a scoring session on it.</summary>
    private void StartMicrophones(UltraStarSong song)
    {
        if (Singularity.Configuration.RuntimeOptions.DemoSinger && StartDemoSinger(song)) return;
        var notes = new List<string>();
        foreach (var group in _players.GroupBy(p => p.Mic.DeviceKey))
        {
            var players = group.ToList();
            string who = "P" + string.Join("+P", players.Select(p => p.Mic.Player));
            var capture = new MicrophoneCapture(_loggers.CreateLogger<MicrophoneCapture>());
            if (!capture.Start(() => _audio.PositionMs, group.Key))
            {
                capture.Dispose();
                notes.Add($"{who}: no microphone");
                continue;
            }
            _captures[group.Key] = capture;
            lock (_sync)
            {
                foreach (var p in players)
                {
                    var player = p;
                    p.Session = new SingerSession(song, p.Voice, capture.SampleRate, Difficulty, _config.KaraokeMicLatencyMs);
                    p.SampleRate = capture.SampleRate;
                    p.Session.Scorer.BeatJudged += judged => { if (judged.Hit) player.Hits.Add(judged); };
                    if (_reference is { } reference) p.Session.UseReference(reference);
                    p.Session.Scorer.LineCompleted += line => { player.LastLine = line; player.LastLineBeat = song.MsToBeat(_audio.PositionMs); };
                }
            }
            capture.SamplesCaptured += block => OnMicBlock(players, block);
            notes.Add($"{who}: {capture.DeviceName}");
        }
        Status = string.Join(" · ", notes);
    }

    private void OnMicBlock(List<Player> players, MicBlock block)
    {
        lock (_sync)
        {
            if (IsPaused) return;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p.Session is null) continue;
                if (p.Mono.Length < block.Frames) p.Mono = new float[block.Frames];
                int count = block.Extract(p.Mic.Channel, p.Mono);
                p.Session.Push(p.Mono.AsSpan(0, count), block.TimeMs);
                // Through the speakers too; two singers on one mic are heard once.
                if (!players.Take(i).Any(q => q.Session is not null && q.Mic.Channel == p.Mic.Channel))
                    _audio.MonitorMic(p.Mic.Player, p.Mono.AsSpan(0, count), p.SampleRate);
            }
        }
    }

    /// <summary>Called by the stage once per display frame.</summary>
    public StageSnapshot? Tick()
    {
        lock (_sync)
        {
            if (_song is not { } song) return null;
            double beat = song.MsToBeat(_audio.PositionMs);

            DanceFrame = HasDancers ? _dancers?.Frame(_audio.PositionMs) : null;

            var players = new List<PlayerSnapshot>(_players.Count);
            foreach (var p in _players)
            {
                var lyrics = p.Timeline.At(beat);
                if (lyrics.Current is { } line && line.Index != p.LaneLine)
                {
                    p.LaneLine = line.Index;
                    p.Lane = new NoteLaneLayout(line, song.Voices[p.Voice].Notes);
                    p.Hits.RemoveAll(h => h.Note.StartBeat < line.StartBeat);
                }
                players.Add(new PlayerSnapshot(p.Mic.Player, p.Voice, lyrics, p.Lane, p.Hits.ToArray(), p.Session?.LastReading,
                    (p.Session?.Scorer.Score.Total ?? 0) + DanceBonus(p.Mic.Player), p.LastLine, beat - p.LastLineBeat));
            }

            LogDiagnostics(beat);

            bool audioEnded = _audio.IsLoaded && !_audio.IsPlaying && !IsPaused && beat > 0;
            if (_isJukebox || _party is not null)
            {
                // The jukebox plays songs to the end; party mode until the clip ends (or the singing does).
                bool done = audioEnded || _party is { } clip && (_audio.PositionMs >= clip.EndMs || beat > _lastNoteEndBeat + OutroBeats);
                if (done && !_finished)
                {
                    _finished = true;
                    Avalonia.Threading.Dispatcher.UIThread.Post(PlayNextSong);
                }
            }
            else if (!_finished && (beat > _lastNoteEndBeat + OutroBeats || audioEnded))
            {
                _finished = true;
                foreach (var p in _players) p.Session?.Finish();
            }
            if (_finished && !_resultsShown && !_isJukebox && _party is null)
            {
                _resultsShown = true;
                var results = _players.Select(Result).ToList();
                Avalonia.Threading.Dispatcher.UIThread.Post(() => PublishResults(results));
            }

            UpdateVideo();
            if (Environment.TickCount64 - _lastLiveScoreTicks > 250)
            {
                _lastLiveScoreTicks = Environment.TickCount64;
                LiveScores = string.Join("     ", players.Select(p => (_players.Count > 1 ? $"P{p.Player} " : "Score ") + p.Score.ToString("N0")));
            }
            bool skippable = !ShowResults && FirstNoteMs is { } firstNote && firstNote - IntroLeadMs - _audio.PositionMs >= 2000;
            if (skippable != _canSkipIntro) Avalonia.Threading.Dispatcher.UIThread.Post(() => CanSkipIntro = skippable);
            double end = _song?.EndMs is { } e && e > 0 ? e : _audio.DurationMs;
            double progress = end > 0 ? Math.Clamp(_audio.PositionMs / end, 0, 1) : 0;
            if (_map is null || Math.Abs(_map.EndMs - end) > 1) _map = end > 0 ? SongMap.For(song, end) : null;
            if (_map is not null && _unscored is { } unscored) _map.Unscored = unscored;
            return new StageSnapshot(beat, players, _finished, _hasVideoFrame ? _videoBitmap : null, TextScale, _videoAmbient, progress, _isJukebox,
                _map, _audio.PositionMs, song.MillisecondsPerBeat, _party is { } party ? Math.Max(0, party.EndMs - _audio.PositionMs) : null);
        }
    }

    private readonly HighScoreStore? _highScores;

    /// <summary>The song's best scores at this difficulty, for the results screen ("1.  Anna  8,420").</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> TopScores { get; } = new();

    public bool HasTopScores => TopScores.Count > 0;

    public string TopScoresTitle => $"Best on this song · {Difficulty}";

    private string SingerName(int player) => player switch
    {
        2 => _config.KaraokePlayer2Name,
        3 => _config.KaraokePlayer3Name,
        _ => _queuedSinger ?? _config.KaraokePlayer1Name,
    };

    /// <summary>Keeps the score when it makes the song's top ten; says how it placed.</summary>
    private bool _countsForHighScores;

    private string RecordHighScore(Player p, int total)
    {
        if (_highScores is null || _song is null || p.Session is null || total <= 0 || !_countsForHighScores) return "";
        int place = _highScores.Add(new Singularity.Karaoke.Scoring.HighScore(
            Singularity.Karaoke.Scoring.HighScoreTable.SongKey(_song.Artist, _song.Title), Difficulty.ToString(), SingerName(p.Mic.Player), total, DateTime.UtcNow));
        return place switch
        {
            1 => "New high score!",
            2 => "2nd best on this song",
            3 => "3rd best on this song",
            > 3 => $"{place}th best on this song",
            _ => "",
        };
    }

    private void ShowTopScores()
    {
        TopScores.Clear();
        if (_highScores is not null && _song is not null)
        {
            int i = 0;
            foreach (var s in _highScores.Top(Singularity.Karaoke.Scoring.HighScoreTable.SongKey(_song.Artist, _song.Title), Difficulty.ToString()))
                TopScores.Add($"{++i}.  {s.Singer}  {s.Score:N0}");
        }
        this.RaisePropertyChanged(nameof(HasTopScores));
        this.RaisePropertyChanged(nameof(TopScoresTitle));
    }

    private PlayerResult Result(Player p)
    {
        var score = p.Session?.Scorer.Score ?? new ScoreBreakdown(0, 0, 0);
        var shown = DisplayedScore.From(score);
        var lines = p.Session?.Scorer.CompletedLines ?? Array.Empty<LineResult>();
        int perfect = lines.Count(l => l.Rating == LineRating.Perfect);
        int great = lines.Count(l => l.Rating is LineRating.Awesome or LineRating.Great);
        _logger.LogInformation("Sing results P{Player}: {Notes} notes + {Golden} golden + {Bonus} line bonus = {Total}",
            p.Mic.Player, score.Notes, score.Golden, score.LineBonus, score.Total);
        int dance = DanceBonus(p.Mic.Player);
        if (HasDancers) _logger.LogInformation("Sing results P{Player}: dancers +{Dance}", p.Mic.Player, dance);
        return new PlayerResult(
            _players.Count > 1 || SingerName(p.Mic.Player) != $"Player {p.Mic.Player}" ? SingerName(p.Mic.Player) : "",
            shown.Total + dance, ScoreTitles.For(shown.Total),
            $"{shown.Notes:N0}", $"{shown.Golden:N0}", $"{shown.LineBonus:N0}",
            p.Session is null ? "No microphone" : lines.Count == 0 ? "" : $"{perfect} perfect, {great} great of {lines.Count} lines · {lines.Average(l => l.Timing):P0} on time",
            // High scores compare singing, so they count without the dancers' points.
            RecordHighScore(p, shown.Total), p.Mic.Player, HasDancers ? $"+{dance:N0}" : "");
    }

    internal void PublishResults(IReadOnlyList<PlayerResult> results)
    {
        Colours.EndSong();
        _audio.Stop();
        _dancers?.End();
        HasDancers = false;
        StopMicrophones();
        _batch.Release(); // nobody is singing on the results screen
        _ingest.Queue.Release();
        Results.Clear();
        // With two singers somebody wins, unless it's a draw.
        int best = results.Count > 1 && results.Select(r => r.Score).Distinct().Count() > 1 ? results.Max(r => r.Score) : -1;
        foreach (var r in results) Results.Add(r with { Won = r.Score == best });
        ShowTopScores();
        ShowResults = true;
    }

    // Every ~2 s: what each microphone delivers, so "the score stays 0" can be told apart from
    // "the mic hears nothing" and "readings land on the wrong beat".
    private void LogDiagnostics(double beat)
    {
        if (Environment.TickCount64 - _lastDiagnosticTicks <= 2000) return;
        _lastDiagnosticTicks = Environment.TickCount64;
        foreach (var p in _players)
        {
            if (p.Session?.LastReading is { } r)
                _logger.LogDebug("Sing P{Player}: beat {Beat:0.0}, reading at beat {ReadingBeat:0.0}: {Level:0.0} dBFS, clarity {Clarity:0.00}, {Pitch}",
                    p.Mic.Player, beat, r.Beat, r.Pitch.LevelDb, r.Pitch.Clarity, r.Pitch.IsVoiced ? $"MIDI {r.Pitch.Midi:0.0}" : "unvoiced");
        }
    }

    /// <summary>Copies the due video frame into the bitmap the stage draws (UI thread, from Tick).</summary>
    private void UpdateVideo()
    {
        if (_video is not { } video || _song is not { } song) return;
        var frame = video.TakeFrame(_audio.PositionMs + song.VideoGapMs);
        if (frame is null) return;
        try
        {
            _videoBitmap ??= new WriteableBitmap(
                new Avalonia.PixelSize(video.Width, video.Height), new Avalonia.Vector(96, 96),
                Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
            using var buffer = _videoBitmap.Lock();
            if (buffer.Size.Width == video.Width && buffer.Size.Height == video.Height)
            {
                System.Runtime.InteropServices.Marshal.Copy(frame.Pixels, 0, buffer.Address, frame.Pixels.Length);
                _hasVideoFrame = true;
                Colours.Follow(frame.Pixels, video.Width, video.Height);
            }
        }
        finally
        {
            video.Release(frame);
        }
    }

    private void TogglePause()
    {
        if (_song is null || ShowResults) return;
        if (IsPaused) _audio.Play();
        else _audio.Pause();
        IsPaused = !IsPaused;
    }

    private void Back()
    {
        StopPlayback();
        _navigation.NavigateTo("Karaoke");
    }

    private void StopMicrophones()
    {
        foreach (var capture in _captures.Values) capture.Dispose();
        _captures.Clear();
        _demoTimer?.Dispose();
        _demoTimer = null;
    }

    private System.Threading.Timer? _demoTimer;

    private string? _chartWarning;

    /// <summary>Set when the chart turns out not to fit the original singer (checked in the background as the song starts).</summary>
    public string? ChartWarning
    {
        get => _chartWarning;
        private set
        {
            this.RaiseAndSetIfChanged(ref _chartWarning, value);
            this.RaisePropertyChanged(nameof(HasChartWarning));
        }
    }

    public bool HasChartWarning => _chartWarning is not null;

    private SongMap? _map;
    private volatile IReadOnlyList<TimeSpanMs>? _unscored;
    private volatile ReferencePitch? _reference;

    /// <summary>
    /// In the background, from the separated original vocals: where they sing with no notes in the chart (heard, never
    /// scored), for the progress bar and the lane; and the singer's pitch curve, which every singer is then also scored
    /// against (so a chart note that is a little off doesn't cost points). Songs without separated vocals get neither.
    /// </summary>
    private void AnalyseVocals(SongEntry entry, UltraStarSong song)
    {
        string? vocals = song.VocalsFile is { } name && File.Exists(Path.Combine(entry.Folder, name))
            ? Path.Combine(entry.Folder, name)
            : _stems.Find(entry)?.Vocals;
        if (vocals is null) return;
        _ = Task.Run(() =>
        {
            try
            {
                var (mono, rate) = ReadMono(vocals);
                var found = SongMap.FindUnscoredVocals(song, mono, rate);
                if (ReferenceEquals(_song, song)) _unscored = found;
                _logger.LogInformation("Sing: {Count} stretches of unscored vocals ({Seconds:0.0} s)", found.Count, found.Sum(f => f.ToMs - f.FromMs) / 1000);

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var reference = ReferencePitch.FromVocals(mono, rate);
                lock (_sync)
                {
                    if (!ReferenceEquals(_song, song)) return;
                    _reference = reference;
                    foreach (var p in _players) p.Session?.UseReference(reference);
                }
                _logger.LogInformation("Sing: scoring also against the original singer's pitch ({Ms} ms to read it)", watch.ElapsedMilliseconds);

                // Does the chart fit the singer at all? (A wrong #GAP, another edit of the song.)
                var notes = Singularity.Karaoke.Sync.ChartNoteCheck.Check(song, reference);
                _logger.LogInformation("Sing: notes against the singer: {Agreement:P0} agree, {Lines} of {Total} lines to check",
                    notes.Agreement, notes.LinesToCheck.Count, notes.Lines);
                if (notes.Mismatch)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (ReferenceEquals(_song, song))
                            ChartWarning = $"This chart doesn't match the recording: only {notes.Agreement:P0} of its notes are where the singer sings.";
                    });
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Sing: couldn't read {Vocals} for the vocal map", vocals);
            }
        });
    }

    /// <summary>A WAV (or other NAudio-readable file) as mono samples, with its sample rate.</summary>
    internal static (float[] Samples, int Rate) ReadMono(string path)
    {
        using var reader = new NAudio.Wave.AudioFileReader(path);
        int rate = reader.WaveFormat.SampleRate, channels = reader.WaveFormat.Channels;
        var all = new List<float>((int)(reader.Length / 4 / channels));
        var buffer = new float[rate * channels];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            for (int i = 0; i + channels <= read; i += channels)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += buffer[i + c];
                all.Add(sum / channels);
            }
        return (all.ToArray(), rate);
    }

    /// <summary>
    /// --demo-singer: every singer "sings" the song's separated original vocals, pushed into their sessions as the
    /// playback clock passes them, the way a microphone delivers blocks. Player 1 sings them whole; the others drop
    /// out for part of every few seconds, like a second singer who doesn't know the song as well, so their scores
    /// differ. False when the song has no vocals stem.
    /// </summary>
    private bool StartDemoSinger(UltraStarSong song)
    {
        if (_entry is not { } entry || song.VocalsFile is not { } vocalsName) return false;
        var path = Path.Combine(entry.Folder, vocalsName);
        if (!File.Exists(path)) return false;

        var (mono, rate) = ReadMono(path);

        lock (_sync)
        {
            foreach (var p in _players)
            {
                var player = p;
                p.Session = new SingerSession(song, p.Voice, rate, Difficulty);
                p.Session.Scorer.BeatJudged += judged => { if (judged.Hit) player.Hits.Add(judged); };
                    if (_reference is { } reference) p.Session.UseReference(reference);
                p.Session.Scorer.LineCompleted += line => { player.LastLine = line; player.LastLineBeat = song.MsToBeat(_audio.PositionMs); };
            }
        }
        // The other singers: silent for the last 2.5 s of every 7 s.
        var weaker = (float[])mono.Clone();
        for (int i = 0; i < weaker.Length; i++)
            if (i % (rate * 7) >= rate * 4.5) weaker[i] = 0;

        long pushed = -1;
        _demoTimer = new System.Threading.Timer(_ =>
        {
            lock (_sync)
            {
                if (IsPaused) return;
                long now = Math.Min(mono.Length, (long)(_audio.PositionMs * rate / 1000));
                if (pushed < 0 || now < pushed || now - pushed > rate) pushed = Math.Max(0, now - rate / 50); // start, seek or stall
                if (now <= pushed) return;
                for (int i = 0; i < _players.Count; i++)
                    _players[i].Session?.Push((i == 0 ? mono : weaker).AsSpan((int)pushed, (int)(now - pushed)), pushed * 1000.0 / rate);
                pushed = now;
            }
        }, null, 0, 20);
        Status = "Demo: the original vocals are singing";
        return true;
    }

    private void StopPlayback()
    {
        _batch.Release();
        _ingest.Queue.Release();
        _stage.Close();
        IsOnProjector = false;
        StopMicrophones();
        _dancers?.End();
        HasDancers = false;
        _audio.Stop();
        _video?.Dispose();
        _video = null;
        _hasVideoFrame = false;
        _videoBitmap = null;
        lock (_sync)
        {
            _players.Clear();
            _song = null;
            _party = null;
        }
        this.RaisePropertyChanged(nameof(IsActive));
    }

    /// <summary>
    /// A song Singularity made whose video didn't sync (its metadata.json says so): the video plays from
    /// the start, dimmed. Community songs have no metadata.json and their #VIDEOGAP is trusted.
    /// </summary>
    private static bool IsUnsyncedVideo(string folder)
    {
        var path = Path.Combine(folder, Singularity.Contracts.Song.SongPackage.MetadataFileName);
        if (!File.Exists(path)) return false;
        try
        {
            return !Singularity.Contracts.Song.SongPackage.Deserialize(File.ReadAllText(path)).Timing.VideoStructureValid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The glow colour and the backdrop, worked out off the UI thread so the song starts at once.</summary>
    private void LoadArt(string? coverPath, string? backdropPath)
    {
        int load = ++_glowLoad;
        Backdrop = null;
        if (coverPath is null || backdropPath is null) return;
        _ = Task.Run(() =>
        {
            var c = StageBrowseViewModel.DominantColor(coverPath);
            // Darkened: it sits behind the notes and lyrics, which must stay readable.
            var dim = Avalonia.Media.Color.FromRgb((byte)(c.R * 0.45), (byte)(c.G * 0.45), (byte)(c.B * 0.45));
            var backdrop = CoverArt.Backdrop(backdropPath);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (load != _glowLoad)
                {
                    backdrop?.Dispose();
                    return;
                }
                Glow = dim;
                Backdrop = backdrop;
            });
        });
    }

    public void Dispose() => StopPlayback();

    private sealed class Player(MicAssignment mic, int voice, UltraStarSong song)
    {
        public MicAssignment Mic { get; } = mic;
        public int Voice { get; } = voice;
        public LyricsTimeline Timeline { get; } = new(song.Voices[voice]);
        public SingerSession? Session { get; set; }
        public NoteLaneLayout? Lane { get; set; }
        public int LaneLine { get; set; } = -1;
        public List<BeatJudgement> Hits { get; } = new();
        public LineResult? LastLine { get; set; }
        public double LastLineBeat { get; set; }
        public float[] Mono { get; set; } = Array.Empty<float>();
        public int SampleRate { get; set; }
    }
}
