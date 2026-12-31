using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Singularity.Services.AudioAnalysis;
using Singularity.Services.Karaoke.Ingest;

namespace Singularity.Services.Setup;

/// <summary>
/// The tools for music videos: FFmpeg, yt-dlp, and Deno, without which yt-dlp can't read YouTube. They go together into
/// <see cref="Folder"/>, where yt-dlp finds Deno beside itself; the app's updates and uninstall leave that folder alone.
/// </summary>
public sealed class MediaTools(SetupDownloader downloader)
{
    private const string YtDlpRelease = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private const string FfmpegRelease = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/";
    private const string FfmpegZip = "ffmpeg-master-latest-win64-gpl.zip";
    private const string DenoPackage = "https://registry.npmjs.org/@deno/win32-x64/latest";

    // Until the server says how large they are.
    internal const long YtDlpBytes = 18_000_000, DenoBytes = 40_000_000, FfmpegBytes = 200_000_000;

    public static string Folder { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Singularity", "tools");

    /// <summary>A tool this setup installed; null when it didn't.</summary>
    public static string? Find(string name)
    {
        var path = Path.Combine(Folder, Exe(name));
        return File.Exists(path) ? path : null;
    }

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>ffmpeg with ffprobe beside it or on the PATH: videos need both.</summary>
    public static bool HasFfmpeg
    {
        get
        {
            var ffmpeg = AudioIngestionPipeline.ResolveFfmpegPath();
            return File.Exists(ffmpeg) && (File.Exists(Path.Combine(Path.GetDirectoryName(ffmpeg)!, Exe("ffprobe"))) || OnPath("ffprobe") is not null);
        }
    }

    /// <summary>Deno where yt-dlp looks for it: beside itself or on the PATH (winget installs it along with yt-dlp).</summary>
    public static string? LocateJavaScript()
    {
        var beside = YtDlpVideoFinder.Locate() is { } ytDlp ? Path.Combine(Path.GetDirectoryName(ytDlp)!, Exe("deno")) : null;
        return beside is not null && File.Exists(beside) ? beside : OnPath("deno");
    }

    private static string? OnPath(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(dir => Path.Combine(dir.Trim(), Exe(name))).FirstOrDefault(File.Exists);

    public static long BytesFor(bool ffmpeg, bool youTube) => (ffmpeg ? FfmpegBytes : 0) + (youTube ? DenoBytes + YtDlpBytes : 0);

    /// <param name="ffmpeg">Install FFmpeg.</param>
    /// <param name="youTube">Install the newest yt-dlp and Deno.</param>
    public async Task InstallAsync(bool ffmpeg, bool youTube, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new SetupException("Install yt-dlp and FFmpeg with your system's package manager.");
        Directory.CreateDirectory(Folder);
        var work = Directory.CreateTempSubdirectory("singularity-setup-").FullName;
        long total = BytesFor(ffmpeg, youTube), before = 0;

        // One file: its real size replaces the estimate as soon as it is known.
        async Task Get(string name, string url, string to, long estimate, string? sha256, string? sha512)
        {
            long size = estimate;
            await downloader.FileAsync(url, to, sha256, sha512, (done, real) =>
            {
                if (real is { } r && r != size) { total += r - size; size = r; }
                progress.Report(new SetupProgress($"Downloading {name}", before + done, total));
            }, ct).ConfigureAwait(false);
            before += size;
        }

        try
        {
            if (ffmpeg)
            {
                progress.Report(new SetupProgress("Downloading FFmpeg", 0, total));
                var sums = await downloader.TextAsync(FfmpegRelease + "checksums.sha256", ct).ConfigureAwait(false);
                var zip = Path.Combine(work, FfmpegZip);
                await Get("FFmpeg", FfmpegRelease + FfmpegZip, zip, FfmpegBytes, Checksum(sums, FfmpegZip), null).ConfigureAwait(false);
                progress.Report(new SetupProgress("Unpacking FFmpeg", before, total));
                await Task.Run(() => Unzip(zip, Folder, "ffmpeg.exe", "ffprobe.exe"), ct).ConfigureAwait(false);
            }
            if (youTube)
            {
                using var deno = JsonDocument.Parse(await downloader.TextAsync(DenoPackage, ct).ConfigureAwait(false));
                var dist = deno.RootElement.GetProperty("dist");
                var integrity = dist.GetProperty("integrity").GetString()!;
                if (!integrity.StartsWith("sha512-", StringComparison.Ordinal)) throw new SetupException("Deno's download can't be checked, so it wasn't installed. Try again later.");
                var package = Path.Combine(work, "deno.tgz");
                await Get("Deno", dist.GetProperty("tarball").GetString()!, package, DenoBytes, null, integrity["sha512-".Length..]).ConfigureAwait(false);
                progress.Report(new SetupProgress("Unpacking Deno", before, total));
                await Task.Run(() => Untar(package, Folder, "deno.exe"), ct).ConfigureAwait(false);

                var sums = await downloader.TextAsync(YtDlpRelease + "SHA2-256SUMS", ct).ConfigureAwait(false);
                var fresh = Path.Combine(work, "yt-dlp.exe");
                await Get("yt-dlp", YtDlpRelease + "yt-dlp.exe", fresh, YtDlpBytes, Checksum(sums, "yt-dlp.exe"), null).ConfigureAwait(false);
                Place(fresh, Path.Combine(Folder, "yt-dlp.exe"));
            }
            progress.Report(new SetupProgress("Done", total, total));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("Couldn't save the files: " + ex.Message, ex);
        }
        catch (Exception ex) when (ex is JsonException or System.Collections.Generic.KeyNotFoundException or InvalidDataException)
        {
            throw new SetupException("The download wasn't what was expected. Try again later.", ex);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Windows clears its temp folder */ }
        }
    }

    /// <summary>The checksum of one file in a list as sha256sum writes it.</summary>
    internal static string Checksum(string list, string file) => list.Split('\n')
        .Select(l => l.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries))
        .FirstOrDefault(p => p.Length == 2 && p[1].TrimStart('*', ' ') == file)?[0]
        ?? throw new SetupException($"The download page doesn't list {file} at the moment. Try again later.");

    internal static void Unzip(string zip, string folder, params string[] files)
    {
        using var archive = ZipFile.OpenRead(zip);
        foreach (var file in files)
        {
            var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals(file, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException(file);
            var fresh = Path.Combine(folder, file + ".new");
            entry.ExtractToFile(fresh, overwrite: true);
            Place(fresh, Path.Combine(folder, file));
        }
    }

    internal static void Untar(string package, string folder, string file)
    {
        using var unpacked = new GZipStream(File.OpenRead(package), CompressionMode.Decompress);
        using var tar = new TarReader(unpacked);
        while (tar.GetNextEntry() is { } entry)
        {
            if (Path.GetFileName(entry.Name) != file) continue;
            var fresh = Path.Combine(folder, file + ".new");
            entry.ExtractToFile(fresh, overwrite: true);
            Place(fresh, Path.Combine(folder, file));
            return;
        }
        throw new InvalidDataException(file);
    }

    private static void Place(string fresh, string path)
    {
        try { File.Move(fresh, path, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            throw new SetupException($"{Path.GetFileName(path)} is in use. Wait for downloads to finish and try again.", ex);
        }
    }
}
