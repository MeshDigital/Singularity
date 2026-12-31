using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ReactiveUI;

namespace Singularity.ViewModels.Karaoke;

/// <summary>One choice for the colours behind the app: from the song, a ready-made gradient, or the user's own.</summary>
public sealed record ColourChoice(string Key, string Name, IBrush Swatch);

/// <summary>
/// The colours behind song select, the stage and the results. By default they come from the song: its cover, and its
/// music video while that plays. The user can pick a gradient instead; it then stays the same for every song, and also
/// tints the bands behind the notes and lyrics when a video fills the stage.
/// </summary>
public sealed class StageColours : ReactiveObject
{
    public const string FromSong = "Song", Own = "Own";
    private const double DefaultHue1 = 330, DefaultHue2 = 265;

    private static readonly (string Name, Color From, Color To)[] Ready =
    {
        ("Neon", Color.FromRgb(0xC2, 0x1F, 0x6E), Color.FromRgb(0x4A, 0x1F, 0xB8)),
        ("Sunset", Color.FromRgb(0xC4, 0x4A, 0x1C), Color.FromRgb(0x8C, 0x1B, 0x5E)),
        ("Ocean", Color.FromRgb(0x0F, 0x7F, 0x9E), Color.FromRgb(0x1B, 0x2F, 0x9C)),
        ("Aurora", Color.FromRgb(0x12, 0x8A, 0x5C), Color.FromRgb(0x4B, 0x2A, 0xA6)),
        ("Gold", Color.FromRgb(0xA8, 0x74, 0x12), Color.FromRgb(0x7A, 0x22, 0x22)),
        ("Midnight", Color.FromRgb(0x2A, 0x26, 0x3A), Color.FromRgb(0x12, 0x10, 0x1A)),
    };

    private readonly Action<string> _save;
    private string _key = FromSong;
    private double _hue1 = DefaultHue1, _hue2 = DefaultHue2;
    private int _saves;
    private (Color Top, Color Bottom)? _video, _videoTarget;
    private int _videoFrames;
    private IBrush? _afterVideo;

    /// <param name="saved">What <paramref name="save"/> was last given: "Song", a gradient's name, or "Own:hue:hue".</param>
    public StageColours(string? saved, Action<string> save)
    {
        _save = save;
        var parts = (saved ?? "").Split(':');
        if (parts[0] == Own)
        {
            _key = Own;
            _hue1 = HueOf(parts, 1, DefaultHue1);
            _hue2 = HueOf(parts, 2, DefaultHue2);
        }
        else if (Ready.Any(r => r.Name == parts[0])) _key = parts[0];

        Choices = Ready.Select(r => new ColourChoice(r.Name, r.Name, Gradient(r.From, r.To)))
            .Prepend(new ColourChoice(FromSong, "From the song or its video", Gradient(Color.FromRgb(0x5A, 0x55, 0x68), Color.FromRgb(0x2A, 0x26, 0x35))))
            .Append(new ColourChoice(Own, "My own two colours", Rainbow))
            .ToList();
    }

    private static double HueOf(string[] parts, int at, double otherwise) =>
        parts.Length > at && double.TryParse(parts[at], NumberStyles.Float, CultureInfo.InvariantCulture, out var hue) && hue is >= 0 and <= 360 ? hue : otherwise;

    public IReadOnlyList<ColourChoice> Choices { get; }

    public ColourChoice Selected
    {
        get => Choices.First(c => c.Key == _key);
        set
        {
            if (value is null || value.Key == _key) return; // a ComboBox sends null while its page closes
            _key = value.Key;
            Changed();
        }
    }

    public bool IsOwn => _key == Own;

    /// <summary>The user's own two colours, as hues of 0 to 360 degrees. How light they are is fixed, so text stays readable.</summary>
    public double Hue1 { get => _hue1; set { if (SetHue(ref _hue1, value)) Changed(); } }
    public double Hue2 { get => _hue2; set { if (SetHue(ref _hue2, value)) Changed(); } }

    private static bool SetHue(ref double hue, double value)
    {
        value = Math.Round(Math.Clamp(value, 0, 360));
        if (value == hue) return false;
        hue = value;
        return true;
    }

    /// <summary>The picked gradient's colours; null when they come from the song.</summary>
    public (Color From, Color To)? Picked => _key switch
    {
        FromSong => null,
        Own => (OfHue(_hue1), OfHue(_hue2)),
        _ => Ready.Where(r => r.Name == _key).Select(r => (r.From, r.To)).First(),
    };

    /// <summary>The picked gradient, over the cover's own colours; null when they come from the song.</summary>
    public IBrush? Background => Picked is { } p ? Gradient(p.From, p.To) : null;

    /// <summary>Behind the results: the picked gradient, or the colours the song's video ended on.</summary>
    public IBrush? ResultsBackground => Background ?? _afterVideo;

    /// <summary>The colours at the top and bottom of the stage while a video fills it; null for plain black.</summary>
    public (Color Top, Color Bottom)? OverVideo => Picked ?? _video;

    /// <summary>
    /// How strong the bands behind the notes and lyrics have to be over the video, 0.6 to 1: light over a dark scene, so
    /// the video stays visible, and full over a bright one, where white text would get lost.
    /// </summary>
    public double ShadeOverVideo
    {
        get
        {
            if (_video is not { } v) return 1;
            static double Light(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            return 0.6 + 0.4 * Math.Clamp((Math.Max(Light(v.Top), Light(v.Bottom)) - 0.35) / 0.4, 0, 1);
        }
    }

    private void Changed()
    {
        foreach (var name in new[] { nameof(Selected), nameof(IsOwn), nameof(Hue1), nameof(Hue2), nameof(Background), nameof(ResultsBackground) })
            this.RaisePropertyChanged(name);
        // A slider sends many values while it moves; only the one it rests on is saved.
        int save = ++_saves;
        var text = IsOwn ? string.Create(CultureInfo.InvariantCulture, $"{Own}:{_hue1:0}:{_hue2:0}") : _key;
        _ = Task.Delay(400).ContinueWith(_ => { if (save == _saves) _save(text); }, TaskScheduler.Default);
    }

    // ── The video's own colours ────────────────────────────────────────────

    /// <summary>Forgets the last song's video.</summary>
    public void StartSong()
    {
        _video = _videoTarget = null;
        _videoFrames = 0;
        SetAfterVideo(null);
    }

    /// <summary>Keeps the video's colours for the results screen.</summary>
    public void EndSong()
    {
        if (_video is { } v) SetAfterVideo(Gradient(Below(v.Top, 0.6), Below(v.Bottom, 0.6)));
    }

    private void SetAfterVideo(IBrush? brush)
    {
        _afterVideo = brush;
        this.RaisePropertyChanged(nameof(ResultsBackground));
    }

    /// <summary>
    /// Follows the video: every tenth frame a sparse sample of its top and bottom half gives the colours to move
    /// towards, and every frame moves a little, so a cut to another scene fades over instead of flashing.
    /// </summary>
    /// <param name="bgra">The frame's pixels, four bytes each, row by row.</param>
    public void Follow(byte[] bgra, int width, int height)
    {
        if (_videoFrames++ % 10 == 0) _videoTarget = (Average(bgra, width, 0, height / 2), Average(bgra, width, height / 2, height));
        if (_videoTarget is not { } target) return;
        _video = _video is { } now ? (Towards(now.Top, target.Top), Towards(now.Bottom, target.Bottom)) : target;
    }

    private static Color Towards(Color from, Color to)
    {
        // At least one step, or rounding would stop it short of the target.
        static byte Step(byte a, byte b) => (byte)(a + (Math.Abs(b - a) < 17 ? Math.Sign(b - a) : (b - a) * 0.06));
        return Color.FromRgb(Step(from.R, to.R), Step(from.G, to.G), Step(from.B, to.B));
    }

    /// <summary>The average colour of some rows; vivid pixels count for more, or most scenes would come out grey.</summary>
    private static Color Average(byte[] bgra, int width, int fromRow, int toRow)
    {
        double r = 0, g = 0, b = 0, total = 0;
        int step = Math.Max(1, width / 40);
        for (int y = fromRow; y < toRow; y += step)
            for (int x = 0; x < width; x += step)
            {
                int i = (y * width + x) * 4;
                if (i + 2 >= bgra.Length) break;
                double weight = 8 + Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2])) - Math.Min(bgra[i], Math.Min(bgra[i + 1], bgra[i + 2]));
                b += bgra[i] * weight;
                g += bgra[i + 1] * weight;
                r += bgra[i + 2] * weight;
                total += weight;
            }
        return total > 0 ? Color.FromRgb((byte)(r / total), (byte)(g / total), (byte)(b / total)) : Colors.Black;
    }

    // ── Colours ────────────────────────────────────────────────────────────

    /// <summary>A colour as dark as a band behind white text has to be, whatever it started as.</summary>
    public static Color Deep(Color colour)
    {
        var hsv = Below(colour, 0.26).ToHsv();
        return new HsvColor(1, hsv.H, Math.Min(hsv.S, 0.85), hsv.V).ToRgb();
    }

    private static Color Below(Color colour, double value)
    {
        var hsv = colour.ToHsv();
        return new HsvColor(1, hsv.H, hsv.S, Math.Min(hsv.V, value)).ToRgb();
    }

    private static Color OfHue(double hue) => new HsvColor(1, hue % 360, 0.82, 0.68).ToRgb();

    private static IBrush Gradient(Color from, Color to) => new ImmutableLinearGradientBrush(
        new[] { new ImmutableGradientStop(0, from), new ImmutableGradientStop(1, to) },
        startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(1, 1, RelativeUnit.Relative));

    /// <summary>Every hue from left to right, to go with the hue sliders.</summary>
    public static IBrush Rainbow { get; } = new ImmutableLinearGradientBrush(
        Enumerable.Range(0, 13).Select(i => new ImmutableGradientStop(i / 12.0, OfHue(i * 30))).ToArray(),
        startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(1, 0, RelativeUnit.Relative));
}
