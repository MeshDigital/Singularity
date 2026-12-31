using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Singularity.Karaoke.Dance;
using Singularity.Services.Karaoke.Dance;

namespace Singularity.Views.Avalonia.Karaoke.Dance;

internal enum Hair { Afro, Ponytail, Cap, Long, Mohawk, Buns }
internal enum Legwear { Trousers, Flares, Shorts, Skirt }

/// <summary>What one dancer wears.</summary>
internal sealed record Outfit(Color Skin, Hair Hair, Color HairColour, Color Top, bool Sleeves, Legwear Legs, Color Bottom, Color Shoes, Color Trim, bool Shades);

/// <summary>
/// Draws a dancer in costume from a pose: Singularity's own characters, made of shapes, so they can strike any pose and
/// stay sharp on any screen. The left glove is blue and the right one orange on every dancer, which shows which arm
/// moves. A light line around the whole figure lifts it off whatever video is behind it.
/// </summary>
internal static class DancerArt
{
    public static readonly Color LeftHand = Color.FromRgb(60, 215, 240), RightHand = Color.FromRgb(255, 145, 50);

    private static Color C(uint rgb) => Color.FromUInt32(0xFF000000 | rgb);

    /// <summary>Pairs that look like one crew; the song picks one.</summary>
    private static readonly (Outfit Left, Outfit Right)[] Crews =
    {
        (new(C(0x8D5A3B), Hair.Afro, C(0x2B1A3D), C(0xFF3D8B), false, Legwear.Flares, C(0x6A2BE0), C(0xFFFFFF), C(0xFFE14D), true),
         new(C(0xF0B892), Hair.Ponytail, C(0xFF5B2E), C(0x6A2BE0), true, Legwear.Skirt, C(0xFF3D8B), C(0xFFFFFF), C(0xFFE14D), false)),
        (new(C(0xE9AE85), Hair.Cap, C(0x3A2418), C(0x17C3B2), true, Legwear.Trousers, C(0x20305C), C(0xFF5470), C(0xFFFFFF), false),
         new(C(0x6E452E), Hair.Buns, C(0x20121A), C(0xFF5470), false, Legwear.Trousers, C(0x17C3B2), C(0xFFFFFF), C(0x20305C), true)),
        (new(C(0xC98A5E), Hair.Mohawk, C(0x39FF88), C(0x23232F), true, Legwear.Trousers, C(0x3C3C50), C(0x39FF88), C(0xE8E8F5), true),
         new(C(0xF3C3A0), Hair.Long, C(0xB43CFF), C(0x39FF88), false, Legwear.Shorts, C(0x23232F), C(0xE8E8F5), C(0xB43CFF), false)),
        (new(C(0xF0B892), Hair.Long, C(0xF7CF52), C(0xFFC02E), false, Legwear.Skirt, C(0xE83F3F), C(0xB3261E), C(0xFFFFFF), false),
         new(C(0x8D5A3B), Hair.Cap, C(0x1C1412), C(0xE83F3F), true, Legwear.Shorts, C(0xFFC02E), C(0xFFFFFF), C(0xFFFFFF), true)),
        (new(C(0x6E452E), Hair.Ponytail, C(0x18101E), C(0xF4F4FF), true, Legwear.Flares, C(0x3E7BFA), C(0xFFFFFF), C(0xFF7AC6), true),
         new(C(0xE9AE85), Hair.Afro, C(0xFF7AC6), C(0x3E7BFA), false, Legwear.Flares, C(0xF4F4FF), C(0xFF7AC6), C(0xFFFFFF), false)),
    };

    public static Outfit OutfitFor(int style, bool right)
    {
        var (a, b) = Crews[style % Crews.Length];
        return (style / Crews.Length % 2 == 1) ^ right ? b : a;
    }

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static Color Lit(Color c) => Mix(c, Colors.White, 0.28);
    private static Color Dark(Color c) => Mix(c, C(0x120A24), 0.34);

    private readonly record struct Shape(Geometry Geometry, IBrush Fill, Color Neon, bool Detail = false);

    /// <param name="trailing">The pose a moment earlier: hair and skirt follow it.</param>
    /// <param name="floor">Between the feet.</param>
    /// <param name="height">Standing height.</param>
    /// <param name="beatPhase">0 on the beat: the body dips a little just after it.</param>
    /// <param name="aura">The colour around the dancer, brighter with <paramref name="glow"/> (0..1).</param>
    public static void Draw(DrawingContext ctx, DancePose pose, DancePose trailing, Point floor, double height, Outfit outfit, DancerLook look,
        double beatPhase, Color aura, double glow, double opacity = 1)
    {
        double u = height / 100; // sizes below are in hundredths of the height
        double dip = Math.Sin(Math.PI * Math.Clamp(beatPhase * 1.6, 0, 1)) * 1.6 * u;
        var shapes = Build(pose, trailing, new Point(floor.X, floor.Y + dip * 0.2), u, dip, outfit);

        var whole = new GeometryGroup { FillRule = FillRule.NonZero };
        foreach (var s in shapes) if (!s.Detail) whole.Children.Add(s.Geometry);

        using var _ = ctx.PushOpacity(opacity);
        ctx.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(150, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) } },
            null, floor, 27 * u, 4.5 * u);

        Pen Line(Color c, byte alpha, double width) => new(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), width * u, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        foreach (var (width, alpha) in new[] { (15.0, 16), (10.0, 28), (6.0, 48) })
            ctx.DrawGeometry(null, Line(aura, (byte)(alpha * (0.55 + 0.9 * glow)), width * (0.8 + 0.5 * glow)), whole);

        switch (look)
        {
            case DancerLook.Costumes:
                ctx.DrawGeometry(null, Line(Colors.White, 235, 1.9), whole);
                foreach (var s in shapes) ctx.DrawGeometry(s.Fill, null, s.Geometry);
                break;
            case DancerLook.Neon:
                // Each part hides what is behind it, so crossing arms stay readable.
                // Parts of one colour that follow each other (an arm, a leg) get one outline together.
                var dark = new SolidColorBrush(C(0x0C0A1E));
                var solid = shapes.FindAll(s => !s.Detail);
                for (int from = 0, to; from < solid.Count; from = to)
                {
                    for (to = from + 1; to < solid.Count && solid[to].Neon == solid[from].Neon;) to++;
                    for (int i = from; i < to; i++) ctx.DrawGeometry(null, Line(solid[from].Neon, 90, 3), solid[i].Geometry);
                    for (int i = from; i < to; i++) ctx.DrawGeometry(null, Line(Lit(solid[from].Neon), 255, 1.6), solid[i].Geometry);
                    for (int i = from; i < to; i++) ctx.DrawGeometry(dark, null, solid[i].Geometry);
                }
                break;
            default:
                ctx.DrawGeometry(null, Line(aura, 255, 1.6), whole);
                ctx.DrawGeometry(new SolidColorBrush(C(0x0B0816)), null, whole);
                foreach (var s in shapes) if (s.Neon == LeftHand || s.Neon == RightHand) ctx.DrawGeometry(s.Fill, null, s.Geometry);
                break;
        }
    }

    private static List<Shape> Build(DancePose pose, DancePose trailing, Point floor, double u, double dip, Outfit o)
    {
        static Vector V(DancePose p, Limb l) { var d = p.Direction(l); return new Vector(d.X, -d.Y); }
        const double thigh = 24, shin = 23, torso = 28, upper = 16.5, fore = 15.5;

        double Drop(Limb a, Limb b) => V(pose, a).Y * thigh + V(pose, b).Y * shin;
        double leg = Math.Max(Drop(Limb.LeftThigh, Limb.LeftShin), Drop(Limb.RightThigh, Limb.RightShin)) + 2.5;
        var up = V(pose, Limb.Torso);
        var side = new Vector(-up.Y, up.X); // to the right on screen
        // The hips go the other way than the shoulders, as in a real lean.
        var hips = new Point(floor.X - up.X * 9 * u, floor.Y - leg * u + dip);
        var neck = hips + up * torso * u;
        var chest = hips + up * (torso - 6) * u;
        // The head stays more upright than the body.
        var headUp = new Vector(up.X * 0.55, up.Y);
        var head = neck + headUp * 11.2 * u;
        var lag = V(trailing, Limb.Torso) - up;
        var armLag = (V(trailing, Limb.LeftUpperArm) - V(pose, Limb.LeftUpperArm) + V(trailing, Limb.RightUpperArm) - V(pose, Limb.RightUpperArm)) * 0.12;
        var sway = new Vector((lag.X * 1.8 + armLag.X) * 14, Math.Abs(lag.X) * -4 + armLag.Y * 10) * u;

        var shapes = new List<Shape>();
        void Add(Geometry g, Color c, bool detail = false, Color? neon = null) => shapes.Add(new Shape(g, Gradient(c), neon ?? c, detail));
        void Part(Point a, double ra, Point b, double rb, Color c, Color? neon = null)
        {
            shapes.Add(new Shape(Taper(a, ra * u, b, rb * u), new SolidColorBrush(c), neon ?? c)); // one colour, so that joints don't show
            // A lit edge along the limb gives it volume.
            var d = b - a;
            double len = Math.Max(1e-3, Math.Sqrt(d.X * d.X + d.Y * d.Y));
            var n = new Vector(-d.Y, d.X) / len;
            if (n.X + n.Y > 0) n = -n;
            shapes.Add(new Shape(Taper(a + n * ra * 0.42 * u, ra * 0.26 * u, b + n * rb * 0.42 * u, rb * 0.26 * u), new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), c, true));
        }

        // Hair behind the head.
        if (o.Hair is Hair.Long)
            Add(Blob(head + side * -6.6 * u + headUp * 4 * u, head + side * 6.6 * u + headUp * 4 * u, head + side * 8 * u - headUp * 15 * u + sway, head - side * 8 * u - headUp * 15 * u + sway), Dark(o.HairColour), neon: o.HairColour);
        if (o.Hair is Hair.Ponytail)
        {
            var tie = head + headUp * 6.5 * u;
            var tip = tie + new Vector(0, 15 * u) + side * 9 * u + sway * 1.6;
            Part(tie, 2.6, tie + (tip - tie) * 0.5 + side * 3.4 * u - new Vector(0, 2 * u), 3.8, o.HairColour);
            Part(tie + (tip - tie) * 0.5 + side * 3.4 * u - new Vector(0, 2 * u), 3.8, tip, 1.2, o.HairColour);
        }

        // Legs.
        foreach (bool right in new[] { false, true })
        {
            double s = right ? 1 : -1;
            var hip = hips + side * 4.6 * s * u;
            var knee = hip + V(pose, right ? Limb.RightThigh : Limb.LeftThigh) * thigh * u;
            var ankle = knee + V(pose, right ? Limb.RightShin : Limb.LeftShin) * shin * u;
            bool bare = o.Legs is Legwear.Shorts or Legwear.Skirt;
            var cloth = bare ? o.Skin : o.Bottom;
            var toe = ankle + new Vector(s * 5.2 * u, 1.6 * u);
            Part(knee, 3.7, ankle, o.Legs == Legwear.Flares ? 5.6 : bare ? 2.4 : 3.1, cloth);
            Part(hip, 5.6, knee, 3.9, cloth);
            if (o.Legs == Legwear.Shorts) Part(hip, 6.2, hip + (knee - hip) * 0.55, 5.4, o.Bottom);
            if (bare) Part(ankle + (knee - ankle) * 0.28, 2.9, ankle, 2.7, o.Trim); // socks
            Part(ankle + new Vector(-s * 0.8 * u, 0.6 * u), 3, toe, 2.3, o.Shoes);
            Add(Taper(ankle + new Vector(-s * 2.4 * u, 3.4 * u), 0.75 * u, toe + new Vector(s * 1.2 * u, 1.9 * u), 0.75 * u), o.Trim, true);
        }

        // Body: hips, then the top over them.
        if (o.Legs == Legwear.Skirt)
            Add(Blob(hips + up * 5 * u - side * 5.6 * u, hips + up * 5 * u + side * 5.6 * u,
                hips - up * 11 * u + side * 12 * u + sway, hips - up * 11 * u - side * 12 * u + sway), o.Bottom);
        else Add(Taper(hips - side * 4 * u, 5.4 * u, hips + side * 4 * u, 5.4 * u), o.Bottom);

        Part(neck - up * 2 * u, 2.7, head - headUp * 4 * u, 2.6, Dark(o.Skin));
        if (!o.Sleeves) // a cropped top shows the waist
            Add(Blob(chest - side * 7 * u, chest + side * 7 * u, hips + up * 3 * u + side * 6.4 * u, hips + up * 3 * u - side * 6.4 * u), o.Skin);
        var hem = o.Sleeves ? hips + up * 1 * u : hips + up * 11.5 * u;
        Add(Blob(neck - side * 9.6 * u - up * 1.6 * u, neck + side * 9.6 * u - up * 1.6 * u, hem + side * (o.Sleeves ? 7.4 : 7.2) * u, hem - side * (o.Sleeves ? 7.4 : 7.2) * u), o.Top);
        Add(Taper(hem - side * 6.4 * u, 1.1 * u, hem + side * 6.4 * u, 1.1 * u), o.Trim, true);
        if (o.Sleeves) Add(Taper(neck - up * 3 * u, 0.6 * u, hem, 0.6 * u), o.Trim, true); // a zip
        else Add(Star(hips + up * 19 * u, 3.4 * u, up), o.Trim, true);

        DrawHead(Add, head, headUp, side, sway, u, o);

        // Arms last: they mostly move in front.
        foreach (bool right in new[] { false, true })
        {
            double s = right ? 1 : -1;
            var shoulder = neck + side * 8.8 * s * u - up * 2.6 * u;
            var elbow = shoulder + V(pose, right ? Limb.RightUpperArm : Limb.LeftUpperArm) * upper * u;
            var way = V(pose, right ? Limb.RightForearm : Limb.LeftForearm);
            var wrist = elbow + way * fore * u;
            var hand = right ? RightHand : LeftHand;
            Part(shoulder, o.Sleeves ? 4.3 : 3.7, elbow, o.Sleeves ? 3.5 : 2.8, o.Sleeves ? o.Top : o.Skin);
            Part(elbow, o.Sleeves ? 3.5 : 2.8, wrist, 2.4, o.Sleeves ? o.Top : o.Skin);
            if (!o.Sleeves) Part(shoulder, 4.2, shoulder + (elbow - shoulder) * 0.25, 4.1, o.Top);
            // Gloves up to halfway the forearm, with a thumb.
            var across = new Vector(-way.Y, way.X) * -s;
            Part(elbow + (wrist - elbow) * 0.55, 3.1, wrist, 2.9, hand, hand);
            Part(wrist + way * 1.5 * u, 3.4, wrist + way * 4.6 * u, 2.7, hand, hand);
            Part(wrist + way * 1.2 * u, 1.4, wrist + way * 3.4 * u + across * 3.9 * u, 1.1, hand, hand);
        }
        return shapes;
    }

    private static void DrawHead(Action<Geometry, Color, bool, Color?> add, Point head, Vector up, Vector side, Vector sway, double u, Outfit o)
    {
        void Ball(Point at, double rx, double ry, Color c, bool detail = false) => add(new EllipseGeometry(new Rect(at.X - rx * u, at.Y - ry * u, 2 * rx * u, 2 * ry * u)), c, detail, null);
        Point At(double x, double y) => head + side * x * u + up * y * u;

        if (o.Hair is Hair.Afro)
        {
            Ball(At(0, 4) + sway * 0.2, 12, 11, o.HairColour);
            Ball(At(-6, 1) + sway * 0.2, 6.5, 7, o.HairColour);
            Ball(At(6, 1) + sway * 0.2, 6.5, 7, o.HairColour);
        }
        if (o.Hair is Hair.Buns)
        {
            Ball(At(-6.6, 7) + sway * 0.15, 4, 4, o.HairColour);
            Ball(At(6.6, 7) + sway * 0.15, 4, 4, o.HairColour);
        }
        if (o.Hair is Hair.Mohawk)
            for (int i = 0; i < 5; i++)
                add(Taper(At(0, 4.5), 2.6 * u, At(-7 + i * 3.5, 14 - Math.Abs(i - 2) * 1.7) + sway * 0.4, 0.7 * u), o.HairColour, false, null);
        if (o.Hair is not (Hair.Afro or Hair.Mohawk)) Ball(At(0, 1.3), 7.3, 8, o.HairColour);

        Ball(At(0, -0.9), 6.3, 7.4, o.Skin);
        // Fringe or cap over the forehead.
        if (o.Hair is Hair.Cap)
        {
            add(Blob(At(-7.2, 2.2), At(-5.8, 8.8), At(5.8, 8.8), At(7.2, 2.2)), o.Top, false, null);
            add(Taper(At(-7, 2.4), 1.1 * u, At(9.5, 1.6), 1.1 * u), o.Trim, false, null);
        }
        else if (o.Hair is Hair.Afro) add(Taper(At(-6.2, 3.6), 1.2 * u, At(6.2, 3.6), 1.2 * u), o.Trim, true, null);
        else if (o.Hair is not Hair.Mohawk) add(Blob(At(-6.6, 1.6), At(-4.6, 7.6), At(5.4, 7.6), At(6.6, 3.2)), o.HairColour, true, null);

        if (o.Shades)
        {
            add(Taper(At(-3.1, 0.2), 1.9 * u, At(-2.2, 0.2), 1.9 * u), C(0x15101F), true, null);
            add(Taper(At(2.2, 0.2), 1.9 * u, At(3.1, 0.2), 1.9 * u), C(0x15101F), true, null);
            add(Taper(At(-5.8, 0.9), 0.5 * u, At(5.8, 0.9), 0.5 * u), C(0x15101F), true, null);
            add(Taper(At(-3.6, 0.9), 0.4 * u, At(-2.4, 1.2), 0.4 * u), Colors.White, true, null);
        }
        else
        {
            Ball(At(-2.6, 0), 0.95, 1.3, C(0x1C1226), true);
            Ball(At(2.6, 0), 0.95, 1.3, C(0x1C1226), true);
        }
        // A smile.
        var smile = new StreamGeometry();
        using (var g = smile.Open())
        {
            g.BeginFigure(At(-2.3, -3.6), true);
            g.LineTo(At(2.3, -3.6));
            g.QuadraticBezierTo(At(0, -6.6), At(-2.3, -3.6));
            g.EndFigure(true);
        }
        add(smile, Colors.White, true, null);
    }

    private static IBrush Gradient(Color c) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.2, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.8, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Mix(c, Colors.White, 0.12), 0), new GradientStop(c, 0.45), new GradientStop(Dark(c), 1) },
    };

    /// <summary>Two circles and the band around them: a limb that is thicker at one end.</summary>
    private static Geometry Taper(Point a, double ra, Point b, double rb)
    {
        var d = b - a;
        double len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (len <= Math.Abs(ra - rb) + 0.01)
        {
            var (c, r) = ra > rb ? (a, ra) : (b, rb);
            return new EllipseGeometry(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
        }
        double along = Math.Atan2(d.Y, d.X), open = Math.Acos((ra - rb) / len);
        Point On(Point c, double r, double angle) => new(c.X + Math.Cos(angle) * r, c.Y + Math.Sin(angle) * r);
        var g = new StreamGeometry();
        using (var o = g.Open())
        {
            o.SetFillRule(FillRule.NonZero);
            o.BeginFigure(On(a, ra, along + open), true);
            o.ArcTo(On(a, ra, along - open), new Size(ra, ra), 0, open < Math.PI / 2, SweepDirection.Clockwise);
            o.LineTo(On(b, rb, along - open));
            o.ArcTo(On(b, rb, along + open), new Size(rb, rb), 0, open > Math.PI / 2, SweepDirection.Clockwise);
            o.EndFigure(true);
        }
        return g;
    }

    /// <summary>A four-cornered piece of cloth or hair with rounded corners.</summary>
    private static Geometry Blob(Point a, Point b, Point c, Point d)
    {
        var p = new[] { a, b, c, d };
        var g = new StreamGeometry();
        using var o = g.Open();
        o.SetFillRule(FillRule.NonZero);
        for (int i = 0; i < 4; i++)
        {
            Point before = p[(i + 3) % 4], corner = p[i], after = p[(i + 1) % 4];
            var into = corner + (before - corner) * 0.28;
            if (i == 0) o.BeginFigure(into, true);
            else o.LineTo(into);
            o.QuadraticBezierTo(corner, corner + (after - corner) * 0.28);
        }
        o.EndFigure(true);
        return g;
    }

    private static Geometry Star(Point at, double r, Vector up)
    {
        double from = Math.Atan2(up.Y, up.X);
        var g = new StreamGeometry();
        using var o = g.Open();
        for (int i = 0; i < 10; i++)
        {
            double a = from + i * Math.PI / 5, size = i % 2 == 0 ? r : r * 0.45;
            var p = new Point(at.X + Math.Cos(a) * size, at.Y + Math.Sin(a) * size);
            if (i == 0) o.BeginFigure(p, true);
            else o.LineTo(p);
        }
        o.EndFigure(true);
        return g;
    }
}
