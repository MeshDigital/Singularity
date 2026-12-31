using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Singularity.Services.Karaoke.Dance;
using Singularity.Services.Setup;
using Xunit;

namespace Singularity.Tests.Services.Setup;

public sealed class SetupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("setup-tests-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly KinectFacts NoKinect = new(true, null, false, false, 0, null, null, false);
    private static readonly AiModel Model = new("m", "removes vocals", 300_000_000);
    private static readonly SetupFacts Complete = new(true, false, Array.Empty<AiModel>(), true, new[] { "NVIDIA GeForce RTX 4070" }, true,
        true, true, true, new[] { "Mic A", "Mic B" }, false, NoKinect);

    private static SetupCheck Check(SetupFacts facts, SetupPart part) => SetupCheckup.Evaluate(facts).Single(c => c.Part == part);

    [Fact]
    public void ACompletePc_LacksNothing() =>
        Assert.DoesNotContain(SetupCheckup.Evaluate(Complete), c => c.State == SetupState.Missing);

    [Fact]
    public void WhatIsMissing_CanBeInstalled_AndSaysItsSize()
    {
        var bare = Complete with { EngineInstalled = false, MissingModels = new[] { Model }, YtDlp = false, Ffmpeg = false, JavaScript = false, Microphones = Array.Empty<string>() };
        Assert.Equal(new[] { SetupPart.Microphones, SetupPart.Ai, SetupPart.Videos },
            SetupCheckup.Evaluate(bare).Where(c => c.State == SetupState.Missing).Select(c => c.Part));
        Assert.True(Check(bare, SetupPart.Ai).Bytes > 3_000_000_000);
        Assert.NotNull(Check(bare, SetupPart.Ai).Install);
        Assert.Equal(MediaTools.FfmpegBytes + MediaTools.DenoBytes + MediaTools.YtDlpBytes, Check(bare, SetupPart.Videos).Bytes);
        Assert.Equal(MediaTools.DenoBytes + MediaTools.YtDlpBytes, Check(Complete with { JavaScript = false }, SetupPart.Videos).Bytes);
        Assert.Equal(Model.Bytes, Check(Complete with { MissingModels = new[] { Model } }, SetupPart.Ai).Bytes); // the engine stays
    }

    [Fact]
    public void AnUnusedNvidiaCard_IsOfferedOnce()
    {
        var unused = Complete with { EngineProcessorOnly = true };
        Assert.Equal("Use it", Check(unused, SetupPart.Graphics).Install);
        Assert.Null(Check(unused, SetupPart.Ai).Install);
        Assert.True(AiPlan.For(unused) is { Engine: true, ForGraphicsCard: true });

        var modelsToo = unused with { MissingModels = new[] { Model } };
        Assert.Null(Check(modelsToo, SetupPart.Graphics).Install);
        Assert.NotNull(Check(modelsToo, SetupPart.Ai).Install);
    }

    [Fact]
    public void WithoutAnNvidiaCard_TheProcessorVersionIsFine()
    {
        var amd = Complete with { GraphicsCards = new[] { "AMD Radeon" }, NvidiaDriver = false, EngineProcessorOnly = true };
        Assert.DoesNotContain(SetupCheckup.Evaluate(amd), c => c.State == SetupState.Missing);
        Assert.False(AiPlan.For(amd).Engine);
    }

    [Fact]
    public void AKinect_IsOptional_UntilOneIsConnected()
    {
        Assert.Equal(SetupState.Optional, Check(Complete, SetupPart.Kinect).State);
        Assert.Equal(SetupState.Missing, Check(Complete with { Kinect = NoKinect with { Connected = true } }, SetupPart.Kinect).State);
        Assert.Equal(SetupState.Ready, Check(Complete with { Kinect = new(true, "2.2", true, true, 0, "2", true, true) }, SetupPart.Kinect).State);
    }

    [Fact]
    public void BlockedMicrophones_LeadToWindowsSettings() =>
        Assert.Equal("ms-settings:privacy-microphone", Check(Complete with { MicrophonesBlocked = true }, SetupPart.Microphones).Link);

    [Fact]
    public void ReadingThePc_NeverThrows() => Assert.Equal(5, SetupCheckup.Evaluate(SetupFacts.Read()).Count);

    [Fact]
    public void AnEngine_IsCompleteOnlyWithAllPackages_AndNoUnfinishedMarker()
    {
        var venv = Path.Combine(_folder, ".venv");
        var python = AiEngine.PythonIn(venv);
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        File.WriteAllText(python, "");
        var packages = OperatingSystem.IsWindows() ? Path.Combine(venv, "Lib", "site-packages") : Path.Combine(venv, "lib", "python3.11", "site-packages");
        foreach (var p in new[] { "torch-2.8.0+cu128", "torchaudio-2.8.0", "demucs-4.0.1", "faster_whisper-1.2.0", "swift_f0-0.3.0" })
            Directory.CreateDirectory(Path.Combine(packages, p + ".dist-info"));
        Assert.False(AiEngine.IsComplete(_folder));
        Directory.CreateDirectory(Path.Combine(packages, "singularity_inference-0.1.0.dist-info"));
        Assert.True(AiEngine.IsComplete(_folder));
        File.WriteAllText(Path.Combine(venv, AiEngine.UnfinishedMarker), "");
        Assert.False(AiEngine.IsComplete(_folder));
    }

    [Fact]
    public void PipsProgress_AddsUpOverFiles_AndStaysWithinTheEstimate()
    {
        var meter = new PipMeter(1000);
        foreach (var line in new[] { "Collecting torch", "Progress 0 of 400", "Progress 400 of 400", "Progress 0 of 300", "Progress 100 of 300" }) meter.Hear(line);
        Assert.Equal((500, false), (meter.Bytes, meter.Installing));
        meter.Hear("Progress 5000 of 5000");
        meter.Hear("Installing collected packages: torch");
        Assert.Equal((1000, true), (meter.Bytes, meter.Installing));
    }

    [Theory]
    [InlineData("OSError: [Errno 28] No space left on device", "disk is full")]
    [InlineData("urllib3.exceptions.NewConnectionError: getaddrinfo failed", "connection was lost")]
    [InlineData("ERROR: No matching distribution found for torch", "No matching distribution")]
    public void AFailure_IsExplained(string said, string explained) =>
        Assert.Contains(explained, SetupProcess.Explain(new[] { "Collecting torch", said }), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task ADownload_IsChecked_AndLeavesNothingBehindWhenDamaged()
    {
        var bytes = Encoding.UTF8.GetBytes("a tool");
        var downloader = new SetupDownloader(new HttpClient(new Fixed(bytes)));
        var path = Path.Combine(_folder, "tool.exe");
        await Assert.ThrowsAsync<SetupException>(() => downloader.FileAsync("https://x.test/t", path, new string('0', 64), null, (_, _) => { }, default));
        Assert.Empty(Directory.GetFiles(_folder));

        (long Done, long? Size) last = default;
        await downloader.FileAsync("https://x.test/t", path, Convert.ToHexString(SHA256.HashData(bytes)), null, (d, s) => last = (d, s), default);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal((bytes.Length, (long?)bytes.Length), last);
        await downloader.FileAsync("https://x.test/t", path, null, Convert.ToBase64String(SHA512.HashData(bytes)), (_, _) => { }, default);
    }

    [Fact]
    public async Task NoConnection_IsSaidPlainly()
    {
        var downloader = new SetupDownloader(new HttpClient(new Fixed(null)));
        var ex = await Assert.ThrowsAsync<SetupException>(() => downloader.TextAsync("https://x.test/t", default));
        Assert.Contains("internet", ex.Message);
    }

    [Fact]
    public void ToolsAreTakenOutOfTheirPackages()
    {
        var zip = Path.Combine(_folder, "f.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe", "ffplay.exe" })
                using (var w = new StreamWriter(archive.CreateEntry("ffmpeg-master/bin/" + name).Open())) w.Write(name);
        var to = Directory.CreateDirectory(Path.Combine(_folder, "tools")).FullName;
        MediaTools.Unzip(zip, to, "ffmpeg.exe", "ffprobe.exe");

        var source = Path.Combine(_folder, "deno.exe");
        File.WriteAllText(source, "deno");
        var tgz = Path.Combine(_folder, "d.tgz");
        using (var gz = new GZipStream(File.Create(tgz), CompressionMode.Compress))
        using (var tar = new TarWriter(gz)) tar.WriteEntry(source, "package/deno.exe");
        MediaTools.Untar(tgz, to, "deno.exe");
        Assert.Equal(new[] { "deno.exe", "ffmpeg.exe", "ffprobe.exe" }, Directory.GetFiles(to).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void TheKinectInstaller_IsTheOneAtTheTop_NotADriversHelper()
    {
        foreach (var file in new[] { "drivers/K4W/K4WRuntimeInstallService.exe", "KinectRuntime-Setup.exe" })
        {
            var path = Path.Combine(_folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        Assert.Equal("KinectRuntime-Setup.exe", Path.GetFileName(KinectInstaller.Installer(_folder)));
    }

    [Fact]
    public void AChecksum_IsFoundInTheList() =>
        Assert.Equal("bb", MediaTools.Checksum("aa  yt-dlp\nbb  yt-dlp.exe\ncc *yt-dlp_x86.exe\n", "yt-dlp.exe"));

    [Fact]
    public async Task AProgram_IsHeard_AndItsFailureExplained()
    {
        var (exe, args) = OperatingSystem.IsWindows() ? ("cmd.exe", new[] { "/c", "echo hello& echo ERROR: broken 1>&2& exit 3" }) : ("/bin/sh", new[] { "-c", "echo hello; echo 'ERROR: broken' >&2; exit 3" });
        var heard = new List<string>();
        var ex = await Assert.ThrowsAsync<SetupException>(() => SetupProcess.RunAsync(exe, args, _folder, new Dictionary<string, string>(), heard.Add, default));
        Assert.Contains("broken", ex.Message);
        Assert.Contains(heard, l => l.StartsWith("hello", StringComparison.Ordinal));
    }

    private sealed class Fixed(byte[]? bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => bytes is null
            ? throw new HttpRequestException("no route")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}
