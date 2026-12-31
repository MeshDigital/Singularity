using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Singularity.ViewModels.Karaoke;

/// <summary>Backdrops made from cover art.</summary>
internal static class CoverArt
{
    private const int BackdropSize = 192;

    /// <summary>
    /// The cover, already blurred, as a small picture to stretch over a whole screen. Blurring once here instead of
    /// with a BlurEffect matters on the stage: an effect behind moving notes is worked out again on every frame.
    /// Null when the cover can't be read.
    /// </summary>
    public static Bitmap? Backdrop(string path)
    {
        try
        {
            using var full = SKBitmap.Decode(path);
            if (full is null) return null;
            var info = new SKImageInfo(BackdropSize, BackdropSize, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var small = full.Resize(info, SKFilterQuality.Medium);
            if (small is null) return null;
            using var target = new SKBitmap(info);
            using (var canvas = new SKCanvas(target))
            using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(16, 16, SKShaderTileMode.Clamp) })
                canvas.DrawBitmap(small, 0, 0, paint);
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, target.GetPixels(), new PixelSize(info.Width, info.Height),
                new Vector(96, 96), target.RowBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            Serilog.Log.Debug(ex, "No backdrop from {Path}", path);
            return null;
        }
    }
}
