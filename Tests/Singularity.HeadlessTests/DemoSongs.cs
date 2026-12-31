using System.Text;
using SkiaSharp;

namespace Singularity.HeadlessTests;

/// <summary>
/// A made-up song collection on disk (UltraStar folders with a chart, a second of silence and a drawn cover), so pages
/// can be tested and photographed without anyone's real songs or cover art.
/// </summary>
internal static class DemoSongs
{
    private static readonly (string Artist, string Title, int Year, string Language, uint A, uint B)[] Songs =
    {
        ("Ada Vance", "Midnight Arcade", 2019, "English", 0xFF1B0A3C, 0xFFFF3D7F),
        ("Bright Harbour", "Lanterns", 2014, "English", 0xFF0B2A3A, 0xFFFFB347),
        ("Cassette Kids", "Rewind the Summer", 2021, "English", 0xFFFF7A45, 0xFFFFE27A),
        ("Coral & The Tides", "Salt on My Skin", 2017, "English", 0xFF006D77, 0xFF83E5D8),
        ("Delta Motel", "Vacancy", 2008, "English", 0xFF2B0B12, 0xFFE5383B),
        ("Dernier Métro", "Encore une nuit", 2011, "French", 0xFF10183A, 0xFF7AA2FF),
        ("Echo Parade", "Paper Crowns", 2016, "English", 0xFFF2C14E, 0xFF7B2D8B),
        ("Fable & Finch", "The Long Way Home from Everywhere We Ever Went", 2012, "English", 0xFF223D2B, 0xFFB7E08A),
        ("Glasshouse", "Hold the Light", 2020, "English", 0xFF14213D, 0xFFA8DADC),
        ("Hotel Lunar", "Room Service", 2003, "English", 0xFF3A0CA3, 0xFFF72585),
        ("Indigo Riot", "Loud", 2022, "English", 0xFF0D0221, 0xFF2DE2E6),
        ("Juniper Lane", "Kitchen Dancing", 2018, "English", 0xFFE76F51, 0xFFF4F1DE),
        ("Klangwerk", "Neonregen", 1984, "German", 0xFF08141E, 0xFF39FF88),
        ("Los Faroles", "Bailando sola", 2015, "Spanish", 0xFFB5179E, 0xFFFFC857),
        ("Mercury Street", "Say It Back", 1996, "English", 0xFF3D405B, 0xFFE07A5F),
        ("Nova Kane", "Gravity Is a Rumour", 2023, "English", 0xFF000814, 0xFFFFD60A),
        ("Old Friends Club", "Last Orders", 1979, "English", 0xFF432818, 0xFFFFE6A7),
        ("Paper Tigers", "Bite", 2006, "English", 0xFFD00000, 0xFFFFBA08),
        ("Quiet Machines", "Static", 2010, "English", 0xFF1D1D1F, 0xFFBFC0C0),
        ("Rosa Winter", "Snowblind", 2013, "English", 0xFF5E7CE2, 0xFFF1F5FF),
        ("Sundial", "Half Past Forever", 1988, "English", 0xFF7F2982, 0xFFF7717D),
        ("The Understudies", "Break a Leg", 2005, "English", 0xFF641220, 0xFFF4D58D),
        ("Velvet Static", "Afterglow", 2024, "English", 0xFF240046, 0xFFFF9E00),
        ("Zuiderlicht", "Tot de zon opkomt", 2001, "Dutch", 0xFF003049, 0xFFF77F00),
    };

    public static int Count => Songs.Length;

    public static void Write(string root)
    {
        for (int i = 0; i < Songs.Length; i++)
        {
            var s = Songs[i];
            var folder = Path.Combine(root, $"{s.Artist} - {s.Title}");
            Directory.CreateDirectory(folder);
            WriteCover(Path.Combine(folder, "cover.jpg"), i, new SKColor(s.A), new SKColor(s.B));
            File.WriteAllBytes(Path.Combine(folder, "song.wav"), SilentWav());
            File.WriteAllText(Path.Combine(folder, "song.txt"), Chart(s.Artist, s.Title, s.Year, s.Language));
        }
    }

    private static string Chart(string artist, string title, int year, string language)
    {
        var t = new StringBuilder();
        t.AppendLine($"#TITLE:{title}").AppendLine($"#ARTIST:{artist}").AppendLine($"#YEAR:{year}").AppendLine($"#LANGUAGE:{language}")
            .AppendLine("#MP3:song.wav").AppendLine("#COVER:cover.jpg").AppendLine("#BPM:240").AppendLine("#GAP:0");
        (int Length, int Pitch, char Type)[] line = { (3, 4, ':'), (3, 6, ':'), (6, 9, ':'), (5, 8, ':'), (3, 6, ':'), (3, 4, ':'), (8, 6, ':'), (16, 11, '*') };
        // Made-up words, a syllable per note; a trailing space ends a word.
        string[][] words =
        {
            new[] { "We ", "were ", "danc", "ing ", "in ", "the ", "red ", "light" },
            new[] { "All ", "the ", "win", "dows ", "turned ", "to ", "gold ", "now" },
            new[] { "Hear ", "the ", "roof", "tops ", "sing ", "it ", "back, ", "love" },
            new[] { "We ", "were ", "danc", "ing ", "in ", "the ", "red ", "light" },
            new[] { "Not ", "a ", "tax", "i ", "left ", "to ", "take ", "home" },
            new[] { "So ", "we're ", "stay", "ing ", "for ", "the ", "sun", "rise" },
        };
        int beat = 0;
        foreach (var text in words)
        {
            for (int n = 0; n < line.Length; n++)
            {
                t.AppendLine($"{line[n].Type} {beat} {line[n].Length} {line[n].Pitch} {text[n]}");
                beat += line[n].Length + 1;
            }
            t.AppendLine($"- {beat}");
            beat += 4;
        }
        return t.AppendLine("E").ToString();
    }

    private static byte[] SilentWav()
    {
        const int rate = 8000;
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write("RIFF"u8); w.Write(36 + rate * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(rate * 2); w.Write(new byte[rate * 2]);
        return m.ToArray();
    }

    /// <summary>A simple poster in the song's two colours; the shape changes from song to song.</summary>
    private static void WriteCover(string path, int i, SKColor a, SKColor b)
    {
        const int size = 600;
        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        var c = surface.Canvas;
        using var ground = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(size, size),
                new[] { a, Mix(a, b, 0.35f) }, null, SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, size, size, ground);
        using var ink = new SKPaint { Color = b, IsAntialias = true };
        using var line = new SKPaint { Color = b, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 16 };
        switch (i % 6)
        {
            case 0:
                c.DrawCircle(300, 330, 170, ink);
                using (var cut = new SKPaint { Color = a })
                    for (int y = 340; y < 520; y += 34) c.DrawRect(100, y, 400, 6 + (y - 340) / 12f, cut);
                break;
            case 1:
                for (int r = 40; r < 420; r += 48) c.DrawCircle(300, 600, r, line);
                break;
            case 2:
                for (int k = 0; k < 7; k++) c.DrawRect(70 + k * 68, 480 - 60 * (1 + (k * 5 + i) % 6), 44, 60 * (1 + (k * 5 + i) % 6), ink);
                break;
            case 3:
                using (var p = new SKPath())
                {
                    p.MoveTo(300, 90); p.LineTo(510, 470); p.LineTo(90, 470); p.Close();
                    c.DrawPath(p, ink);
                }
                break;
            case 4:
                c.DrawCircle(230, 300, 150, ink);
                using (var o = new SKPaint { Color = Mix(a, b, 0.6f).WithAlpha(210), IsAntialias = true }) c.DrawCircle(380, 300, 150, o);
                break;
            default:
                c.RotateDegrees(-24, 300, 300);
                for (int y = 60; y < 560; y += 90) c.DrawRoundRect(60 + y % 140, y, 360, 44, 22, 22, ink);
                break;
        }
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));
}
