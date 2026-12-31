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
/// The dancers' side of the stage: a large coach to copy like a mirror image, the coming poses sliding towards a ring in
/// which they are to be hit, and under it every singer's dancers with how they did and the points they earned. Drawn next
/// to the stage rather than in it, so notes, lyrics and video keep their layout for any number of singers.
/// </summary>
public sealed class DancePanel : Control
{
    /// <summary>The part of the stage's width it takes.</summary>
    public const double WidthShare = 0.26;

    private static readonly Typeface Font = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IBrush Back = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(215, 26, 16, 44), 0), new GradientStop(Color.FromArgb(235, 8, 8, 18), 1) },
    };
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1);
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(190, 225, 228, 235));

    /// <summary>The dancer's left and right arm in their own colours, the quickest way to see which one moves.</summary>
    private static readonly Color BodyColour = Color.FromRgb(236, 238, 250), LeftArm = Color.FromRgb(70, 215, 235), RightArm = Color.FromRgb(255, 150, 60);

    private bool _attached;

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
        if (IsEffectivelyVisible) InvalidateVisual();
        RequestFrame();
    });

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 60 || h < 100) return;
        ctx.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        ctx.DrawLine(Edge, new Point(0.5, 0), new Point(0.5, h));
        if ((DataContext as SingViewModel)?.DanceFrame is not { } frame) return;

        double text = Math.Max(12, h * 0.022);
        string? notice = Notice(frame);
        if (notice is not null) Wrapped(ctx, notice, text, Dim, new Rect(w * 0.06, h * 0.085, w * 0.88, h * 0.09));
        if (frame.Dance is not { } dance) return;

        DrawFigure(ctx, dance.Coach, new Point(w / 2, h * 0.60), Math.Min(h * 0.38, w * 0.95), 1);
        DrawPoses(ctx, dance, new Rect(w * 0.04, h * 0.635, w * 0.92, h * 0.13));

        double rowHeight = Math.Min(h * 0.07, h * 0.19 / Math.Max(1, dance.Teams.Count));
        for (int i = 0; i < dance.Teams.Count; i++)
            DrawTeam(ctx, dance.Teams[i], new Rect(w * 0.06, h * 0.785 + i * rowHeight, w * 0.88, rowHeight));
    }

    private static string? Notice(DanceFrame frame) => frame.Sensor switch
    {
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
                DrawFigure(ctx, hit.Pose, new Point(x, y + size * 0.40), size * 0.80, opacity);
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
    internal static void DrawFigure(DrawingContext ctx, DancePose pose, Point floor, double height, double opacity)
    {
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
        void Limbs(Point start, Limb first, double l1, Limb second, double l2, Color colour, double scale)
        {
            var joint = Go(start, first, l1);
            var end = Go(joint, second, l2);
            ctx.DrawLine(PenOf(colour, scale), start, joint);
            ctx.DrawLine(PenOf(colour, scale * 0.88), joint, end);
        }
        Limbs(Side(hips, -height * 0.05), Limb.LeftThigh, thigh, Limb.LeftShin, shin, BodyColour, 1);
        Limbs(Side(hips, height * 0.05), Limb.RightThigh, thigh, Limb.RightShin, shin, BodyColour, 1);

        var chest = new StreamGeometry();
        using (var g = chest.Open())
        {
            g.BeginFigure(Side(neck, -height * 0.095), true);
            g.LineTo(Side(neck, height * 0.095));
            g.LineTo(Side(hips, height * 0.06));
            g.LineTo(Side(hips, -height * 0.06));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(BodyColour), new Pen(new SolidColorBrush(BodyColour), thick * 0.6, lineJoin: PenLineJoin.Round), chest);
        var headAt = Go(neck, Limb.Torso, head * 1.75);
        ctx.DrawEllipse(new SolidColorBrush(BodyColour), null, headAt, head, head * 1.12);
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
