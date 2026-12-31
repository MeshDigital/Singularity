using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Singularity.Karaoke.Dance;

namespace Singularity.Views.Avalonia.Karaoke.Dance;

/// <summary>The people the Kinect sees, as in a mirror, each with what they are taken for. Clicking someone corrects it.</summary>
public sealed class PeopleView : Control
{
    public static readonly StyledProperty<IReadOnlyList<SeenPerson>?> PeopleProperty =
        AvaloniaProperty.Register<PeopleView, IReadOnlyList<SeenPerson>?>(nameof(People));

    static PeopleView() => AffectsRender<PeopleView>(PeopleProperty);

    public PeopleView() => Cursor = new Cursor(StandardCursorType.Hand);

    public IReadOnlyList<SeenPerson>? People
    {
        get => GetValue(PeopleProperty);
        set => SetValue(PeopleProperty, value);
    }

    public event Action<SeenPerson>? PersonClicked;

    /// <summary>What the sensor sees at about 2.5 m, in metres; the picture is this wide.</summary>
    private const double Width3m = 3.6;

    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#14141F"));
    private static readonly IBrush Singer = new SolidColorBrush(Color.Parse("#FF5FA2")), Dancer = new SolidColorBrush(Color.Parse("#4CC9F0")), Other = new SolidColorBrush(Color.Parse("#8888AA"));

    private static readonly (BodyJoint, BodyJoint)[] Bones =
    {
        (BodyJoint.Neck, BodyJoint.SpineShoulder), (BodyJoint.SpineShoulder, BodyJoint.SpineBase),
        (BodyJoint.SpineShoulder, BodyJoint.ShoulderLeft), (BodyJoint.ShoulderLeft, BodyJoint.ElbowLeft), (BodyJoint.ElbowLeft, BodyJoint.WristLeft),
        (BodyJoint.SpineShoulder, BodyJoint.ShoulderRight), (BodyJoint.ShoulderRight, BodyJoint.ElbowRight), (BodyJoint.ElbowRight, BodyJoint.WristRight),
        (BodyJoint.SpineBase, BodyJoint.HipLeft), (BodyJoint.HipLeft, BodyJoint.KneeLeft), (BodyJoint.KneeLeft, BodyJoint.AnkleLeft),
        (BodyJoint.SpineBase, BodyJoint.HipRight), (BodyJoint.HipRight, BodyJoint.KneeRight), (BodyJoint.KneeRight, BodyJoint.AnkleRight),
    };

    /// <summary>The spot for a joint: seen from the person's own height, whatever the sensor's.</summary>
    private Point At(Body body, BodyJoint joint)
    {
        double scale = Math.Min(Bounds.Width / Width3m, (Bounds.Height - 30) / 2.3);
        var p = body[joint];
        return new Point(Bounds.Width / 2 + p.X * scale, Bounds.Height * 0.55 - (p.Y - body[BodyJoint.SpineBase].Y) * scale);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Back, null, new RoundedRect(new Rect(Bounds.Size), 8));
        foreach (var person in People ?? Array.Empty<SeenPerson>())
        {
            var colour = person.Role switch { PersonRole.Singer => Singer, PersonRole.Dancer => Dancer, _ => Other };
            var pen = new Pen(colour, 6, lineCap: PenLineCap.Round);
            foreach (var (from, to) in Bones)
                if (person.Body.TrackingOf(from) != JointTracking.None && person.Body.TrackingOf(to) != JointTracking.None)
                    context.DrawLine(pen, At(person.Body, from), At(person.Body, to));
            var head = At(person.Body, BodyJoint.Head);
            context.DrawEllipse(colour, null, head, 11, 11);
            string text = person.Role switch
            {
                PersonRole.Singer => "Singer",
                PersonRole.Dancer => $"Dancer for player {person.Lead}",
                _ => "Not dancing",
            };
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 13, colour);
            context.DrawText(label, new Point(head.X - label.Width / 2, Math.Max(4, head.Y - 32)));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        double x = e.GetPosition(this).X;
        var nearest = (People ?? Array.Empty<SeenPerson>()).OrderBy(p => Math.Abs(At(p.Body, BodyJoint.SpineMid).X - x)).FirstOrDefault();
        if (nearest is not null && Math.Abs(At(nearest.Body, BodyJoint.SpineMid).X - x) < 60) PersonClicked?.Invoke(nearest);
    }
}
