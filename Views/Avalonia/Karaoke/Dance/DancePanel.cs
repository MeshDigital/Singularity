using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Singularity.Karaoke.Dance;
using Singularity.Services.Karaoke.Dance;
using Singularity.ViewModels.Karaoke;

namespace Singularity.Views.Avalonia.Karaoke.Dance;

/// <summary>
/// The dancers on the stage: two in costume to copy like a mirror image (both do the same), the coming poses sliding
/// towards a ring in which they are to be hit, and every singer's dancers with how they did and the points they earned.
/// It lies over the whole stage and asks it for room: at either side over the video, behind the notes, or a panel.
/// </summary>
public sealed class DancePanel : Control
{
    /// <summary>The part of the stage's width the panel takes, and each side when the dancers are left and right.</summary>
    private const double PanelShare = 0.26, SideShare = 0.20;

    /// <summary>The stage this lies over.</summary>
    public SingStage? Stage
    {
        get => _stage;
        set
        {
            _stage = value;
            if (value is not null) value.Behind = (ctx, size) => { if (Frame is { Place: DancerPlace.Behind, Dance: { } dance } f) DrawPair(ctx, dance, f.Look, size, 0.23, 0.90, 0.76); };
        }
    }

    private SingStage? _stage;

    private DanceFrame? Frame => IsVisible ? (DataContext as SingViewModel)?.DanceFrame : null;

    private static readonly Typeface Font = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IBrush Back = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(215, 26, 16, 44), 0), new GradientStop(Color.FromArgb(235, 8, 8, 18), 1) },
    };
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1);
    private static readonly IBrush Card = new SolidColorBrush(Color.FromArgb(165, 12, 10, 26));
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(190, 225, 228, 235));

    /// <summary>The dancer's left and right arm in their own colours, the quickest way to see which one moves.</summary>
    private static readonly Color BodyColour = Color.FromRgb(236, 238, 250), LeftArm = DancerArt.LeftHand, RightArm = DancerArt.RightHand;

    private bool _attached;
    private DancerPlace _place;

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

    // The stage advances the view model (SingStage); this only draws the newest frame.
    private void RequestFrame() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
    {
        if (!_attached) return;
        if (_stage is { } stage)
        {
            var place = IsVisible ? Frame?.Place ?? _place : (DancerPlace?)null;
            _place = place ?? _place;
            stage.SideRoom = place == DancerPlace.Sides ? SideShare : 0;
            var margin = new Thickness(0, 0, place == DancerPlace.Panel ? Math.Round(Bounds.Width * PanelShare) : 0, 0);
            if (stage.Margin != margin) stage.Margin = margin;
        }
        if (IsEffectivelyVisible) InvalidateVisual();
        RequestFrame();
    });

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 200 || h < 150 || Frame is not { } frame) return;
        var dance = frame.Dance;
        double rows = Math.Max(1, dance?.Teams.Count ?? 1);
        Rect notice, poses, teams;
        switch (frame.Place)
        {
            case DancerPlace.Panel:
                var panel = new Rect(w - Math.Round(w * PanelShare), 0, Math.Round(w * PanelShare), h);
                ctx.DrawRectangle(Back, null, panel);
                ctx.DrawLine(Edge, new Point(panel.Left + 0.5, 0), new Point(panel.Left + 0.5, h));
                notice = Part(panel, 0.06, 0.085, 0.88, 0.09);
                poses = Part(panel, 0.04, 0.66, 0.92, 0.13);
                teams = Part(panel, 0.06, 0.81, 0.88, Math.Min(0.07 * rows, 0.17));
                if (dance is not null) DrawDancer(ctx, dance, frame.Look, new Point(panel.Center.X, h * 0.625), Math.Min(h * 0.40, panel.Width * 0.98), right: false, team: null);
                break;
            case DancerPlace.Behind when _stage?.HasTwoLanes == true: // the band between the lanes
                notice = new Rect(w * 0.30, h * 0.42, w * 0.40, h * 0.08);
                poses = new Rect(w * 0.74, h * 0.42, w * 0.21, h * 0.12);
                teams = new Rect(w * 0.05, h * 0.42, w * 0.18, h * 0.12);
                break;
            case DancerPlace.Behind:
                notice = new Rect(w * 0.30, h * 0.885, w * 0.40, h * 0.06);
                poses = new Rect(w * 0.74, h * 0.845, w * 0.21, h * 0.12);
                teams = new Rect(w * 0.05, h * 0.845, w * 0.18, h * 0.12);
                break;
            default:
                notice = new Rect(w * (1 - SideShare + 0.01), h * 0.10, w * (SideShare - 0.02), h * 0.1);
                poses = new Rect(w * (1 - SideShare + 0.005), h * 0.845, w * (SideShare - 0.015), h * 0.12);
                teams = new Rect(w * 0.01, h * 0.845, w * (SideShare - 0.015), h * 0.12);
                if (dance is not null) DrawPair(ctx, dance, frame.Look, new Size(w, h), 0.112, 0.81, Math.Min(0.45, 0.235 * w / h)); // arms out reach the screen's edge, not past it
                break;
        }

        if (Notice(frame) is { } text)
        {
            if (frame.Place != DancerPlace.Panel) ctx.DrawRectangle(Card, null, notice.Inflate(new Thickness(0, h * 0.006)), 10, 10);
            Wrapped(ctx, text, Math.Max(12, h * 0.02), Brushes.White, notice);
        }
        if (dance is null || frame.Recording) return;
        DrawPoses(ctx, dance, poses);
        double rowHeight = Math.Min(h * 0.065, teams.Height / rows);
        if (frame.Place != DancerPlace.Panel) ctx.DrawRectangle(Card, null, new Rect(teams.Left, teams.Bottom - rowHeight * rows, teams.Width, rowHeight * rows), h * 0.02, h * 0.02);
        for (int i = 0; i < dance.Teams.Count; i++)
            DrawTeam(ctx, dance.Teams[i], new Rect(teams.Left + h * 0.012, teams.Bottom - rowHeight * (rows - i), teams.Width - h * 0.024, rowHeight));
    }

    private static Rect Part(Rect of, double x, double y, double w, double h) => new(of.Left + of.Width * x, of.Height * y, of.Width * w, of.Height * h);

    /// <summary>The two dancers, the same distance from either edge. With two singers each stands for one singer's team.</summary>
    private static void DrawPair(DrawingContext ctx, DanceView dance, DancerLook look, Size stage, double fromEdge, double floor, double height)
    {
        for (int i = 0; i < 2; i++)
            DrawDancer(ctx, dance, look, new Point(stage.Width * (i == 0 ? fromEdge : 1 - fromEdge), stage.Height * floor), stage.Height * height, right: i == 1,
                team: dance.Teams.Count == 2 ? dance.Teams[i] : null);
    }

    /// <summary>One dancer; the light around them flares up when the real dancers hit a pose.</summary>
    private static void DrawDancer(DrawingContext ctx, DanceView dance, DancerLook look, Point floor, double height, bool right, DanceTeamView? team)
    {
        var watched = (team is null ? dance.Teams.SelectMany(t => t.Dancers) : team.Dancers).Where(d => d.Present).ToList();
        double glow = watched.Select(d => Math.Clamp(1 - d.LastRatingAgeMs / 1200, 0, 1) * d.LastRating switch { DanceRating.Perfect => 1, DanceRating.Super => 0.75, DanceRating.Good => 0.45, _ => 0 })
            .DefaultIfEmpty(0).Max();
        var outfit = DancerArt.OutfitFor(dance.Style, right);
        var lead = team ?? (dance.Teams.Count == 1 ? dance.Teams[0] : null);
        DancerArt.Draw(ctx, dance.Coach, dance.Trailing, floor, height, outfit, look, dance.BeatPhase, lead is null ? outfit.Trim : PlayerColours.Of(lead.Lead), glow);
        if (watched.OrderByDescending(d => d.LastRating).FirstOrDefault() is { LastRating: > DanceRating.Ok, LastRatingAgeMs: < 1100 } best) DrawPraise(ctx, best, floor, height);
    }

    /// <summary>"Perfect!" across the dancer's chest: pops in, rises and fades; a gold move bursts.</summary>
    private static void DrawPraise(DrawingContext ctx, DancerView best, Point floor, double height)
    {
        double t = Math.Clamp((best.LastRatingAgeMs - DancerScorer.WindowMs) / 850, 0, 1), pop = 1 + 0.35 * Math.Max(0, 1 - t * 6);
        bool gold = best.LastWasGold;
        var colour = gold ? Gold : RatingColour(best.LastRating);
        double size = height * (gold ? 0.15 : 0.105) * pop;
        var at = new Point(floor.X, floor.Y - height * (0.30 + 0.06 * t));
        using var _ = ctx.PushOpacity(Math.Clamp((1 - t) * 3, 0, 1));
        if (gold)
            for (int i = 0; i < 14; i++)
            {
                double a = i * Math.PI / 7, near = height * (0.22 + 0.25 * t), far = near + height * 0.16 * (1 - t) * (i % 2 == 0 ? 1 : 0.6);
                ctx.DrawLine(new Pen(new SolidColorBrush(colour), height * 0.014, lineCap: PenLineCap.Round),
                    new Point(at.X + Math.Cos(a) * near, at.Y + Math.Sin(a) * near), new Point(at.X + Math.Cos(a) * far, at.Y + Math.Sin(a) * far));
            }
        var text = new FormattedText(gold ? "GOLD!" : RatingText(best.LastRating) + "!", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, PraiseFont, size, Brushes.White);
        if (text.BuildGeometry(new Point(at.X - text.Width / 2, at.Y - text.Height / 2)) is not { } shape) return;
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(230, 14, 8, 30)), size * 0.2, lineJoin: PenLineJoin.Round), shape);
        ctx.DrawGeometry(new SolidColorBrush(colour), null, shape);
    }

    private static readonly Typeface PraiseFont = new(FontFamily.Default, FontStyle.Italic, FontWeight.Black);
    private static readonly Color Gold = Color.FromRgb(255, 205, 50);

    private static string? Notice(DanceFrame frame) => frame.Sensor switch
    {
        BodySourceState.Watching when frame.Recording => frame.PeopleSeen == 0 ? "Recording: step in front of the Kinect" : "Recording your dance. Hold both hands up to start",
        BodySourceState.NotInstalled => "Dancers need Microsoft's Kinect for Windows 2.0 runtime",
        BodySourceState.NoSensor => "No Kinect found: check its power and USB cable",
        BodySourceState.Failed => "The Kinect stopped",
        BodySourceState.Starting or BodySourceState.Off => "Starting the Kinect…",
        _ when frame.Dance is null => "Getting the moves ready…",
        _ when frame.Dance.Teams.Any(t => t.Dancers.Any(d => !d.Present)) =>
            frame.PeopleSeen == 0 ? "Dancers: step in front of the Kinect" : "Dancers: hold both hands up to join",
        _ => null,
    };

    /// <summary>The coming poses, each arriving in the ring on its beat.</summary>
    private static void DrawPoses(DrawingContext ctx, DanceView dance, Rect area)
    {
        double size = area.Height, ringX = area.Left + size * 0.5, y = area.Center.Y;
        ctx.DrawRectangle(Card, null, area, size * 0.2, size * 0.2);
        ctx.DrawRectangle(Track, null, area, size * 0.2, size * 0.2);
        double next = dance.Upcoming.Where(u => u.TimeMs >= dance.PositionMs).Select(u => u.TimeMs - dance.PositionMs).DefaultIfEmpty(double.MaxValue).First();
        double pulse = Math.Clamp(1 - next / 250, 0, 1);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(130 + 125 * pulse), 255, 214, 70)), 2 + 3 * pulse), new Point(ringX, y), size * 0.48, size * 0.48);
        using (ctx.PushClip(new RoundedRect(area, size * 0.2)))
            foreach (var hit in dance.Upcoming.Reverse())
            {
                double ahead = hit.TimeMs - dance.PositionMs;
                double x = ringX + ahead / DanceSession.PreviewMs * (area.Width - size * 0.5) * 1.15;
                double opacity = ahead < 0 ? Math.Clamp(1 + ahead / 400, 0, 1) : Math.Clamp(1.15 - ahead / DanceSession.PreviewMs * 0.8, 0.2, 1);
                if (hit.IsGold)
                    ctx.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb((byte)(200 * opacity), 255, 205, 50), 0), new GradientStop(Color.FromArgb(0, 255, 205, 50), 1) } }, null, new Point(x, y), size * 0.62, size * 0.62);
                DrawFigure(ctx, hit.Pose, new Point(x, y + size * 0.40), size * 0.80, opacity, hit.IsGold ? Gold : null);
                // The pose acts out a word: say which.
                if (hit.Word.Length > 0 && ahead > 0)
                {
                    var word = Text(hit.Word, size * 0.15, new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), 255, 214, 70)));
                    ctx.DrawText(word, new Point(x - word.Width / 2, area.Bottom - word.Height));
                }
            }
    }

    /// <summary>A singer's row: their dancers' places with the last rating, and the points so far.</summary>
    private static void DrawTeam(DrawingContext ctx, DanceTeamView team, Rect row)
    {
        var colour = PlayerColours.Of(team.Lead);
        var brush = new SolidColorBrush(colour);
        double size = row.Height * 0.42, r = row.Height * 0.30;
        var label = Text($"P{team.Lead}", size, brush);
        ctx.DrawText(label, new Point(row.Left, row.Center.Y - label.Height / 2));
        var points = Text($"+{team.Bonus:N0}", size, brush);
        ctx.DrawText(points, new Point(row.Right - points.Width, row.Center.Y - points.Height / 2));

        double from = row.Left + label.Width + r * 1.8, step = (row.Right - points.Width - from) / DancerLineup.MaxPerSinger;
        for (int i = 0; i < team.Dancers.Count; i++)
        {
            var dancer = team.Dancers[i];
            var at = new Point(from + i * step, row.Center.Y);
            if (!dancer.Present)
            {
                ctx.DrawEllipse(null, new Pen(Dim, 1.5, DashStyle.Dash), at, r, r);
                continue;
            }
            double fresh = Math.Clamp(1 - dancer.LastRatingAgeMs / 1500, 0, 1);
            var rating = RatingColour(dancer.LastRating);
            if (fresh > 0) ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(110 * fresh), rating.R, rating.G, rating.B)), null, at, r * (1 + 0.5 * fresh), r * (1 + 0.5 * fresh));
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, colour.R, colour.G, colour.B)), new Pen(brush, 1.5), at, r, r);
            // The ring fills with how well they dance; the rating pops up inside.
            var share = Text(fresh > 0 ? RatingText(dancer.LastRating) : $"{dancer.Accuracy:P0}", r * (fresh > 0 ? 0.62 : 0.66), fresh > 0 ? new SolidColorBrush(rating) : Brushes.White);
            ctx.DrawText(share, new Point(at.X - share.Width / 2, at.Y - share.Height / 2));
        }
    }

    private static Color RatingColour(DanceRating rating) => rating switch
    {
        DanceRating.Perfect => Color.FromRgb(255, 214, 70),
        DanceRating.Super => Color.FromRgb(120, 230, 160),
        DanceRating.Good => Color.FromRgb(110, 210, 255),
        DanceRating.Ok => Color.FromRgb(210, 220, 235),
        _ => Color.FromRgb(150, 155, 165),
    };

    private static string RatingText(DanceRating rating) => rating switch
    {
        DanceRating.Perfect => "Perfect",
        DanceRating.Super => "Super",
        DanceRating.Good => "Good",
        DanceRating.Ok => "OK",
        _ => "Miss",
    };

    /// <summary>A person in a pose, standing on <paramref name="floor"/>; <paramref name="height"/> is their height with the arms down.</summary>
    internal static void DrawFigure(DrawingContext ctx, DancePose pose, Point floor, double height, double opacity, Color? colour = null)
    {
        var body = colour ?? BodyColour;
        double thigh = height * 0.235, shin = height * 0.235, torso = height * 0.30, upper = height * 0.165, fore = height * 0.165, head = height * 0.072;
        double thick = height * 0.072;
        Point Go(Point from, Limb limb, double length)
        {
            var d = pose.Direction(limb);
            return new Point(from.X + d.X * length, from.Y - d.Y * length);
        }
        // The lower foot stands on the floor, so bending the knees brings the body down.
        double Leg(Limb a, Limb b) => -(pose.Direction(a).Y * thigh + pose.Direction(b).Y * shin);
        var hips = new Point(floor.X, floor.Y - Math.Max(Leg(Limb.LeftThigh, Limb.LeftShin), Leg(Limb.RightThigh, Limb.RightShin)));
        var neck = Go(hips, Limb.Torso, torso);
        var lean = pose.Direction(Limb.Torso);
        Point Side(Point p, double by) => new(p.X + lean.Y * by, p.Y + lean.X * by);

        Pen PenOf(Color c, double scale = 1) => new(new SolidColorBrush(c), thick * scale, lineCap: PenLineCap.Round);
        using var _ = ctx.PushOpacity(opacity);
        void Limbs(Point start, Limb first, double l1, Limb second, double l2, Color limb, double scale)
        {
            var joint = Go(start, first, l1);
            var end = Go(joint, second, l2);
            ctx.DrawLine(PenOf(limb, scale), start, joint);
            ctx.DrawLine(PenOf(limb, scale * 0.88), joint, end);
        }
        Limbs(Side(hips, -height * 0.05), Limb.LeftThigh, thigh, Limb.LeftShin, shin, body, 1);
        Limbs(Side(hips, height * 0.05), Limb.RightThigh, thigh, Limb.RightShin, shin, body, 1);

        var chest = new StreamGeometry();
        using (var g = chest.Open())
        {
            g.BeginFigure(Side(neck, -height * 0.095), true);
            g.LineTo(Side(neck, height * 0.095));
            g.LineTo(Side(hips, height * 0.06));
            g.LineTo(Side(hips, -height * 0.06));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(body), new Pen(new SolidColorBrush(body), thick * 0.6, lineJoin: PenLineJoin.Round), chest);
        var headAt = Go(neck, Limb.Torso, head * 1.75);
        ctx.DrawEllipse(new SolidColorBrush(body), null, headAt, head, head * 1.12);
        Limbs(Side(neck, -height * 0.105), Limb.LeftUpperArm, upper, Limb.LeftForearm, fore, LeftArm, 0.85);
        Limbs(Side(neck, height * 0.105), Limb.RightUpperArm, upper, Limb.RightForearm, fore, RightArm, 0.85);
    }

    private static FormattedText Text(string text, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush);

    private static void Wrapped(DrawingContext ctx, string text, double size, IBrush brush, Rect area)
    {
        var formatted = Text(text, size, brush);
        formatted.MaxTextWidth = area.Width;
        formatted.TextAlignment = TextAlignment.Center;
        ctx.DrawText(formatted, area.TopLeft);
    }
}
