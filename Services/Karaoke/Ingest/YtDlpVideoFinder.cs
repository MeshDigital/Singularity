using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Services.AudioAnalysis;

namespace Singularity.Services.Karaoke.Ingest;

/// <summary>Finds and downloads a music video for a song.</summary>
public interface IVideoFinder
{
    /// <summary>Downloads the video (with its sound, which the sync needs) into <paramref name="folder"/>; null when none was found.</summary>
    Task<string?> FindAsync(string artist, string title, int durationMs, string folder, CancellationToken ct);

    /// <summary>Downloads one YouTube video by id (a chart's own); null when it's gone.</summary>
    Task<string?> DownloadAsync(string youtubeId, string folder, CancellationToken ct);
}

/// <summary>
/// Music videos from YouTube via yt-dlp: the first of the top five search results for
/// "{artist} - {title} official music video" whose length fits the song (a video may add an intro
/// or outro, but not halve or double it), as mp4 up to 1080p. Whether it really is the album
/// arrangement is decided afterwards by the video sync.
/// </summary>
public sealed class YtDlpVideoFinder : IVideoFinder
{
    public const string FileStem = "video_source";

    /// <summary>A video up to this much shorter than the song (a trimmed outro) still counts.</summary>
    public const int MaxShorterSeconds = 15;

    /// <summary>A video up to this much longer than the song (a skit, a long intro) still counts.</summary>
    public const int MaxLongerSeconds = 120;

    /// <summary>
    /// The direct files first (protocol https). YouTube also offers its videos as playlists of hundreds of small
    /// segments (m3u8), and for some videos the best-rated 1080p is one of those: 3 Doors Down - Kryptonite took
    /// 316 s that way, holding up the finished chart and every song behind it, against 12 s for the direct file.
    /// </summary>
    internal const string Format =
        "bestvideo[ext=mp4][height<=1080][protocol=https]+bestaudio[ext=m4a][protocol=https]/"
        + "bestvideo[ext=mp4][height<=1080]+bestaudio[ext=m4a]/best[ext=mp4][height<=1080]/best[height<=1080]/best";

    /// <summary>A download that takes longer than this is given up, so it can't hold up the import list for good.</summary>
    internal static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(5);

    private readonly ILogger _logger;

    public YtDlpVideoFinder(ILogger logger) => _logger = logger;

    /// <summary>yt-dlp next to the app (Tools\yt-dlp.exe), from winget, or on the PATH; null when it isn't installed.</summary>
    public static string? Locate()
    {
        var name = OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp";
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, name),
            Path.Combine(AppContext.BaseDirectory, "Tools", name),
            Path.Combine(Setup.MediaTools.Folder, name), // Singularity's own setup
            // winget's command aliases; an app started before the install doesn't see the new PATH yet.
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", name),
        };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim(), name)));
        return candidates.FirstOrDefault(File.Exists);
    }

    public bool IsAvailable => Locate() is not null;

    internal static IReadOnlyList<string> Arguments(string artist, string title, int durationMs, string folder, string? ffmpeg)
    {
        int seconds = durationMs / 1000;
        return VideoArguments(folder, ffmpeg, $"ytsearch5:{artist} - {title} official music video",
            $"!is_live & duration >= {Math.Max(1, seconds - MaxShorterSeconds)} & duration <= {seconds + MaxLongerSeconds}");
    }

    public Task<string?> FindAsync(string artist, string title, int durationMs, string folder, CancellationToken ct) =>
        RunAsync(Arguments(artist, title, durationMs, folder, AudioIngestionPipeline.ResolveFfmpegPath()), $"{artist} - {title}", folder, ct);

    public Task<string?> DownloadAsync(string youtubeId, string folder, CancellationToken ct) =>
        System.Text.RegularExpressions.Regex.IsMatch(youtubeId, "^[A-Za-z0-9_-]{11}$")
            ? RunAsync(VideoArguments(folder, AudioIngestionPipeline.ResolveFfmpegPath(), $"https://www.youtube.com/watch?v={youtubeId}", matchFilter: "!is_live"), youtubeId, folder, ct)
            : Task.FromResult<string?>(null);

    internal static IReadOnlyList<string> VideoArguments(string folder, string? ffmpeg, string target, string matchFilter)
    {
        var args = new List<string>
        {
            "--no-playlist", "--no-progress", "--quiet", "--no-warnings", "--no-mtime",
            // As the app itself: on a network that hands out IPv6 but doesn't route it, every connection waits 21 s.
            "--force-ipv4",
            // Only segmented streams use this, when there is no direct file.
            "--concurrent-fragments", "8",
            "-f", Format,
            "--merge-output-format", "mp4",
            "--match-filter", matchFilter,
            "--max-downloads", "1",
            "-o", Path.Combine(folder, FileStem + ".%(ext)s"),
        };
        if (ffmpeg is { Length: > 0 } && File.Exists(ffmpeg)) args.AddRange(new[] { "--ffmpeg-location", ffmpeg });
        args.Add(target);
        return args;
    }

    /// <summary>What YouTube says about a video; null when it can't be read (private, removed, no yt-dlp).</summary>
    public async Task<YouTubeSong?> DescribeAsync(string youtubeId, CancellationToken ct)
    {
        if (Locate() is not { } exe) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var (code, output, errors) = await ExecuteAsync(exe, new[]
            {
                "--no-playlist", "--no-warnings", "--force-ipv4", "--skip-download",
                "--print", "%(.{title,artist,track,channel,duration,is_live})j", YouTubeSong.LinkOf(youtubeId),
            }, limit.Token);
            if (code == 0 && YouTubeSong.Parse(youtubeId, output) is { } song) return song;
            _logger.LogWarning("yt-dlp couldn't read {Id} (exit {Code}): {Error}", youtubeId, code, errors);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("yt-dlp didn't answer for {Id} within a minute", youtubeId);
        }
        return null;
    }

    private async Task<string?> RunAsync(IReadOnlyList<string> arguments, string what, string folder, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeLimit);
        try
        {
            var (file, refused) = await RunOnceAsync(arguments, what, folder, limit.Token);
            // YouTube now and then refuses a link it has just handed out (403); a new link usually works.
            if (file is null && refused) (file, _) = await RunOnceAsync(arguments, what, folder, limit.Token);
            return file;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Gave up on the music video for {What}: not there after {Minutes} minutes", what, TimeLimit.TotalMinutes);
            return null;
        }
    }

    private async Task<(string? File, bool Refused)> RunOnceAsync(IReadOnlyList<string> arguments, string what, string folder, CancellationToken ct)
    {
        var exe = Locate();
        if (exe is null) return (null, false);

        var sw = Stopwatch.StartNew();
        var (code, _, errorText) = await ExecuteAsync(exe, arguments, ct);

        // Exit code 101: stopped after --max-downloads, i.e. success.
        // A failed run can leave one stream unmerged (video_source.f399.mp4); that isn't the video.
        var file = code is 0 or 101
            ? Directory.GetFiles(folder, FileStem + ".*").FirstOrDefault(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            : null;
        if (file is null)
        {
            if (code is not (0 or 101))
                _logger.LogWarning("yt-dlp found no video for {What} (exit {Code}): {Error}", what, code, errorText);
            else
                _logger.LogInformation("No music video of a fitting length for {What}", what);
            return (null, errorText.Contains("403", StringComparison.Ordinal));
        }
        _logger.LogInformation("Downloaded a music video for {What} ({MB} MB) in {Seconds:0} s",
            what, (new FileInfo(file).Length / 1_048_576.0).ToString("0", CultureInfo.InvariantCulture), sw.Elapsed.TotalSeconds);
        return (file, false);
    }

    private static async Task<(int Code, string Output, string Errors)> ExecuteAsync(string exe, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8"; // else names with accents arrive in the console's code page
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start yt-dlp.");
        using var kill = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, (await output).Trim(), (await errors).Trim());
    }
}
