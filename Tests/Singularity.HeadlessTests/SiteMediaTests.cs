using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using Singularity.Configuration;
using Singularity.Contracts.Song;
using Singularity.Karaoke;
using Singularity.Karaoke.Dance;
using Singularity.Karaoke.Display;
using Singularity.Karaoke.Pitch;
using Singularity.Karaoke.Scoring;
using Singularity.Services.Karaoke.Dance;
using Singularity.Services.Karaoke.Ingest;
using Singularity.ViewModels.Karaoke;
using Singularity.Views.Avalonia.Karaoke;
using SkiaSharp;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>
/// The moving pictures and photos on the website (site/), drawn by the real app with the <see cref="DemoSongs"/> and a
/// made-up music video. Does nothing unless SITE_MEDIA_DIR is set; site/update-media.sh sets it and makes the files.
/// </summary>
public class SiteMediaTests
{
    private const int Fps = 30;
    private static readonly string? Folder = Environment.GetEnvironmentVariable("SITE_MEDIA_DIR") is { Length: > 0 } dir ? dir : null;

    [Theory]
    [InlineData("sing", 1, 22, 0, null, DancerLook.Costumes)]
    [InlineData("duel", 2, 10, 1, null, DancerLook.Costumes)]
    [InlineData("dance", 2, 9, 2, DancerPlace.Sides, DancerLook.Costumes)]
    [InlineData("neon", 1, 12, 3, DancerPlace.Behind, DancerLook.Neon)]
    public void Clip(string name, int players, int song, int scene, DancerPlace? dancers, DancerLook look)
    {
        if (Folder is null) return;
        var frames = new List<Bitmap>();
        HeadlessUi.Run(ui =>
        {
            var (width, height) = (ui.Window.Width, ui.Window.Height);
            (ui.Window.Width, ui.Window.Height) = (1280, 720);
            var entry = ui.OpenSongSelect().Songs[song].Entry;
            var vm = ui.Services.GetRequiredService<SingViewModel>();
            vm.Start(entry);
            ui.Open("Sing");
            ui.Until(() => vm.Backdrop is not null, "the backdrop");
            var stage = ui.Window.GetVisualDescendants().OfType<SingStage>().Single();
            var take = new Take(entry.Song, players);
            var routine = DanceRoutine.Create(entry.Song, BeatTracker.FromChart(entry.Song.Bpm, entry.Song.GapMs, 60_000));
            var picture = new Scene(scene);

            // Two lines, from the start of the second; a short run-up lets the easing settle first.
            double from = take.LineStartMs(1) - 250, to = take.LineStartMs(3) - 250;
            int runUp = 15, count = (int)((to - from) / 1000 * Fps);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = -runUp; i < count; i++)
            {
                double ms = from + i * 1000.0 / Fps;
                var pixels = picture.At(ms / 1000);
                vm.Colours.Follow(pixels, Scene.Width, Scene.Height);
                vm.Status = "";
                stage.Still = take.At(ms) with { Video = Scene.Bitmap(pixels) };
                vm.HasDancers = dancers is not null;
                if (dancers is { } place) vm.DanceFrame = Dance(routine, ms, players, place, look);
                Tick();
                Tick();
                var frame = ui.Window.CaptureRenderedFrame();
                if (i >= 0) frames.Add(frame!);
                // The stage eases by the clock on the wall, so the frames are taken in real time where the machine can.
                int wait = (int)((i + runUp + 1) * 1000.0 / Fps - clock.ElapsedMilliseconds);
                if (wait > 0) Thread.Sleep(wait);
            }
            vm.HasDancers = false;
            vm.BackCommand.Execute(null);
            (ui.Window.Width, ui.Window.Height) = (width, height);
            ui.Settle();
        });
        Save(name, frames);
    }

    /// <summary>The projector between songs, moving along the covers.</summary>
    [Fact]
    public void Browse()
    {
        if (Folder is null) return;
        var frames = new List<Bitmap>();
        HeadlessUi.Run(ui =>
        {
            var vm = ui.OpenSongSelect();
            vm.SelectedSong = vm.Songs[8];
            foreach (var (song, singer) in new[] { (2, "Sam"), (13, "Robin"), (9, "Alex") })
            {
                vm.QueueName = singer;
                vm.AddToQueueCommand.Execute(vm.Songs[song]);
            }
            var stage = new Window { Width = 1280, Height = 720, Content = new StageBrowseView { DataContext = vm.Browse } };
            stage.Show();
            ui.Settle(1500);
            foreach (int song in new[] { 9, 10, 11, 12, 11, 10, 9, 8 })
            {
                vm.SelectedSong = vm.Songs[song];
                for (int i = 0; i < Fps; i++)
                {
                    ui.Settle(20);
                    frames.Add(stage.CaptureRenderedFrame()!);
                }
            }
            stage.Close();
            foreach (var queued in vm.UpNext.ToList()) vm.RemoveQueuedCommand.Execute(queued);
        });
        Save("browse", frames);
    }

    /// <summary>The Add songs page with a song at every step.</summary>
    [Fact]
    public void AddSongs() => HeadlessUi.Run(ui =>
    {
        if (Folder is null) return;
        var offline = typeof(RuntimeOptions).GetProperty(nameof(RuntimeOptions.Offline))!;
        offline.SetValue(null, false); // hides the note that Soulseek isn't connected; nothing here connects
        try
        {
            using var ingest = ActivatorUtilities.CreateInstance<KaraokeIngestService>(ui.Services, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json"));
            var vm = ActivatorUtilities.CreateInstance<AddSongsViewModel>(ui.Services, ingest);
            var window = new Window { Width = 1040, Height = 720, Content = new AddSongsPage(vm) };
            window.Show();
            ui.Settle();
            foreach (var item in new[]
            {
                new IngestItem("1", "Nova Kane", "Gravity Is a Rumour", IngestState.Building, IngestStage.GeneratingChart, 0.62),
                new IngestItem("2", "Paper Tigers", "Bite", IngestState.InQueue),
                new IngestItem("3", "Rosa Winter", "Snowblind", IngestState.Downloading),
                new IngestItem("4", "Sundial", "Half Past Forever", IngestState.Searching),
                new IngestItem("5", "Velvet Static", "Afterglow", IngestState.Ready, Tier: QualityTier.APlus),
                new IngestItem("6", "Mercury Street", "Say It Back", IngestState.Ready, Tier: QualityTier.A),
            })
            {
                var row = new IngestRowViewModel(item.Key, $"{item.Artist} - {item.Title}");
                row.Update(item);
                vm.Rows.Add(row);
            }
            vm.RaisePropertyChanged(nameof(vm.HasRows));
            Shoot(ui, window, "add-songs");
            window.Close();
        }
        finally { offline.SetValue(null, true); }
    });

    [Fact]
    public void Photos() => HeadlessUi.Run(ui =>
    {
        if (Folder is null) return;
        var vm = ui.OpenSongSelect();
        vm.SelectedSong = vm.Songs[10];
        foreach (var (song, singer) in new[] { (2, "Sam"), (13, "Robin"), (9, "Alex") })
        {
            vm.QueueName = singer;
            vm.AddToQueueCommand.Execute(vm.Songs[song]);
        }
        ui.Until(() => vm.Browse.LargeCover is not null, "the large cover");
        Shoot(ui, ui.Window, "song-select");
        foreach (var queued in vm.UpNext.ToList()) vm.RemoveQueuedCommand.Execute(queued);

        var sing = ui.Services.GetRequiredService<SingViewModel>();
        sing.Start(vm.Songs[9].Entry);
        ui.Open("Sing");
        ui.Until(() => sing.Backdrop is not null, "the backdrop");
        PlayerResult Of(string name, int score, int player, string dance, string high) => new(name, score, ScoreTitles.For(score),
            $"{score - 2230 - int.Parse(dance):N0}", "1,360", "870", "6 perfect, 39 great of 46 lines · 92% on time", high, player, dance);
        sing.PublishResults(new[] { Of("Sam", 8730, 1, "+640", "New high score!"), Of("Robin", 5210, 2, "+210", ""), Of("Alex", 7340, 3, "+480", "") });
        ui.Settle(2200);
        Shoot(ui, ui.Window, "results");
        sing.BackCommand.Execute(null);
        ui.Settle();
    });

    private static void Tick()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Shoot(HeadlessUi ui, Window window, string name)
    {
        ui.Settle(600);
        using var frame = window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(Directory.CreateDirectory(Folder!).FullName, name + ".png"));
    }

    private static void Save(string name, List<Bitmap> frames)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder!, name)).FullName;
        Parallel.For(0, frames.Count, i =>
        {
            frames[i].Save(Path.Combine(folder, $"{i:0000}.png"));
            frames[i].Dispose();
        });
    }

    private static DanceFrame Dance(DanceRoutine routine, double ms, int players, DancerPlace place, DancerLook look)
    {
        int next = routine.NextIndex(ms);
        var last = next > 0 ? routine.Hits[next - 1] : null;
        DanceRating Rate(int p, int d) => ((next * 3 + p * 5 + d * 2) % 5) switch { 0 => DanceRating.Good, _ => DanceRating.Perfect };
        var teams = Enumerable.Range(1, players).Select(p => new DanceTeamView(p, 340 + next * (22 - p * 4),
            Enumerable.Range(0, 2).Select(d => new DancerView(true, Rate(p, d), last is null ? 9999 : ms - last.TimeMs, 0.9 - 0.1 * d, last?.IsGold == true)).ToList())).ToList();
        return new DanceFrame(new DanceView(routine.At(ms), routine.At(ms - 120), routine.BeatPhase(ms), routine.Style,
            routine.Hits.Where(h => h.TimeMs >= ms - 200 && h.TimeMs < ms + 4000).ToList(), ms, teams), BodySourceState.Watching, 2 * players, place, look);
    }

    /// <summary>Made-up singers: player 1 sings well, player 2 slips now and then.</summary>
    private sealed class Take(Contracts.UltraStar.UltraStarSong song, int players)
    {
        private readonly LyricsTimeline _lyrics = new(song.Voices[0]);
        private readonly SongMap _map = SongMap.For(song, song.MillisecondsPerBeat * 6 * 59);
        private readonly List<int> _starts = song.Voices[0].Notes.Where(n => n.Type != Contracts.UltraStar.NoteType.LineBreak)
            .Chunk(8).Select(line => line[0].StartBeat).ToList();

        public double LineStartMs(int line) => _starts[line] * song.MillisecondsPerBeat;

        public StageSnapshot At(double ms)
        {
            double beat = ms / song.MillisecondsPerBeat;
            var frame = _lyrics.At(beat);
            var lane = frame.Current is { } current ? new NoteLaneLayout(current, song.Voices[0].Notes) : null;
            int line = Math.Max(0, _starts.FindLastIndex(s => s <= beat));
            PlayerSnapshot Singer(int player)
            {
                bool On(int b) => player == 1 || b % 23 > 3;
                double Off(double b) => (player == 1 ? 0.12 : 0.3) * Math.Sin(b * 0.55 + player);
                var hits = lane is null ? new List<BeatJudgement>() : lane.Notes
                    .SelectMany(n => Enumerable.Range(n.StartBeat, n.DurationBeats).Select(b => new BeatJudgement(n, b, 1, Off(b))))
                    .Where(h => h.Beat < beat && On(h.Beat)).ToList();
                double? midi = lane?.TargetAt(beat)?.MidiTone;
                PitchReading? pitch = midi is { } m
                    ? new PitchReading(beat, new PitchEstimate(440 * Math.Pow(2, (m + Off(beat) + (On((int)beat) ? 0 : 1.5) - 69) / 12), 0.98, -18)) : null;
                int score = (player == 1 ? 4120 : 3480) + line * (player == 1 ? 690 : 540) + hits.Count * (player == 1 ? 13 : 11);
                double ended = _starts[line] - 5; // when the line before this one ended
                var last = line == 0 ? null : new LineResult(line - 1, 0.95, player == 1 || line == 3 ? LineRating.Perfect : LineRating.Great, 90);
                return new PlayerSnapshot(player, 0, frame, lane, hits, pitch, score, last, beat - ended);
            }
            return new StageSnapshot(beat, Enumerable.Range(1, players).Select(Singer).ToList(), false, null, 1, SongProgress: beat / (6 * 59), Map: _map,
                PositionMs: ms, MsPerBeat: song.MillisecondsPerBeat);
        }
    }

    /// <summary>A made-up music video: a city across the water at night, in four colourings.</summary>
    private sealed class Scene(int kind)
    {
        public const int Width = 1280, Height = 720;

        private static readonly (uint Top, uint Low, uint Sun, uint Sea, uint Near)[] Colours =
        {
            (0xFF1A0B4B, 0xFFFF5C7A, 0xFFFFD27A, 0xFF2A1160, 0xFF120632),
            (0xFF031B3D, 0xFF12A5B8, 0xFFC9FFF2, 0xFF05294F, 0xFF02122B),
            (0xFF3A0CA3, 0xFFFF8A4C, 0xFFFFF0A8, 0xFF4A1191, 0xFF1C0650),
            (0xFF02140F, 0xFF1E6B73, 0xFF7DFFC4, 0xFF03261F, 0xFF010C0A),
        };

        private readonly SKSurface _surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));

        public byte[] At(double seconds)
        {
            var c = _surface.Canvas;
            var (top, low, sun, sea, near) = Colours[kind];
            const float horizon = 440;
            Fill(c, 0, horizon, top, low);
            using (var star = new SKPaint { IsAntialias = true })
            {
                var random = new Random(7);
                for (int i = 0; i < 90; i++)
                {
                    float x = random.Next(Width), y = random.Next(230);
                    star.Color = SKColors.White.WithAlpha((byte)(90 + 80 * Math.Sin(seconds * 2 + i)));
                    c.DrawCircle(x, y, 0.8f + i % 3 * 0.5f, star);
                }
            }
            float sunX = 780, sunY = 330 + 6 * (float)Math.Sin(seconds * 0.5);
            using (var glow = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(sunX, sunY), 420, new[] { new SKColor(sun).WithAlpha(150), new SKColor(sun).WithAlpha(0) }, null, SKShaderTileMode.Clamp) })
                c.DrawRect(0, 0, Width, horizon, glow);
            using (var disc = new SKPaint { Color = new SKColor(sun), IsAntialias = true }) c.DrawCircle(sunX, sunY, 150, disc);
            Skyline(c, 11, 34, 70, 190, Mix(low, near, 0.45f), sun, 60, seconds, (float)(seconds * 3));
            Skyline(c, 5, 52, 50, 130, Mix(low, near, 0.8f), sun, 130, seconds, (float)(seconds * 9));
            Fill(c, horizon, Height, sea, near);
            using var ripple = new SKPaint { IsAntialias = true };
            var rows = new Random(3);
            for (int i = 0; i < 70; i++)
            {
                float y = horizon + 4 + (float)Math.Pow(i / 70.0, 1.6) * 270;
                float half = (40 + rows.Next(150)) * (1 + (y - horizon) / 300), shift = (float)Math.Sin(seconds * 1.6 + i * 1.3) * (10 + i / 3f);
                ripple.Color = new SKColor(sun).WithAlpha((byte)(130 - i));
                c.DrawRoundRect(sunX - half + shift, y, half * 2, 2 + i / 22f, 2, 2, ripple);
            }
            c.Flush();
            var pixels = new byte[Width * Height * 4];
            using var pixmap = _surface.PeekPixels();
            for (int y = 0; y < Height; y++) Marshal.Copy(pixmap.GetPixels() + y * pixmap.RowBytes, pixels, y * Width * 4, Width * 4);
            return pixels;

            void Skyline(SKCanvas canvas, int seed, int width, int min, int max, SKColor body, uint light, byte lit, double at, float drift)
            {
                var random = new Random(seed);
                using var wall = new SKPaint { Color = body };
                using var window = new SKPaint();
                for (float x = -60 - drift; x < Width + 200; )
                {
                    float wide = width + random.Next(width), tall = min + random.Next(max - min);
                    canvas.DrawRect(x, horizon - tall, wide + 1, tall, wall);
                    for (float wy = horizon - tall + 10; wy < horizon - 8; wy += 14)
                        for (float wx = x + 7; wx < x + wide - 8; wx += 12)
                        {
                            int seedOf = random.Next(1000);
                            if (seedOf % 3 != 0) continue;
                            window.Color = new SKColor(light).WithAlpha((byte)(lit * (seedOf % 11 == 0 ? 0.6 + 0.4 * Math.Sin(at * 3 + seedOf) : 1)));
                            canvas.DrawRect(wx, wy, 5, 7, window);
                        }
                    x += wide;
                }
            }
        }

        private static void Fill(SKCanvas c, float from, float to, uint a, uint b)
        {
            using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, from), new SKPoint(0, to), new[] { new SKColor(a), new SKColor(b) }, null, SKShaderTileMode.Clamp) };
            c.DrawRect(0, from, Width, to - from, paint);
        }

        private static SKColor Mix(uint a, uint b, float t)
        {
            var (x, y) = (new SKColor(a), new SKColor(b));
            return new SKColor((byte)(x.Red + (y.Red - x.Red) * t), (byte)(x.Green + (y.Green - x.Green) * t), (byte)(x.Blue + (y.Blue - x.Blue) * t));
        }

        public static WriteableBitmap Bitmap(byte[] pixels)
        {
            var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using var buffer = bitmap.Lock();
            for (int y = 0; y < Height; y++) Marshal.Copy(pixels, y * Width * 4, buffer.Address + y * buffer.RowBytes, Width * 4);
            return bitmap;
        }
    }
}
