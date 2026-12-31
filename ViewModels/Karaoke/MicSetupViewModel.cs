using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using Singularity.Configuration;
using Singularity.Karaoke;
using Singularity.Karaoke.Audio;
using Singularity.Karaoke.Pitch;
using Singularity.Services.Karaoke;
using Singularity.Views;

namespace Singularity.ViewModels.Karaoke;

public sealed record MicDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Mic setup for up to three singers: each picks a device and a channel (Mix for an ordinary mic,
/// Left/Right for the two sides of a two-mic karaoke adapter). The selected player's input is
/// monitored live (level, recognised note, pitch trail), and the click test measures its latency.
/// Isolates "does the mic work" from anything chart- or timing-related.
/// </summary>
public sealed class MicSetupViewModel : ReactiveObject, IDisposable
{
    /// <summary>Seconds of pitch history the trail shows.</summary>
    public const double TrailSeconds = 4;

    private readonly MicrophoneCapture _mic;
    private readonly LatencyCalibrationRunner _calibration;
    private readonly ConfigManager _configManager;
    private readonly AppConfig _config;
    private readonly ILogger<MicSetupViewModel> _logger;
    private readonly Stopwatch _clock = new();
    private readonly object _sync = new();
    private readonly Queue<(double TimeMs, double? Midi)> _trail = new();
    private PitchStream? _stream;
    private MicChannel _monitoredChannel;
    private float[] _mono = Array.Empty<float>();
    private static readonly PitchEstimate Silence = new(0, 0, -120); // until a microphone delivers
    private PitchEstimate _latest = Silence;
    private DispatcherTimer? _refresh;

    private int _player = 1;
    private double _levelDb = -90;
    private string _noteText = "–";
    private string _detailText = "";
    private bool _isVoiced;
    private bool _isCalibrating;
    private string _calibrationText = "";
    private double _latencyMs;
    private string _status = "";

    public MicSetupViewModel(MicrophoneCapture mic, LatencyCalibrationRunner calibration, ConfigManager configManager, AppConfig config,
        ILogger<MicSetupViewModel> logger, ILoggerFactory loggers)
    {
        _loggers = loggers;
        _mic = mic;
        _calibration = calibration;
        _configManager = configManager;
        _config = config;
        _logger = logger;
        _latencyMs = config.KaraokeMicLatencyMs;
        CalibrateCommand = new AsyncRelayCommand(CalibrateAsync, () => !IsCalibrating);
        _mic.SamplesCaptured += OnSamples;
        TwoMicAdapterCommand = new RelayCommand(UseTwoMicAdapter);
        Players = Enumerable.Range(1, MicAssignment.MaxPlayers).Select(p => new PlayerMicRow(this, p)).ToList();
    }

    private readonly ILoggerFactory _loggers;

    public List<MicDevice> Devices { get; private set; } = new();

    /// <summary>The channel choices, named for what they mean.</summary>
    public static IReadOnlyList<ChannelOption> ChannelOptions { get; } = new[]
    {
        new ChannelOption(MicChannel.Mix, "Both (one mic)"),
        new ChannelOption(MicChannel.Left, "Left (mic 1)"),
        new ChannelOption(MicChannel.Right, "Right (mic 2)"),
    };

    // ── Players ────────────────────────────────────────────────────────────

    /// <summary>One row per singer: on/off, device, channel, and a live level meter.</summary>
    public IReadOnlyList<PlayerMicRow> Players { get; private set; } = Array.Empty<PlayerMicRow>();

    /// <summary>The player whose mic the note readout, pitch trail and click test use.</summary>
    public int TestedPlayer
    {
        get => _player;
        set
        {
            if (_player == value) return;
            _player = value;
            foreach (var row in Players) row.RaisePropertyChanged(nameof(PlayerMicRow.IsTested));
            StartMonitoring();
        }
    }

    internal bool IsEnabled(int player) => player switch { 2 => _config.KaraokeMic2Enabled, 3 => _config.KaraokeMic3Enabled, _ => true };

    internal string DeviceIdOf(int player) => (player switch { 1 => _config.KaraokeMicDeviceId, 2 => _config.KaraokeMic2DeviceId, _ => _config.KaraokeMic3DeviceId }) ?? "";

    /// <summary>The player's device; an empty id is the Windows default, listed first.</summary>
    internal MicDevice? DeviceOf(int player) => Devices.FirstOrDefault(d => d.Id == DeviceIdOf(player)) ?? Devices.FirstOrDefault();

    internal MicChannel ChannelOf(int player) =>
        MicAssignment.Parse(player switch { 1 => _config.KaraokeMicChannel, 2 => _config.KaraokeMic2Channel, _ => _config.KaraokeMic3Channel });

    internal void SetEnabled(int player, bool enabled)
    {
        if (player == 1 || IsEnabled(player) == enabled) return;
        if (player == 2) _config.KaraokeMic2Enabled = enabled;
        else _config.KaraokeMic3Enabled = enabled;
        Changed(player);
    }

    internal void SetDevice(int player, string id)
    {
        if (id == DeviceIdOf(player)) return;
        switch (player)
        {
            case 1: _config.KaraokeMicDeviceId = id; break;
            case 2: _config.KaraokeMic2DeviceId = id; break;
            default: _config.KaraokeMic3DeviceId = id; break;
        }
        Changed(player);
    }

    internal void SetChannel(int player, MicChannel channel)
    {
        if (channel == ChannelOf(player)) return;
        switch (player)
        {
            case 1: _config.KaraokeMicChannel = channel.ToString(); break;
            case 2: _config.KaraokeMic2Channel = channel.ToString(); break;
            default: _config.KaraokeMic3Channel = channel.ToString(); break;
        }
        Changed(player);
    }

    /// <summary>A two-mic adapter (a SingStar USB dongle set to 2 channels): player 1 Left and player 2 Right on player 1's device.</summary>
    public ICommand TwoMicAdapterCommand { get; private set; } = null!;

    private void UseTwoMicAdapter()
    {
        _config.KaraokeMic2DeviceId = DeviceOf(1)?.Id ?? "";
        _config.KaraokeMicChannel = MicChannel.Left.ToString();
        _config.KaraokeMic2Channel = MicChannel.Right.ToString();
        _config.KaraokeMic2Enabled = true;
        Changed(1);
        Changed(2);
    }

    private void Changed(int player)
    {
        Save();
        Players.FirstOrDefault(r => r.Player == player)?.RaiseAll();
        if (player == _player) StartMonitoring();
        StartMeters();
    }

    private MicAssignment Current => new(_player, DeviceOf(_player)?.Id ?? "", ChannelOf(_player));

    // ── Level meters: every enabled player at once, so you can sing into a mic and see whose it is ──

    private readonly Dictionary<string, MicrophoneCapture> _meters = new();

    private void StartMeters()
    {
        StopMeters();
        if (IsCalibrating) return;
        foreach (var group in Players.Where(r => r.Enabled).GroupBy(r => DeviceOf(r.Player)?.Id ?? ""))
        {
            var capture = new MicrophoneCapture(_loggers.CreateLogger<MicrophoneCapture>());
            var meterClock = Stopwatch.StartNew();
            if (!capture.Start(() => meterClock.Elapsed.TotalMilliseconds, group.Key))
            {
                capture.Dispose();
                foreach (var row in group) row.DeviceChannels = 0;
                continue;
            }
            var rows = group.ToList();
            foreach (var row in rows) row.DeviceChannels = capture.Channels;
            float[] mono = Array.Empty<float>();
            capture.SamplesCaptured += block =>
            {
                if (mono.Length < block.Frames) mono = new float[block.Frames];
                foreach (var row in rows)
                {
                    int n = block.Extract(row.ChannelValue, mono);
                    float peak = 0;
                    for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(mono[i]));
                    row.ReportPeak(peak);
                }
            };
            _meters[group.Key] = capture;
        }
        UpdateWarnings();
        _refresh ??= new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Refresh());
        _refresh.Start();
    }

    private void StopMeters()
    {
        foreach (var capture in _meters.Values) capture.Dispose();
        _meters.Clear();
    }

    /// <summary>What could go wrong with each row: a mono device split into Left/Right, two singers on one mic.</summary>
    private void UpdateWarnings()
    {
        foreach (var row in Players)
        {
            string? warning = null;
            if (row.Enabled)
            {
                var channel = ChannelOf(row.Player);
                var device = DeviceOf(row.Player)?.Id ?? "";
                var twin = Players.FirstOrDefault(o => o.Player < row.Player && o.Enabled && (DeviceOf(o.Player)?.Id ?? "") == device
                    && (ChannelOf(o.Player) == channel || ChannelOf(o.Player) == MicChannel.Mix || channel == MicChannel.Mix));
                if (row.DeviceChannels == 1 && channel != MicChannel.Mix)
                    warning = "Windows gives this device one channel, so Left and Right are the same. For a two-mic adapter, set it to 2 channels in Windows Sound settings (Recording > the device > Properties > Advanced).";
                else if (twin is not null)
                    warning = $"Same microphone as player {twin.Player}: pick another device, or Left and Right of a two-mic adapter.";
            }
            row.Warning = warning;
        }
    }

    // ── Live readout ───────────────────────────────────────────────────────

    /// <summary>Input level, dBFS.</summary>
    public double LevelDb { get => _levelDb; private set => this.RaiseAndSetIfChanged(ref _levelDb, value); }

    /// <summary>0..1 over -70..0 dBFS, for the meter.</summary>
    public double LevelFraction => Math.Clamp((LevelDb + 70) / 70, 0, 1);

    public string NoteText { get => _noteText; private set => this.RaiseAndSetIfChanged(ref _noteText, value); }
    public string DetailText { get => _detailText; private set => this.RaiseAndSetIfChanged(ref _detailText, value); }
    public bool IsVoiced { get => _isVoiced; private set => this.RaiseAndSetIfChanged(ref _isVoiced, value); }

    public bool IsCalibrating
    {
        get => _isCalibrating;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isCalibrating, value);
            (CalibrateCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public string CalibrationText { get => _calibrationText; private set => this.RaiseAndSetIfChanged(ref _calibrationText, value); }

    /// <summary>Saved input latency, ms (shared by all players); editable by hand as well as by the click test.</summary>
    public double LatencyMs
    {
        get => _latencyMs;
        set
        {
            value = Math.Clamp(Math.Round(value), 0, 500);
            this.RaiseAndSetIfChanged(ref _latencyMs, value);
            _config.KaraokeMicLatencyMs = value;
            Save();
        }
    }

    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    public ICommand CalibrateCommand { get; }

    /// <summary>The pitch trail for the last <see cref="TrailSeconds"/>: (seconds ago, MIDI or null for silence).</summary>
    public IReadOnlyList<(double SecondsAgo, double? Midi)> Trail
    {
        get
        {
            lock (_sync)
            {
                double now = _clock.Elapsed.TotalMilliseconds;
                return _trail.Select(t => ((now - t.TimeMs) / 1000, t.Midi)).ToList();
            }
        }
    }

    /// <summary>Raised ~30 times a second while monitoring, after the readout properties update.</summary>
    public event Action? Refreshed;

    /// <summary>Called when the page is shown.</summary>
    public void Activate()
    {
        try
        {
            Devices = MicrophoneCapture.ListDevices().Select(d => new MicDevice(d.Id, d.Name)).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Listing microphones failed");
            Devices = new();
        }
        this.RaisePropertyChanged(nameof(Devices));
        foreach (var row in Players) row.RaiseAll();
        StartMonitoring();
        StartMeters();
    }

    /// <summary>Called when the page is hidden: releases the microphone.</summary>
    public void Deactivate()
    {
        _refresh?.Stop();
        _refresh = null;
        StopMeters();
        if (!IsCalibrating) _mic.Stop();
        lock (_sync) _stream = null;
    }

    private void Save() => _ = _configManager.SaveAsync(_config);

    private void StartMonitoring()
    {
        if (IsCalibrating) return;
        _clock.Restart();
        var current = Current;
        if (!_mic.Start(() => _clock.Elapsed.TotalMilliseconds, current.DeviceId))
        {
            Status = Devices.Count == 0 ? "No microphone found." : "Couldn't open this microphone.";
            return;
        }
        lock (_sync)
        {
            _trail.Clear();
            _monitoredChannel = current.Channel;
            _stream = new PitchStream(_mic.SampleRate, SingerSession.SilenceDb);
            _stream.Frame += OnFrame;
        }
        Status = $"Player {_player} listening: {_mic.DeviceName} ({_mic.SampleRate / 1000.0:0.#} kHz, {_mic.Channels} ch, {current.Channel})";
        _refresh ??= new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Refresh());
        _refresh.Start();
    }

    private void OnSamples(MicBlock block)
    {
        lock (_sync)
        {
            if (_stream is null) return;
            if (_mono.Length < block.Frames) _mono = new float[block.Frames];
            int count = block.Extract(_monitoredChannel, _mono);
            _stream.Push(_mono.AsSpan(0, count), block.TimeMs);
        }
    }

    private void OnFrame(double timeMs, PitchEstimate estimate)
    {
        // Called under _sync from OnSamples.
        _latest = estimate;
        _trail.Enqueue((timeMs, estimate.IsVoiced ? estimate.Midi : null));
        while (_trail.Count > 0 && timeMs - _trail.Peek().TimeMs > TrailSeconds * 1000) _trail.Dequeue();
    }

    private void Refresh()
    {
        foreach (var row in Players) row.UpdateLevel();
        PitchEstimate p;
        lock (_sync) p = _latest;
        LevelDb = p.LevelDb;
        this.RaisePropertyChanged(nameof(LevelFraction));
        IsVoiced = p.IsVoiced;
        if (p.IsVoiced)
        {
            NoteText = NoteNames.Name(p.Midi);
            double cents = NoteNames.Cents(p.Midi);
            DetailText = $"{p.Hz:0} Hz · {(cents >= 0 ? "+" : "")}{cents:0} cents · clarity {p.Clarity:0.00}";
        }
        else
        {
            NoteText = "–";
            DetailText = p.LevelDb < SingerSession.SilenceDb ? $"{p.LevelDb:0} dBFS: too quiet, below the silence gate" : $"{p.LevelDb:0} dBFS: no clear pitch";
        }
        Refreshed?.Invoke();
    }

    private async Task CalibrateAsync()
    {
        var mic = Current;
        Deactivate();
        IsCalibrating = true;
        CalibrationText = "Playing clicks… keep the room quiet; use speakers, not headphones.";
        try
        {
            var estimate = await _calibration.RunAsync(mic);
            if (estimate.IsReliable)
            {
                LatencyMs = estimate.LatencyMs;
                CalibrationText = $"Measured {estimate.LatencyMs:0} ms (±{estimate.SpreadMs:0} ms, {estimate.ClicksHeard}/{estimate.ClicksPlayed} clicks). Saved.";
            }
            else
            {
                CalibrationText = estimate.ClicksHeard == 0
                    ? "The microphone didn't hear the clicks. Turn the speakers up or move the mic closer. If that doesn't help, switch off "
                      + "\"Audio enhancements\" for this microphone in Windows Sound settings: its echo cancellation can filter out the clicks."
                    : $"Unreliable result ({estimate.ClicksHeard}/{estimate.ClicksPlayed} clicks, ±{estimate.SpreadMs:0} ms); nothing saved. Try again in a quieter room.";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Latency calibration failed");
            CalibrationText = "Calibration failed: " + ex.Message;
        }
        finally
        {
            IsCalibrating = false;
            StartMonitoring();
            StartMeters();
        }
    }

    public void Dispose()
    {
        _mic.SamplesCaptured -= OnSamples;
        Deactivate();
    }
}

/// <summary>A channel choice with a name that says what it is for.</summary>
public sealed record ChannelOption(MicChannel Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One singer's row in mic setup: on/off, device, channel, a live level meter and any warning.</summary>
public sealed class PlayerMicRow : ReactiveObject
{
    private readonly MicSetupViewModel _owner;
    private float _peak; // the loudest sample since the last UI update (capture thread)
    private double _level;
    private string? _warning;

    public PlayerMicRow(MicSetupViewModel owner, int player)
    {
        _owner = owner;
        Player = player;
    }

    public int Player { get; }
    public string Title => $"Player {Player}";
    public Avalonia.Media.IBrush Colour => new Avalonia.Media.SolidColorBrush(PlayerColours.Of(Player));

    /// <summary>Player 1 always sings; 2 and 3 can be switched off.</summary>
    public bool CanSwitchOff => Player > 1;

    public bool Enabled
    {
        get => _owner.IsEnabled(Player);
        set => _owner.SetEnabled(Player, value);
    }

    public List<MicDevice> Devices => _owner.Devices;

    public MicDevice? Device
    {
        get => _owner.DeviceOf(Player);
        set { if (value is not null) _owner.SetDevice(Player, value.Id); }
    }

    public IReadOnlyList<ChannelOption> Channels => MicSetupViewModel.ChannelOptions;

    public ChannelOption Channel
    {
        get => Channels.First(c => c.Value == ChannelValue);
        set { if (value is not null) _owner.SetChannel(Player, value.Value); }
    }

    internal MicChannel ChannelValue => _owner.ChannelOf(Player);

    /// <summary>This row's mic drives the note readout, the pitch trail and the click test below.</summary>
    public bool IsTested
    {
        get => _owner.TestedPlayer == Player;
        set { if (value) _owner.TestedPlayer = Player; }
    }

    /// <summary>The live input level, 0..1 over -60..0 dBFS.</summary>
    public double Level { get => _level; private set => this.RaiseAndSetIfChanged(ref _level, value); }

    /// <summary>How many channels Windows gives the device (0 = not open).</summary>
    internal int DeviceChannels { get; set; }

    public string? Warning
    {
        get => _warning;
        internal set
        {
            this.RaiseAndSetIfChanged(ref _warning, value);
            this.RaisePropertyChanged(nameof(HasWarning));
        }
    }

    public bool HasWarning => _warning is not null;

    internal void ReportPeak(float peak)
    {
        if (peak > _peak) _peak = peak;
    }

    /// <summary>UI thread: shows the loudest sample since the last update; falls back slowly, like a VU meter.</summary>
    internal void UpdateLevel()
    {
        float peak = _peak;
        _peak = 0;
        double db = peak > 0 ? 20 * Math.Log10(peak) : -90;
        double target = Enabled ? Math.Clamp((db + 60) / 60, 0, 1) : 0;
        Level = target >= Level ? target : Math.Max(target, Level - 0.04);
    }

    internal void RaiseAll()
    {
        foreach (var name in new[] { nameof(Enabled), nameof(Devices), nameof(Device), nameof(Channel), nameof(IsTested) })
            this.RaisePropertyChanged(name);
    }
}
