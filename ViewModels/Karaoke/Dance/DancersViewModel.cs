using System;
using Avalonia.Threading;
using ReactiveUI;
using Singularity.Karaoke.Dance;
using Singularity.Services.Karaoke.Dance;

namespace Singularity.ViewModels.Karaoke.Dance;

/// <summary>The dancer menu in song select: how many dancers each singer has, and whether the Kinect sees people.</summary>
public sealed class DancersViewModel : ReactiveObject, IDisposable
{
    private readonly DancerService _dancers;
    private DispatcherTimer? _refresh;

    public DancersViewModel(DancerService dancers) => _dancers = dancers;

    public string[] Options { get; } = { "Off", "1 per singer", "2 per singer", "3 per singer" };

    public string Selected
    {
        get => Options[_dancers.PerSinger];
        set
        {
            int index = Array.IndexOf(Options, value);
            if (index < 0 || index == _dancers.PerSinger) return;
            _dancers.PerSinger = index;
            if (_refresh is not null) _dancers.SetMenuOpen(true); // switched on: wake the sensor
            Refresh();
        }
    }

    public bool SingersOutOfView
    {
        get => _dancers.SingersOutOfView;
        set
        {
            _dancers.SingersOutOfView = value;
            Refresh();
        }
    }

    /// <summary>In the order of <see cref="DancerPlace"/>.</summary>
    public string[] Places { get; } = { "Left and right, over the video", "Large, behind the notes", "In a panel on the right" };

    public int Place { get => (int)_dancers.Place; set { if (value >= 0) _dancers.Place = (DancerPlace)value; } }

    /// <summary>In the order of <see cref="DancerLook"/>.</summary>
    public string[] Looks { get; } = { "In costume", "Neon", "Shadow" };

    public int Look { get => (int)_dancers.Look; set { if (value >= 0) _dancers.Look = (DancerLook)value; } }

    /// <summary>Record someone's own dance in the next song.</summary>
    public bool RecordNext { get => _dancers.RecordNext; set => _dancers.RecordNext = value; }

    public bool IsOn => _dancers.PerSinger > 0;

    /// <summary>What the button says.</summary>
    public string ButtonText => IsOn ? $"Dancers: {Math.Min(_dancers.PerSinger, _dancers.Limit)} each" : "Dancers: off";

    public bool HasLimit => _dancers.PerSinger > _dancers.Limit;

    /// <summary>Why there will be fewer than chosen.</summary>
    public string LimitText => $"The Kinect follows {DancerLineup.SensorLimit} people at most, so with {_dancers.Singers} singers"
        + $"{(SingersOutOfView ? "" : " in its view")} each gets {_dancers.Limit}.";

    public string SensorText => !IsOn ? "" : _dancers.Sensor switch
    {
        BodySourceState.Watching => _dancers.PeopleSeen switch
        {
            0 => "Kinect ready. It sees nobody yet: stand 2 to 4 metres in front of it.",
            1 => "Kinect ready. It sees 1 person.",
            var n => $"Kinect ready. It sees {n} people.",
        },
        BodySourceState.Starting => "Starting the Kinect…",
        BodySourceState.NoSensor => "No Kinect found. Check its power supply and the USB 3 cable.",
        BodySourceState.NotInstalled => "The Kinect for Windows 2.0 runtime from Microsoft isn't installed.",
        BodySourceState.Failed => "The Kinect stopped. Unplug it and plug it in again.",
        _ => "",
    };

    public void Opened()
    {
        _dancers.SetMenuOpen(true);
        _refresh ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => this.RaisePropertyChanged(nameof(SensorText)));
        _refresh.Start();
        Refresh();
    }

    public void Closed()
    {
        _refresh?.Stop();
        _refresh = null;
        _dancers.SetMenuOpen(false);
    }

    public void Dispose() => Closed();

    /// <summary>The number of singers can change on the Microphone page.</summary>
    public void Refresh()
    {
        foreach (var name in new[] { nameof(Selected), nameof(IsOn), nameof(ButtonText), nameof(HasLimit), nameof(LimitText), nameof(SensorText), nameof(SingersOutOfView), nameof(RecordNext) })
            this.RaisePropertyChanged(name);
    }
}
