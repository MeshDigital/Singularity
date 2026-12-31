using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Singularity.ViewModels.Karaoke;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>The colours behind the app: from the song, from its video, or picked by the user.</summary>
public class ColourTests
{
    private const int Width = 640, Height = 360;

    /// <summary>A made-up video frame: a sunset over a sea, or one flat colour.</summary>
    internal static byte[] Frame(Color? flat = null)
    {
        var pixels = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double v = (double)y / Height, dx = x - 440, dy = y - 170;
                var c = flat ?? (dx * dx + dy * dy < 5600 && v < 0.62 ? Color.FromRgb(255, 226, 150)
                    : v < 0.62 ? Color.FromRgb((byte)(120 + 130 * v / 0.62), (byte)(50 + 90 * v / 0.62), (byte)(110 - 40 * v))
                    : Color.FromRgb((byte)(20 + 60 * (y / 7 % 2) * (Math.Abs(dx) < 110 ? 2 : 0.2)), (byte)(70 + 14 * (y / 7 % 2)), 120));
                int i = (y * Width + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (c.B, c.G, c.R, 255);
            }
        return pixels;
    }

    internal static WriteableBitmap Picture(byte[] pixels)
    {
        var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        for (int y = 0; y < Height; y++) Marshal.Copy(pixels, y * Width * 4, buffer.Address + y * buffer.RowBytes, Width * 4);
        return bitmap;
    }

    [Fact]
    public void TheVideosColours_AreFollowed_WithoutFlashing()
    {
        var colours = new StageColours(null, _ => { });
        Assert.Null(colours.OverVideo);
        colours.Follow(Frame(Colors.Red), Width, Height);
        Assert.Equal(Colors.Red, colours.OverVideo!.Value.Top);

        var blue = Frame(Colors.Blue);
        for (int i = 0; i < 10; i++) colours.Follow(blue, Width, Height); // the next sample is taken on the 11th frame
        var soon = colours.OverVideo!.Value.Top;
        Assert.InRange(soon.R, 200, 254); // on its way, not there at once
        for (int i = 0; i < 200; i++) colours.Follow(blue, Width, Height);
        Assert.Equal(Colors.Blue, colours.OverVideo!.Value.Top);

        colours.EndSong();
        Assert.NotNull(colours.ResultsBackground);
        colours.StartSong(); // the next song starts clean
        Assert.Null(colours.OverVideo);
        Assert.Null(colours.ResultsBackground);
    }

    [Fact]
    public async Task APickedGradient_StaysForEverySong_AndIsSaved()
    {
        string? saved = null;
        var colours = new StageColours("nonsense", s => saved = s);
        Assert.Equal(StageColours.FromSong, colours.Selected.Key);
        Assert.Null(colours.Background);

        colours.Selected = colours.Choices.Single(c => c.Key == StageColours.Own);
        colours.Hue1 = 200;
        colours.Hue2 = 20;
        var picked = colours.OverVideo;
        colours.Follow(Frame(Colors.Red), Width, Height);
        Assert.Equal(picked, colours.OverVideo);
        Assert.NotNull(colours.Background);

        for (int i = 0; i < 100 && saved is null; i++) await Task.Delay(50);
        Assert.Equal("Own:200:20", saved);
        var again = new StageColours(saved, _ => { });
        Assert.Equal(picked, again.OverVideo);
    }

    [Fact]
    public void EveryBand_IsDarkEnoughForWhiteText()
    {
        foreach (var c in new[] { Colors.White, Colors.Yellow, Colors.Cyan, Colors.Red, Color.FromRgb(200, 200, 190) })
        {
            var deep = StageColours.Deep(c);
            Assert.True(Math.Max(deep.R, Math.Max(deep.G, deep.B)) <= 67, $"{c} became {deep}");
        }
    }

    [Fact]
    public void ThePickedGradient_ShowsOnSongSelect() => HeadlessUi.Run(ui =>
    {
        var vm = ui.OpenSongSelect();
        try
        {
            vm.Colours.Selected = vm.Colours.Choices.Single(c => c.Key == "Sunset");
            ui.Settle();
            Assert.Contains(ui.Window.GetVisualDescendants().OfType<Border>(), b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, vm)
                && b.Background is ImmutableLinearGradientBrush { GradientStops: [var first, _] } && first.Color == vm.Colours.Picked!.Value.From);
            ui.Photo("colours-song-select");
            vm.Colours.Selected = vm.Colours.Choices.Single(c => c.Key == StageColours.Own);
            var stage = ui.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "StageButton");
            stage.Flyout!.ShowAt(stage);
            ui.Settle();
            ui.Photo("colours-picker", TopLevel.GetTopLevel(((Flyout)stage.Flyout).Content as Control));
            stage.Flyout.Hide();
        }
        finally { vm.Colours.Selected = vm.Colours.Choices[0]; }
    });
}
