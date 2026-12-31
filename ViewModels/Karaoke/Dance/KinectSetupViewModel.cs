using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using ReactiveUI;
using Singularity.Karaoke.Dance;
using Singularity.Services.Karaoke.Dance;
using Singularity.Views;

namespace Singularity.ViewModels.Karaoke.Dance;

/// <summary>One line of the Kinect check as the page shows it.</summary>
public sealed class KinectCheckRow(KinectCheck check)
{
    public string Name => check.Name;
    public string Found => check.Found;
    public string? Fix => check.Fix;
    public bool HasFix => check.Fix is not null;
    public string? Link => check.Link;
    public bool HasLink => check.Link is not null;
    public string LinkText => check.Link == KinectCheckup.SoundSettings ? "Open the recording devices" : "Open Microsoft's download page";
    public string Mark => check.Result switch { CheckResult.Good => "✓", CheckResult.Problem => "!", CheckResult.Busy => "…", _ => "–" };
    public string Colour => check.Result switch { CheckResult.Good => "#5BD68A", CheckResult.Problem => "#FFB347", CheckResult.Busy => "#99BBDD", _ => "#8888AA" };
}

/// <summary>
/// The Kinect check on the microphone page: whether the software, connection, port and driver are right, and a live view
/// of whom the Kinect sees and whom it takes for a singer. The Kinect only wakes up when the check is started here.
/// </summary>
public sealed class KinectSetupViewModel : ReactiveObject, IDisposable
{
    private readonly DancerService _dancers;
    private readonly Func<KinectFacts> _read;
    private DispatcherTimer? _refresh;
    private KinectFacts? _facts;
    private bool _reading;
    private int _ticks, _dropouts;
    private bool _wasWatching;
    private IReadOnlyList<KinectCheck> _checks = Array.Empty<KinectCheck>();

    public KinectSetupViewModel(DancerService dancers) : this(dancers, KinectHardware.Read) { }

    internal KinectSetupViewModel(DancerService dancers, Func<KinectFacts> read)
    {
        (_dancers, _read) = (dancers, read);
        ToggleCommand = new RelayCommand(() => { if (IsRunning) Stop(); else Start(); });
        OpenLinkCommand = new RelayCommand<string>(url =>
        {
            if (url == KinectCheckup.SoundSettings) Process.Start("control.exe", "mmsys.cpl,,1");
            else if (url is not null) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        });
    }

    public ICommand ToggleCommand { get; }
    public ICommand OpenLinkCommand { get; }

    public bool IsRunning => _refresh is not null;
    public string ToggleText => IsRunning ? "Stop the check" : "Check the Kinect";
    public IReadOnlyList<KinectCheckRow> Rows { get; private set; } = Array.Empty<KinectCheckRow>();

    /// <summary>Everyone the Kinect sees now, for the live view; changes many times a second.</summary>
    public IReadOnlyList<SeenPerson> People { get; private set; } = Array.Empty<SeenPerson>();

    public string Summary => _checks.Count == 0 ? "Checks the software, the connection, the USB port and the driver, then shows whom the Kinect sees."
        : _checks.FirstOrDefault(c => c.Result == CheckResult.Problem) is { } first ? $"Not ready yet. Start with: {first.Name.ToLowerInvariant()}."
        : _checks[^1].Result == CheckResult.Good ? "Everything works." : "Checking…";

    private void Start()
    {
        _dancers.SetSetupOpen(true);
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(66), DispatcherPriority.Background, (_, _) => Tick());
        _refresh.Start();
        (_ticks, _dropouts, _wasWatching) = (0, 0, false);
        Tick();
        this.RaisePropertyChanged(nameof(IsRunning));
        this.RaisePropertyChanged(nameof(ToggleText));
    }

    /// <summary>Also when the page is left. What was found stays on the page.</summary>
    public void Stop()
    {
        if (_refresh is null) return;
        _refresh.Stop();
        _refresh = null;
        _dancers.SetSetupOpen(false);
        People = Array.Empty<SeenPerson>();
        foreach (var name in new[] { nameof(IsRunning), nameof(ToggleText), nameof(People) }) this.RaisePropertyChanged(name);
    }

    private void Tick()
    {
        bool watching = _dancers.Sensor == BodySourceState.Watching;
        if (_wasWatching && !watching) _dropouts++;
        _wasWatching = watching;
        People = _dancers.People;
        this.RaisePropertyChanged(nameof(People));
        if (_ticks++ % 8 != 0) return;       // the text twice a second
        if (_ticks % 32 == 1) _ = ReadAsync(); // Windows every two seconds: plugging in or out shows by itself
        Show();
    }

    private async Task ReadAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            _facts = await Task.Run(_read);
            if (IsRunning) Show();
        }
        finally
        {
            _reading = false;
        }
    }

    private void Show()
    {
        if (_facts is null) return;
        var checks = KinectCheckup.Evaluate(_facts, _dancers.Sensor, _dancers.FramesPerSecond, _dancers.PeopleSeen, _dropouts);
        if (checks.SequenceEqual(_checks)) return; // or buttons would be replaced while they are clicked
        _checks = checks;
        Rows = checks.Select(c => new KinectCheckRow(c)).ToList();
        this.RaisePropertyChanged(nameof(Rows));
        this.RaisePropertyChanged(nameof(Summary));
    }

    /// <summary>A click on someone in the live view: a singer isn't one after all, anyone else is.</summary>
    public void Toggle(SeenPerson person) => _dancers.SetSinger(person.Body.Id, person.Role != PersonRole.Singer);

    public void Dispose() => Stop();
}
