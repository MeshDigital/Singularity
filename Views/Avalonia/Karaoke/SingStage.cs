using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Display;
using Singularity.Karaoke.Scoring;
using Singularity.ViewModels.Karaoke;

namespace Singularity.Views.Avalonia.Karaoke;

/// <summary>
/// Draws the sing screen. With one singer: a note lane in the upper half and the lyrics below it.
/// With two: player 1's lane and lyrics in the top third, player 2's in the bottom third, and the
/// video visible between them. With three, the singers of one part share a lane: on a solo song one
/// lane with the line and the next one below it, on a duet a lane per part. In a shared lane each
/// note fills in as one stripe per singer. Each player gets their own colour, score, pitch marker
/// and line ratings. The stage redraws once per display refresh (TopLevel.RequestAnimationFrame) from the
/// view model's snapshot. Every position derives from the audio device clock in that snapshot, so a
/// late frame shows the right moment instead of drifting.
///
/// Pitch uses one scale for the whole song (see <see cref="NoteLaneLayout"/>): between lines the view glides
/// to the new line's centre instead of jumping. The singer's pitch is folded to the octave of the note being
/// sung and steadied by a <see cref="PitchSmoother"/> before it is drawn.
///
/// The look: the lane is a dark band across the whole stage that fades out above and below, so the video stays one
/// picture; faint pitch guides; notes with a gradient and a lit top edge, golden
/// notes glowing; sung parts filled in the singer's colour with a glow; the singer's pitch as a glowing
/// dot trailing the last beats; lyrics outlined so they read over any video; line ratings that pop up
/// and fade; a score that counts up; and a thin song progress bar. Scores and lyrics use the display face, whose
/// narrow letters let a long line stay large.
///
/// The top left of each lane, right of the singer's name, is kept free for that singer's background dancers.
/// </summary>
public sealed class SingStage : Control
{
    internal static readonly FontFamily Display = new("avares://Singularity/assets/fonts#Barlow Condensed, avares://Avalonia.Fonts.Inter/Assets#Inter");
    private static readonly Typeface Font = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface BoldFont = new(Display, FontStyle.Normal, FontWeight.Bold);

    private static readonly Color Dark = Color.FromRgb(8, 7, 11);

    /// <summary>The band behind the notes, and the shade under the lyrics towards the bottom edge.</summary>
    private readonly Shade _lane = new((0, 0), (0.14, 170), (0.86, 170), (1, 0)), _lowerLane = new((0, 0), (0.14, 170), (0.86, 170), (1, 0)),
        _lyrics = new((0, 0), (0.4, 120), (1, 215));

    /// <summary>A top-to-bottom fade: (where, how dark). The brush is kept until the colour changes.</summary>
    private sealed class Shade(params (double At, byte Alpha)[] stops)
    {
        private (Color, double) _made;
        private IBrush? _brush;

        public IBrush Of(Color colour, double strength)
        {
            if (_brush is not null && _made == (colour, strength)) return _brush;
            var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
            foreach (var (at, alpha) in stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * strength), colour.R, colour.G, colour.B), at));
            _made = (colour, strength);
            return _brush = brush.ToImmutable();
        }
    }

    // Over a video the bands take its colours, or the ones the user picked; over a backdrop, which has its own, black.
    private Color _laneColour = Dark, _lyricsColour = Dark;

    private double _shade = 1; // a synced music video is worth seeing, so the bands are lighter over it

    private static readonly IPen GuidePen = new Pen(new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)), 1);
    private static readonly IBrush NoteBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(120, 255, 255, 255), 0), new GradientStop(Color.FromArgb(60, 200, 210, 230), 1) },
    };
    private static readonly IBrush GoldenBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(200, 255, 222, 110), 0), new GradientStop(Color.FromArgb(150, 230, 160, 20), 1) },
    };
    private static readonly IPen NoteEdge = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
    private static readonly IPen FreestylePen = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1.5, DashStyle.Dash);
    private static readonly IBrush Unsung = Brushes.White;
    private static readonly IBrush Outline = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
    private static readonly IBrush VideoShade = new SolidColorBrush(Color.FromArgb(64, 0, 0, 0));
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(185, 225, 228, 235));
    private static readonly IBrush PartySoon = new SolidColorBrush(Color.FromRgb(255, 200, 90));
    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));

    private static Color ColourOf(int player) => PlayerColours.Of(player);

    private static readonly IBrush[] PlayerBrushes = { new ImmutableSolidColorBrush(PlayerColours.Of(1)), new ImmutableSolidColorBrush(PlayerColours.Of(2)), new ImmutableSolidColorBrush(PlayerColours.Of(3)) };
    private static IBrush BrushOf(int player) => PlayerBrushes[(player - 1) % PlayerBrushes.Length];
    private static readonly IBrush JukeboxBrush = new ImmutableSolidColorBrush(Color.FromRgb(255, 92, 151));

    /// <summary>The lyric wipe in a lane several singers share: no one singer's colour.</summary>
    private static readonly IBrush SharedLyricBrush = new ImmutableSolidColorBrush(Color.FromRgb(255, 225, 140));

    private bool _attached;

    /// <summary>The share of the width kept free at either side of the notes and words, with the video showing (background dancers).</summary>
    public double SideRoom { get; set; }

    /// <summary>Draws between the video and the notes, on the whole stage.</summary>
    public Action<DrawingContext, Size>? Behind { get; set; }

    /// <summary>There is a lane at the top and one at the bottom, instead of one lane.</summary>
    public bool HasTwoLanes => _frame is { Players: { Count: > 1 } players } && (players.Count == 2 || players.Any(p => p.Voice != players[0].Voice));

    /// <summary>Per player: the recent pitch readings (beat, MIDI) for the trail, and the score as shown (counting up).</summary>
    private readonly Dictionary<int, List<(double Beat, double Midi)>> _trails = new();
    private readonly Dictionary<int, double> _shownScores = new();
    private readonly Dictionary<int, PitchSmoother> _smoothers = new();
    private readonly Dictionary<int, Glide> _glides = new();

    /// <summary>How long the view takes to move to a new line's pitch centre.</summary>
    private const double GlideMs = 400;

    /// <summary>The lane's pitch centre moving smoothly from one line's centre to the next (ease in and out).</summary>
    private sealed class Glide
    {
        private double _from, _to;
        private long _start;

        public Glide(double centre) => _from = _to = centre;

        public double At(double target, long nowMs)
        {
            if (target != _to)
            {
                _from = At(_to, nowMs);
                _to = target;
                _start = nowMs;
            }
            double t = Math.Clamp((nowMs - _start) / GlideMs, 0, 1);
            double eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            return _from + (_to - _from) * eased;
        }
    }

    /// <summary>The pitch centre to draw a player's lane at this frame.</summary>
    private double CentreFor(int player, NoteLaneLayout layout)
    {
        long now = Environment.TickCount64;
        if (!_glides.TryGetValue(player, out var glide)) _glides[player] = glide = new Glide(layout.Centre);
        return glide.At(layout.Centre, now);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>The frame to draw, taken before the render pass.</summary>
    private StageSnapshot? _frame;

    /// <summary>A fixed frame to draw instead of the song being played (tests and pictures).</summary>
    internal StageSnapshot? Still { get; set; }

    // The view model is advanced here, before the render pass, never inside Render: Tick updates bound
    // properties (live scores, results), and changing a bound control while Avalonia renders throws
    // "Visual was invalidated during the render pass".
    private void RequestFrame() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
    {
        if (!_attached) return;
        _frame = Still ?? (DataContext as SingViewModel)?.Tick();
        if (_frame is { } f) Remember(f);
        InvalidateVisual();
        RequestFrame();
    });

    /// <summary>Keeps the pitch trail and the counting score between frames.</summary>
    private void Remember(StageSnapshot s)
    {
        foreach (var p in s.Players)
        {
            if (!_trails.TryGetValue(p.Player, out var trail)) _trails[p.Player] = trail = new();
            if (trail.Count > 0 && s.Beat < trail[^1].Beat - 1) trail.Clear(); // restarted or seeked back
            if (!_smoothers.TryGetValue(p.Player, out var smoother)) _smoothers[p.Player] = smoother = new PitchSmoother();
            if (p.Pitch is { } r && Math.Abs(r.Beat - s.Beat) < 2 && (trail.Count == 0 || r.Beat > trail[^1].Beat))
            {
                // Folded to the note being sung, then steadied: what the dot and trail show.
                double? folded = r.Pitch.IsVoiced && p.Lane is { } lane ? lane.FoldToTarget(r.Pitch.Midi, r.Beat) : null;
                if (smoother.Add(folded) is { } smooth) trail.Add((r.Beat, smooth));
            }
            else if (p.Pitch is null) smoother.Reset();
            trail.RemoveAll(t => t.Beat < s.Beat - TrailBeats);

            double shown = _shownScores.GetValueOrDefault(p.Player);
            shown = p.Score < shown ? p.Score : shown + (p.Score - shown) * 0.12; // ease towards the score; drop at once on restart
            if (Math.Abs(p.Score - shown) < 1) shown = p.Score;
            _shownScores[p.Player] = shown;
        }
    }

    /// <summary>How many beats of the singer's pitch stay visible behind the cursor.</summary>
    private const double TrailBeats = 6;

    public override void Render(DrawingContext ctx)
    {
        if (DataContext is not SingViewModel vm || _frame is not { } s) return;
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 100 || h < 100) return;

        (_laneColour, _lyricsColour) = s.Video is not null && vm.Colours.OverVideo is { } c
            ? (StageColours.Deep(c.Top), StageColours.Deep(c.Bottom)) : (Dark, Dark);
        _shade = s.Video is not null && !s.VideoAmbient ? vm.Colours.ShadeOverVideo : 1;
        if (s.Video is { } video) DrawVideo(ctx, video, w, h, s.VideoAmbient);

        // Everything scales with the stage height (so a 1080p or 4K projector gets proportionally large,
        // sharp text) and with the user's text size; minimums keep it readable in a small window.
        double k = s.TextScale;
        if (s.Jukebox)
        {
            // Listening, not singing: just the lyrics, a little larger, and a label.
            ctx.DrawRectangle(_lyrics.Of(_lyricsColour, _shade), null, new Rect(0, h * 0.58, w, h * 0.42));
            if (s.Players.Count > 0)
                DrawLyrics(ctx, w, s.Players[0].Lyrics, h * 0.70, h * 0.70 + h * 0.095 * k + 12, Math.Max(20, h * 0.08 * k), JukeboxBrush);
            DrawOutlinedText(ctx, "Jukebox", Math.Max(14, h * 0.022), Dim, TopCorner(w), alignRight: vm.IsOnProjector, center: !vm.IsOnProjector, bold: true);
            DrawSongProgress(ctx, s, w, h);
            return;
        }
        Behind?.Invoke(ctx, new Size(w, h));
        using (ctx.PushTransform(Matrix.CreateTranslation(w * SideRoom, 0)))
            DrawSingers(ctx, s, w * (1 - 2 * SideRoom), h, k);

        // Party mode: when the next song comes, brighter in the last ten seconds.
        if (s.PartyLeftMs is { } left)
        {
            int secs = (int)Math.Ceiling(left / 1000);
            DrawOutlinedText(ctx, $"Party · next song in {secs / 60}:{secs % 60:00}", Math.Max(14, h * 0.022), secs <= 10 ? PartySoon : Dim,
                TopCorner(w), alignRight: vm.IsOnProjector, center: !vm.IsOnProjector, bold: true);
        }

        DrawSongProgress(ctx, s, w, h);
    }

    /// <summary>
    /// Where a note about the mode goes. In the window the song's name is at the top right, so it goes in the middle;
    /// the projector has the name in the middle.
    /// </summary>
    private Point TopCorner(double w) => (DataContext as SingViewModel)?.IsOnProjector == true ? new Point(w - 24, 18) : new Point(w / 2, 18);

    private void DrawSingers(DrawingContext ctx, StageSnapshot s, double w, double h, double k)
    {
        if (s.Players.Count >= 3)
        {
            // Three singers: the singers of one part share its lane.
            var parts = s.Players.GroupBy(p => p.Voice).OrderBy(g => g.Key).Select(g => (IReadOnlyList<PlayerSnapshot>)g.ToList()).ToList();
            if (parts.Count == 1)
            {
                ctx.DrawRectangle(_lyrics.Of(_lyricsColour, _shade), null, Across(w, h * 0.60, h * 0.40));
                DrawSharedLane(ctx, s, parts[0], new Rect(w * 0.04, h * 0.08, w * 0.92, h * 0.52), lyricsY: h * 0.68, nextY: h * 0.68 + h * 0.092 * k + 8,
                    lyricSize: Math.Max(20, h * 0.078 * k), w, h, k);
            }
            else
            {
                double lyricSize = Math.Max(16, h * 0.055 * k);
                DrawSharedLane(ctx, s, parts[0], new Rect(w * 0.04, h * 0.05, w * 0.92, h * 0.27), lyricsY: h * 0.32, nextY: null, lyricSize, w, h, k);
                DrawSharedLane(ctx, s, parts[1], new Rect(w * 0.04, h * 0.60, w * 0.92, h * 0.27), lyricsY: h * 0.87, nextY: null, lyricSize, w, h, k);
            }
        }
        else if (s.Players.Count == 1)
        {
            ctx.DrawRectangle(_lyrics.Of(_lyricsColour, _shade), null, Across(w, h * 0.60, h * 0.40));
            DrawPlayer(ctx, s, s.Players[0], new Rect(w * 0.04, h * 0.08, w * 0.92, h * 0.52), lyricsY: h * 0.68, nextY: h * 0.68 + h * 0.092 * k + 8,
                lyricSize: Math.Max(20, h * 0.078 * k), w, h, k, showName: false);
        }
        else
        {
            // Two singers: lanes at the top and bottom, video visible between them.
            double lyricSize = Math.Max(16, h * 0.055 * k);
            DrawPlayer(ctx, s, s.Players[0], new Rect(w * 0.04, h * 0.05, w * 0.92, h * 0.27), lyricsY: h * 0.32, nextY: null, lyricSize, w, h, k, showName: true);
            DrawPlayer(ctx, s, s.Players[1], new Rect(w * 0.04, h * 0.60, w * 0.92, h * 0.27), lyricsY: h * 0.87, nextY: null, lyricSize, w, h, k, showName: true);
        }
    }

    private void DrawPlayer(DrawingContext ctx, StageSnapshot s, PlayerSnapshot p, Rect lane, double lyricsY, double? nextY,
        double lyricSize, double w, double h, double k, bool showName)
    {
        var colour = ColourOf(p.Player);
        var colourBrush = BrushOf(p.Player);
        DrawBand(ctx, lane, h, w, lower: p.Player == 2, underLyrics: nextY is null);
        double scoreSize = Math.Max(26, h * (showName ? 0.062 : 0.085) * k), ratingSize = Math.Max(20, h * 0.042 * k);
        // The notes stop short of the score, so a high note coming in never runs through the number.
        var notes = lane.WithWidth(lane.Width - Math.Min(lane.Width * 0.3, scoreSize * 2.7));
        if (p.Lane is { } layout) DrawLane(ctx, notes, layout, CentreFor(p.Player, layout), s.Beat, new[] { p }, k);

        int shownScore = (int)Math.Round(_shownScores.GetValueOrDefault(p.Player, p.Score));
        DrawOutlinedText(ctx, $"{shownScore:N0}", scoreSize, showName ? colourBrush : Brushes.White, new Point(lane.Right - 18, lane.Top - scoreSize * 0.05), alignRight: true, bold: true);
        if (showName) DrawOutlinedText(ctx, $"P{p.Player}", scoreSize, colourBrush, new Point(lane.Left + 18, lane.Top - scoreSize * 0.05), bold: true);

        if (p.LastLine is { } line && p.LastLineAgeBeats is >= 0 and < RatingBeats)
            DrawRating(ctx, line.Rating, p.LastLineAgeBeats, ratingSize, new Point(lane.Right - 18, lane.Top + scoreSize * 1.1));

        if (LaneNote(s, p) is { } note)
            DrawOutlinedText(ctx, note, Math.Max(13, h * 0.02 * k), Dim, new Point(lane.Center.X, lane.Top + 10), center: true);

        DrawLyrics(ctx, w, p.Lyrics, lyricsY, nextY, lyricSize, colourBrush, s.MsPerBeat);
        DrawMicLevel(ctx, p, new Point(lane.Right - 160, lane.Bottom + 8));
    }

    /// <summary>
    /// The band behind a lane, and under its lyrics when those have no shade of their own. It crosses the whole stage,
    /// also beside dancers, so it never ends in a hard edge.
    /// </summary>
    private void DrawBand(DrawingContext ctx, Rect lane, double h, double w, bool lower, bool underLyrics) =>
        ctx.DrawRectangle(lower ? _lowerLane.Of(_lyricsColour, _shade) : _lane.Of(_laneColour, _shade), null,
            Across(w, lane.Top - h * 0.03, lane.Height + h * (underLyrics ? 0.13 : 0.06)));

    /// <summary>A strip over the whole stage, seen from the part the singers are drawn in (<see cref="SideRoom"/>).</summary>
    private Rect Across(double w, double y, double height)
    {
        double side = SideRoom < 0.5 ? w * SideRoom / (1 - 2 * SideRoom) : 0;
        return new Rect(-side, y, w + 2 * side, height);
    }

    /// <summary>
    /// A lane the singers of one part share: the part's notes once, every singer's sung stripes and pitch dot, their
    /// scores stacked at the top right (each with its line rating beside it), and the part's lyrics once.
    /// </summary>
    private void DrawSharedLane(DrawingContext ctx, StageSnapshot s, IReadOnlyList<PlayerSnapshot> singers, Rect lane, double lyricsY, double? nextY,
        double lyricSize, double w, double h, double k)
    {
        var first = singers[0];
        DrawBand(ctx, lane, h, w, lower: lane.Top > h * 0.4, underLyrics: nextY is null);

        // Each singer's score with their line rating under it, stacked right of the notes.
        double scoreSize = Math.Max(20, Math.Min(h * 0.054 * k, lane.Height / singers.Count * 0.5)), ratingSize = scoreSize * 0.68, row = scoreSize * 1.95;
        var labels = singers.Select(p => $"P{p.Player}  {(int)Math.Round(_shownScores.GetValueOrDefault(p.Player, p.Score)):N0}").ToList();
        double labelWidth = Math.Max(scoreSize * 3.6, labels.Max(l => Text(l, scoreSize, Brushes.White, BoldFont).Width));
        var notes = lane.WithWidth(lane.Width - Math.Min(lane.Width * 0.35, labelWidth + 24));
        if (first.Lane is { } layout) DrawLane(ctx, notes, layout, CentreFor(first.Player, layout), s.Beat, singers, k);
        for (int i = 0; i < singers.Count; i++)
        {
            var p = singers[i];
            double y = lane.Top + i * row;
            DrawOutlinedText(ctx, labels[i], scoreSize, BrushOf(p.Player), new Point(lane.Right - 18, y), alignRight: true, bold: true);
            if (p.LastLine is { } line && p.LastLineAgeBeats is >= 0 and < RatingBeats)
                DrawRating(ctx, line.Rating, p.LastLineAgeBeats, ratingSize, new Point(lane.Right - 18, y + scoreSize * 1.1));
        }

        if (LaneNote(s, first) is { } note)
            DrawOutlinedText(ctx, note, Math.Max(13, h * 0.02 * k), Dim, new Point(lane.Center.X, lane.Top + 10), center: true);

        DrawLyrics(ctx, w, first.Lyrics, lyricsY, nextY, lyricSize, singers.Count == 1 ? BrushOf(first.Player) : SharedLyricBrush, s.MsPerBeat);
        for (int i = 0; i < singers.Count; i++)
            DrawMicLevel(ctx, singers[i], new Point(lane.Right - 160 - (singers.Count - 1 - i) * 176, lane.Bottom + 8)); // P1 first, left to right
    }

    /// <summary>
    /// The music video as the bottom layer, filling the stage, dimmed so notes and lyrics stay readable.
    /// A video that isn't synced to the song is only scenery: much dimmer, with a dark vignette, so
    /// lips that don't match the words don't catch the eye.
    /// </summary>
    private static void DrawVideo(DrawingContext ctx, IImage video, double w, double h, bool ambient)
    {
        var size = video.Size;
        double scale = Math.Max(w / size.Width, h / size.Height);
        var dest = new Rect((w - size.Width * scale) / 2, (h - size.Height * scale) / 2, size.Width * scale, size.Height * scale);
        if (ambient)
        {
            using (ctx.PushOpacity(AmbientVideoOpacity)) ctx.DrawImage(video, new Rect(size), dest);
            ctx.DrawRectangle(Vignette, null, new Rect(0, 0, w, h));
            return;
        }
        ctx.DrawImage(video, new Rect(size), dest);
        ctx.DrawRectangle(VideoShade, null, new Rect(0, 0, w, h));
    }

    private const double AmbientVideoOpacity = 0.38;

    private static readonly IBrush Vignette = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45), new GradientStop(Color.FromArgb(215, 0, 0, 0), 1.0) },
    };

    /// <summary>
    /// A lane: pitch guides, the line's notes, what each singer sang, the cursor, and each singer's pitch. One singer's
    /// sung parts fill the whole note; with several, each fills a stripe of it in their own colour.
    /// </summary>
    private void DrawLane(DrawingContext ctx, Rect lane, NoteLaneLayout layout, double centre, double beat, IReadOnlyList<PlayerSnapshot> singers, double k)
    {
        // One semitone is the same height on every line; a bar is about a semitone tall.
        double semitone = (lane.Height - 32) / layout.Span;
        double barH = Math.Max(6, Math.Min(semitone * 1.15 * Math.Sqrt(k), lane.Height / 8));
        double X(double laneX) => lane.Left + 24 + laneX * (lane.Width - 48);
        double Y(double laneY) => lane.Bottom - 16 - laneY * (lane.Height - 32);
        double PitchY(double midi) => Y(layout.YFor(midi, centre));
        double beatWidth = (lane.Width - 48) * (layout.XFor(1) - layout.XFor(0));

        // Faint guides on every other semitone, moving with the view, so intervals read at a glance.
        for (int m = (int)Math.Ceiling(centre - layout.Span / 2); m <= centre + layout.Span / 2; m++)
        {
            if (m % 2 != 0) continue;
            double gy = PitchY(m);
            if (gy > lane.Top + 8 && gy < lane.Bottom - 8)
                ctx.DrawLine(GuidePen, new Point(lane.Left + 16, gy), new Point(lane.Right - 16, gy));
        }

        UltraStarNote? previousRap = null; // the note that continues a rap run (no second label)
        foreach (var n in layout.Layout(centre))
        {
            var bar = new Rect(X(n.X), Y(n.Y) - barH / 2, Math.Max(3, n.Width * (lane.Width - 48)), barH);
            if (n.Note.Type == NoteType.Freestyle)
            {
                ctx.DrawRectangle(null, FreestylePen, bar, barH / 2, barH / 2);
                continue;
            }
            var shape = new RoundedRect(bar, barH / 2);
            if (n.Note.IsRap)
            {
                // Rap: only the voice counts, not the pitch. Striped, and labelled over the first of a run.
                ctx.DrawRectangle(RapBrush, NoteEdge, shape);
                using (ctx.PushClip(shape))
                    for (double sx = bar.Left - bar.Height; sx < bar.Right; sx += barH * 0.9)
                        ctx.DrawLine(RapStripe, new Point(sx, bar.Bottom), new Point(sx + bar.Height, bar.Top));
                if (!ReferenceEquals(n.Note, previousRap))
                    DrawOutlinedText(ctx, "RAP", Math.Max(10, barH * 0.9), Dim, new Point(bar.Left, bar.Top - barH * 1.4), bold: true);
                previousRap = NextIfRap(layout, n.Note);
                continue;
            }
            previousRap = null;
            if (n.Note.IsGolden)
                ctx.DrawRectangle(GoldenBrush, NoteEdge, shape, new BoxShadows(new BoxShadow { Blur = barH * 1.4, Color = Color.FromArgb(130, 255, 190, 40) }));
            else
                ctx.DrawRectangle(NoteBrush, NoteEdge, shape);
        }

        // What was sung, filled in and glowing; adjacent beats of one note join into one bar. Sharp sits a little
        // higher, flat a little lower, by how far off it was. One singer: in tune it is their colour (gold on golden
        // notes), sharp amber, flat cyan. Several: always the singer's own colour, so the stripes tell them apart.
        int firstStart = layout.Notes.FirstOrDefault()?.StartBeat ?? int.MinValue;
        double stripe = barH / singers.Count;
        for (int i = 0; i < singers.Count; i++)
        {
            var colour = ColourOf(singers[i].Player);
            foreach (var run in Runs(singers[i].HitBeats.Where(h => h.Note.StartBeat >= firstStart)))
            {
                var tint = singers.Count > 1 ? colour : run.Tune switch
                {
                    Intonation.Sharp => SharpColour,
                    Intonation.Flat => FlatColour,
                    _ => run.Note.IsGolden ? Color.FromRgb(255, 210, 60) : colour,
                };
                double lift = Math.Clamp(run.Offset, -0.5, 0.5) * semitone;
                var rect = new Rect(X(layout.XFor(run.From)), PitchY(run.Note.MidiTone) - lift - barH / 2 + i * stripe, beatWidth * (run.To - run.From + 1) + 0.5, stripe);
                var glow = new BoxShadows(new BoxShadow { Blur = barH * (run.Note.IsGolden ? 1.6 : 1.2), Color = Color.FromArgb(160, tint.R, tint.G, tint.B) });
                ctx.DrawRectangle(new SolidColorBrush(tint), null, new RoundedRect(rect, stripe / 2), glow);
            }
        }

        double cursorX = X(Math.Clamp(layout.XFor(beat), 0, 1));
        var cursorBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
        };
        ctx.DrawRectangle(cursorBrush, null, new Rect(cursorX - 1, lane.Top + 6, 2, lane.Height - 12));

        foreach (var p in singers) DrawPitch(ctx, p, layout, beat, cursorX, barH, X, PitchY);
    }

    /// <summary>The singer's pitch over the last beats: a fading trail into a glowing dot at the cursor.</summary>
    private void DrawPitch(DrawingContext ctx, PlayerSnapshot p, NoteLaneLayout layout, double beat, double cursorX, double barH,
        Func<double, double> X, Func<double, double> PitchY)
    {
        var colour = ColourOf(p.Player);
        var trail = _trails.GetValueOrDefault(p.Player);
        if (trail is { Count: > 0 })
        {
            double dot = barH * 0.55;
            for (int i = 0; i < trail.Count; i++)
            {
                var (b, midi) = trail[i];
                double age = (beat - b) / TrailBeats;
                if (age < 0 || age > 1) continue;
                var at = new Point(X(Math.Clamp(layout.XFor(b), 0, 1)), PitchY(midi));
                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(140 * (1 - age)), colour.R, colour.G, colour.B)), null, at, dot * (0.35 + 0.4 * (1 - age)), dot * (0.35 + 0.4 * (1 - age)));
            }
        }
        // The dot: the newest steadied reading, drawn halfway onto the note when it is nearly on it.
        if (p.Pitch is { Pitch.IsVoiced: true } r && Math.Abs(r.Beat - beat) < 2 && trail is { Count: > 0 } && beat - trail[^1].Beat < 0.5)
        {
            double midi = trail[^1].Midi;
            if (layout.TargetAt(beat) is { } target) midi = PitchSmoother.Snap(midi, target.MidiTone);
            var at = new Point(cursorX, PitchY(midi));
            double dot = barH * 0.6;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, colour.R, colour.G, colour.B)), null, at, dot * 2.1, dot * 2.1);
            ctx.DrawEllipse(new SolidColorBrush(colour), new Pen(Brushes.White, 1.5), at, dot, dot);
        }
    }

    private enum Intonation { InTune, Sharp, Flat }

    /// <summary>
    /// Further off than this (30 cents) a sung beat shows as sharp or flat. Tried at 18 cents with the original
    /// singers' own vocals: most of a good performance turned amber or cyan, which reads as wrong.
    /// </summary>
    private const double InTuneSemitones = 0.30;

    private static readonly Color SharpColour = Color.FromRgb(255, 170, 60);
    private static readonly Color FlatColour = Color.FromRgb(70, 225, 235);

    private static Intonation TuneOf(double offset) =>
        offset > InTuneSemitones ? Intonation.Sharp : offset < -InTuneSemitones ? Intonation.Flat : Intonation.InTune;

    /// <summary>Hit beats grouped into runs of consecutive beats of the same note sung in the same way (in tune, sharp, flat).</summary>
    private static IEnumerable<(UltraStarNote Note, int From, int To, Intonation Tune, double Offset)> Runs(IEnumerable<BeatJudgement> hits)
    {
        UltraStarNote? note = null;
        int from = 0, to = 0;
        var tune = Intonation.InTune;
        double offsetSum = 0;
        foreach (var h in hits.OrderBy(h => h.Note.StartBeat).ThenBy(h => h.Beat))
        {
            var t = TuneOf(h.Offset);
            if (note is not null && ReferenceEquals(h.Note, note) && h.Beat == to + 1 && t == tune)
            {
                to = h.Beat;
                offsetSum += h.Offset;
                continue;
            }
            if (note is not null) yield return (note, from, to, tune, offsetSum / (to - from + 1));
            (note, from, to, tune, offsetSum) = (h.Note, h.Beat, h.Beat, t, h.Offset);
        }
        if (note is not null) yield return (note, from, to, tune, offsetSum / (to - from + 1));
    }

    /// <summary>From this long before a line, a "Next line in N" countdown in seconds shows above it.</summary>
    private const double CountdownFromMs = 2500;

    private static void DrawLyrics(DrawingContext ctx, double w, LyricsFrame lyrics, double y, double? nextY, double size, IBrush sung,
        double msPerBeat = 0)
    {
        if (lyrics.Current is { } line)
        {
            var parts = line.Syllables.Select(sy => (sy, Text(sy.Text, size, Unsung, BoldFont))).ToArray();
            double total = parts.Sum(p => p.Item2.WidthIncludingTrailingWhitespace);
            if (total > w * 0.94)
            {
                // A long line gets smaller rather than running off the stage.
                size *= w * 0.94 / total;
                parts = line.Syllables.Select(sy => (sy, Text(sy.Text, size, Unsung, BoldFont))).ToArray();
                total = parts.Sum(p => p.Item2.WidthIncludingTrailingWhitespace);
            }
            double x = (w - total) / 2;

            foreach (var (syllable, text) in parts)
            {
                DrawOutline(ctx, syllable.Text, size, new Point(x, y), BoldFont);
                ctx.DrawText(text, new Point(x, y));
                if (syllable.Progress > 0)
                {
                    // Re-draw the sung part in the player's colour, clipped to the wipe position.
                    using (ctx.PushClip(new Rect(x, y - size * 0.2, text.WidthIncludingTrailingWhitespace * syllable.Progress, text.Height + size * 0.4)))
                        ctx.DrawText(Text(syllable.Text, size, sung, BoldFont), new Point(x, y));
                }
                x += text.WidthIncludingTrailingWhitespace;
            }

            // A long wait (an intro, a solo, the other singer's verse): counted down in seconds left of the line,
            // where the lead-in dots take over for the last beats.
            if (msPerBeat > 0 && lyrics.BeatsUntilStart * msPerBeat >= CountdownFromMs)
            {
                int seconds = (int)Math.Ceiling(lyrics.BeatsUntilStart * msPerBeat / 1000);
                DrawOutlinedText(ctx, $"in {seconds} s", size * 0.6, sung,
                    new Point((w - total) / 2 - size * 0.5, y + size * 0.2), alignRight: true, bold: true);
            }

            // Lead-in: up to three dots counting down the last beats before the line starts, the next one pulsing.
            if (lyrics.BeatsUntilStart is > 0 and < 16)
            {
                int dots = Math.Clamp((int)Math.Ceiling(lyrics.BeatsUntilStart / 16.0 * 3), 1, 3);
                double dot = Math.Max(5, size * 0.12), gap = dot * 3;
                double startX = (w - total) / 2 - gap - dots * gap;
                double pulse = 1 + 0.25 * Math.Abs(Math.Sin(lyrics.BeatsUntilStart * Math.PI / 4));
                for (int i = 0; i < dots; i++)
                {
                    double r = i == dots - 1 ? dot * pulse : dot;
                    ctx.DrawEllipse(sung, null, new Point(startX + i * gap, y + size * 0.65), r, r);
                }
            }
        }

        if (nextY is { } ny && lyrics.Next is { } next)
            DrawOutlinedText(ctx, next.Text, Math.Min(size * 0.68, size * 0.68 * w * 0.94 / Math.Max(1, Text(next.Text, size * 0.68, Dim, BoldFont).Width)), Dim, new Point(w / 2, ny), center: true, bold: true);
    }

    /// <summary>How many beats a line rating stays up.</summary>
    private const double RatingBeats = 14;

    /// <summary>The line's rating: pops in slightly large, settles, rises a little and fades out.</summary>
    private static void DrawRating(DrawingContext ctx, LineRating rating, double ageBeats, double size, Point at)
    {
        double t = ageBeats / RatingBeats;
        double scale = t < 0.12 ? 1.25 - t / 0.12 * 0.25 : 1;
        double opacity = t < 0.7 ? 1 : 1 - (t - 0.7) / 0.3;
        var brush = RatingBrush(rating);
        using (ctx.PushOpacity(Math.Clamp(opacity, 0, 1)))
            DrawOutlinedText(ctx, RatingText(rating), size * scale, brush, new Point(at.X, at.Y - t * size * 0.6), alignRight: true, bold: true);
    }

    private static readonly Dictionary<LineRating, IBrush> RatingBrushes = new();

    private static IBrush RatingBrush(LineRating rating) =>
        RatingBrushes.TryGetValue(rating, out var brush) ? brush : RatingBrushes[rating] = new ImmutableSolidColorBrush(RatingColour(rating));

    private static Color RatingColour(LineRating rating) => rating switch
    {
        LineRating.Perfect => Color.FromRgb(255, 214, 70),
        LineRating.Awesome => Color.FromRgb(120, 230, 160),
        LineRating.Great => Color.FromRgb(110, 210, 255),
        LineRating.Good => Color.FromRgb(210, 220, 235),
        _ => Color.FromRgb(170, 175, 185),
    };

    /// <summary>A small input meter under the lane: the quickest way to see whether a microphone hears anything.</summary>
    private static void DrawMicLevel(DrawingContext ctx, PlayerSnapshot p, Point at)
    {
        if (p.Pitch is not { } reading) return;
        const double floorDb = -70;
        double level = Math.Clamp((reading.Pitch.LevelDb - floorDb) / -floorDb, 0, 1);
        double gate = (Singularity.Karaoke.SingerSession.SilenceDb - floorDb) / -floorDb;
        var track = new Rect(at.X, at.Y, 160, 6);
        ctx.DrawRectangle(TrackBrush, null, track, 3, 3);
        ctx.DrawRectangle(reading.Pitch.IsVoiced ? new SolidColorBrush(ColourOf(p.Player)) : Dim, null, track.WithWidth(Math.Max(2, track.Width * level)), 3, 3);
        ctx.DrawRectangle(Brushes.White, null, new Rect(track.X + track.Width * gate - 1, track.Y - 3, 2, track.Height + 6));
    }

    /// <summary>A thin line along the bottom: how far through the song.</summary>
    /// <summary>
    /// The song's progress along the bottom, as a map of the singing: each singer's stretches in their colour (several
    /// singers: one band each, P1 on top), a duet partner's part in grey when one singer sings a duet,
    /// unscored vocals (backing vocals, ad-libs) as faint white, and the part already played dimmed behind a playhead.
    /// The gap before the next coloured stretch is the time until there is something to sing.
    /// </summary>
    private static void DrawSongProgress(DrawingContext ctx, StageSnapshot s, double w, double h)
    {
        if (s.SongProgress <= 0) return;
        double barH = Math.Max(8, h * 0.012);
        var track = new Rect(0, h - barH, w, barH);
        ctx.DrawRectangle(TrackBrush, null, track);
        if (s.Map is not { EndMs: > 0 } map)
        {
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), null, track.WithWidth(w * s.SongProgress));
            return;
        }

        double X(double ms) => Math.Clamp(ms / map.EndMs, 0, 1) * w;
        void Spans(IReadOnlyList<TimeSpanMs> spans, IBrush brush, double top, double height)
        {
            foreach (var span in spans)
                ctx.DrawRectangle(brush, null, new Rect(X(span.FromMs), top, Math.Max(2, X(span.ToMs) - X(span.FromMs)), height));
        }

        Spans(map.Unscored, UnscoredBrush, track.Top, barH);
        if (s.Players.Count >= 2)
        {
            int n = s.Players.Count;
            for (int i = 0; i < n; i++)
            {
                var p = s.Players[i];
                if (p.Voice < map.Voices.Count)
                    Spans(map.Voices[p.Voice], new SolidColorBrush(ColourOf(p.Player)), track.Top + i * barH / n, barH / n);
            }
        }
        else if (s.Players.Count == 1 && s.Players[0].Voice < map.Voices.Count)
        {
            var only = s.Players[0];
            for (int v = 0; v < map.Voices.Count; v++)
                if (v != only.Voice) Spans(map.Voices[v], PartnerBrush, track.Top + barH / 2, barH / 2);
            Spans(map.Voices[only.Voice], new SolidColorBrush(ColourOf(only.Player)), track.Top, map.Voices.Count > 1 ? barH / 2 : barH);
        }

        double at = w * s.SongProgress;
        ctx.DrawRectangle(PlayedShade, null, track.WithWidth(at));
        ctx.DrawRectangle(Brushes.White, null, new Rect(at - 1.5, track.Top - barH * 0.6, 3, barH * 1.6));
    }

    private static readonly IBrush RapBrush = new SolidColorBrush(Color.FromArgb(70, 200, 210, 230));
    private static readonly IPen RapStripe = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1.5);

    /// <summary>The note after <paramref name="note"/> in the line when it is rap too (it continues the run).</summary>
    private static UltraStarNote? NextIfRap(NoteLaneLayout layout, UltraStarNote note)
    {
        int i = -1;
        for (int k = 0; k < layout.Notes.Count; k++) if (ReferenceEquals(layout.Notes[k], note)) { i = k; break; }
        return i >= 0 && i + 1 < layout.Notes.Count && layout.Notes[i + 1].IsRap ? layout.Notes[i + 1] : null;
    }

    private static readonly IBrush UnscoredBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));
    private static readonly IBrush PartnerBrush = new SolidColorBrush(Color.FromArgb(110, 170, 175, 190));
    private static readonly IBrush PlayedShade = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));

    /// <summary>
    /// A note at the top of a singer's lane when there is singing they don't score: the duet partner's part, or
    /// vocals the chart has no notes for. Null while the singer has their own notes, or nobody sings.
    /// </summary>
    private static string? LaneNote(StageSnapshot s, PlayerSnapshot p)
    {
        if (s.Map is not { } map || p.Voice >= map.Voices.Count) return null;
        double ms = s.PositionMs;
        if (SongMap.At(map.Voices[p.Voice], ms) is not null) return null;
        for (int v = 0; v < map.Voices.Count; v++)
            if (v != p.Voice && SongMap.At(map.Voices[v], ms) is not null)
                return s.Players.FirstOrDefault(o => o.Voice == v) is { } partner ? $"P{partner.Player} sings this part" : "The other part of the duet";
        return SongMap.At(map.Unscored, ms) is not null ? "\u266A Backing vocals: not scored" : null;
    }

    private static string RatingText(LineRating rating) => rating switch
    {
        LineRating.Perfect => "Perfect!",
        LineRating.Awesome => "Awesome!",
        LineRating.Great => "Great!",
        LineRating.Good => "Good",
        LineRating.NotBad => "Not bad",
        LineRating.Bad => "Bad",
        LineRating.Poor => "Poor",
        _ => "Awful",
    };

    private static readonly Dictionary<(string, double, IBrush, Typeface), FormattedText> Texts = new();

    /// <summary>
    /// Text laid out for drawing, kept for the next frame: the same words are on screen for seconds, and laying them
    /// out again sixty times a second, once per outline, is work for nothing. Only used on the UI thread.
    /// </summary>
    private static FormattedText Text(string text, double size, IBrush brush, Typeface? font = null)
    {
        var key = (text, size, brush, font ?? Font);
        if (Texts.TryGetValue(key, out var laidOut)) return laidOut;
        if (Texts.Count >= 400) Texts.Clear();
        return Texts[key] = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, key.Item4, size, brush);
    }

    /// <summary>A dark outline (the text drawn slightly offset around it) so text reads over any video.</summary>
    private static void DrawOutline(DrawingContext ctx, string text, double size, Point at, Typeface font)
    {
        var shadow = Text(text, size, Outline, font);
        double o = Math.Max(1, size * 0.045);
        ctx.DrawText(shadow, new Point(at.X + o, at.Y + o * 1.6)); // drop shadow
        ctx.DrawText(shadow, new Point(at.X - o, at.Y));
        ctx.DrawText(shadow, new Point(at.X + o, at.Y));
        ctx.DrawText(shadow, new Point(at.X, at.Y - o));
        ctx.DrawText(shadow, new Point(at.X, at.Y + o));
    }

    private static void DrawOutlinedText(DrawingContext ctx, string text, double size, IBrush brush, Point at, bool center = false, bool alignRight = false, bool bold = false)
    {
        var font = bold ? BoldFont : Font;
        var formatted = Text(text, size, brush, font);
        double x = center ? at.X - formatted.Width / 2 : alignRight ? at.X - formatted.Width : at.X;
        DrawOutline(ctx, text, size, new Point(x, at.Y), font);
        ctx.DrawText(formatted, new Point(x, at.Y));
    }
}
