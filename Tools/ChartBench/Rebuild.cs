using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Singularity.Contracts.Inference;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Scoring;
using Singularity.Karaoke.Sync;

namespace Singularity.Tools.ChartBench;

/// <summary>The worker's raw output for a song, saved by the bench so charts can be rebuilt without it.</summary>
public sealed record SavedAnalysis(double TempoBpm, IReadOnlyList<LyricLine> Lines);

/// <summary>
/// Rebuilds each benchmarked song's chart from its saved analysis with other settings (the minimum grid BPM, and a
/// shift of the whole chart in ms), applies the import's pitch correction from the singer (<see cref="ChartMelody"/>),
/// and compares with the human chart: timing (note starts within 50 and 100 ms) and pitch, as medians per setting.
/// The first setting is the baseline: the others also show how many songs they made better and worse. The medians are
/// repeated for every other song, so a setting picked on one half can be confirmed on the other. Per-song numbers go
/// to rebuild.csv in the output folder.
/// </summary>
public static class Rebuild
{
    public static void Run(string songsDir, string outDir, IReadOnlyList<double> grids, IReadOnlyList<int> shifts)
    {
        var settings = shifts.SelectMany(s => grids.Select(g => (Grid: g, ShiftMs: s))).Distinct().ToList();
        var results = settings.ToDictionary(x => x, _ => new List<ChartComparison>());
        var csv = new StringBuilder("song,min_grid_bpm,shift_ms,recall50,recall100,precision100,onset_err_ms,pitch_class,pitch_semitone\n");
        int songs = 0;
        foreach (var songOut in Directory.GetDirectories(outDir).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(songOut);
            var analysisFile = Path.Combine(songOut, "analysis.json");
            var vocals = Path.Combine(songOut, "vocals.wav");
            var referenceFile = Directory.Exists(Path.Combine(songsDir, name)) ? Directory.GetFiles(Path.Combine(songsDir, name), "*.txt").FirstOrDefault() : null;
            if (!File.Exists(analysisFile) || referenceFile is null) continue;

            var analysis = JsonSerializer.Deserialize<SavedAnalysis>(File.ReadAllText(analysisFile))!;
            var reference = UltraStarSerializer.ReadFile(referenceFile);
            var singer = File.Exists(vocals) ? ReferencePitch.FromVocals(Decode(vocals, 16_000), 16_000) : null;
            songs++;
            foreach (var setting in settings)
            {
                var (grid, shift) = setting;
                var (bpm, gap, voice) = UltraStarChartBuilder.Build(analysis.TempoBpm, analysis.Lines, grid);
                var generated = new UltraStarSong { Title = reference.Title, Artist = reference.Artist, AudioFile = "audio", Bpm = bpm, GapMs = gap + shift, Voices = new[] { voice } };
                if (singer is not null) generated = ChartMelody.FitNotes(generated, singer).Song;
                var c = ChartComparison.Compare(reference, generated);
                results[setting].Add(c);
                csv.Append(string.Create(CultureInfo.InvariantCulture,
                    $"\"{name.Replace("\"", "\"\"")}\",{grid},{shift},{c.Recall50:0.####},{c.Recall100:0.####},{c.Precision100:0.####},{c.MedianOnsetErrorMs:0.#},{c.PitchClass:0.####},{c.PitchWithinSemitone:0.####}\n"));
            }
        }
        if (songs == 0)
        {
            Console.WriteLine("Nothing to rebuild: run the bench first (it saves analysis.json).");
            return;
        }
        Console.WriteLine($"{songs} songs; better/worse: songs whose recall100 rose/fell against the first setting");
        Print("all songs", _ => true);
        Print("odd songs (choose on these)", i => i % 2 == 0);
        Print("even songs (confirm on these)", i => i % 2 == 1);
        var csvFile = Path.Combine(outDir, "rebuild.csv");
        File.WriteAllText(csvFile, csv.ToString());
        Console.WriteLine($"per song: {csvFile}");

        void Print(string title, Func<int, bool> include)
        {
            var baseline = results[settings[0]].Where((_, i) => include(i)).ToList();
            if (baseline.Count == 0) return;
            Console.WriteLine();
            Console.WriteLine($"{title}: {baseline.Count}");
            Console.WriteLine("min grid BPM | shift ms | recall50 recall100 precision100 | better worse | onset error ms | pitch class within semitone");
            foreach (var setting in settings)
            {
                var r = results[setting].Where((_, i) => include(i)).ToList();
                int better = r.Zip(baseline).Count(x => x.First.Recall100 > x.Second.Recall100);
                int worse = r.Zip(baseline).Count(x => x.First.Recall100 < x.Second.Recall100);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{setting.Grid,12:0} | {setting.ShiftMs,8} | {Median(r.Select(c => c.Recall50)),8:0.000} {Median(r.Select(c => c.Recall100)),9:0.000} {Median(r.Select(c => c.Precision100)),12:0.000} | {better,6} {worse,5} | {Median(r.Select(c => c.MedianOnsetErrorMs)),14:0} | {Median(r.Select(c => c.PitchClass)),11:0.000} {Median(r.Select(c => c.PitchWithinSemitone)),15:0.000}"));
            }
        }

        static double Median(IEnumerable<double> xs)
        {
            var a = xs.Where(x => !double.IsNaN(x)).Order().ToArray();
            return a.Length == 0 ? double.NaN : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
        }
    }

    private static float[] Decode(string file, int rate)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-i", file, "-ac", "1", "-ar", rate.ToString(CultureInfo.InvariantCulture), "-f", "f32le", "-" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var ms = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit();
        var bytes = ms.ToArray();
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
        return samples;
    }
}
