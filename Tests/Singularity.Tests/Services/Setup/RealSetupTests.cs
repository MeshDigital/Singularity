using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Services.Inference;
using Singularity.Services.Karaoke;
using Singularity.Services.Setup;
using Xunit;
using Xunit.Abstractions;

namespace Singularity.Tests.Services.Setup;

/// <summary>
/// Really downloads and installs what the setup page offers, into this user's own folders: only on a throwaway Windows
/// with SINGULARITY_TEST_SETUP=1 (.github/workflows/setup.yml). Elsewhere these pass without doing anything.
/// </summary>
public class RealSetupTests(ITestOutputHelper output)
{
    private static bool Enabled => OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SINGULARITY_TEST_SETUP") == "1";

    private sealed class Heard(ITestOutputHelper output) : IProgress<SetupProgress>
    {
        private string _doing = "";
        public SetupProgress? Last { get; private set; }
        public void Report(SetupProgress value)
        {
            Assert.True(value.Done <= value.Total && value.Done >= 0, value.ToString());
            if (value.Doing != _doing) output.WriteLine($"{DateTime.Now:HH:mm:ss} {value}");
            (_doing, Last) = (value.Doing, value);
        }
    }

    [Fact]
    public async Task MusicVideoTools_Install_AndRun()
    {
        if (!Enabled) return;
        var heard = new Heard(output);
        await new MediaTools(new SetupDownloader(new HttpClient())).InstallAsync(ffmpeg: true, youTube: true, heard, default);
        Assert.Equal(1, heard.Last!.Fraction);
        foreach (var (tool, argument) in new[] { ("ffmpeg", "-version"), ("ffprobe", "-version"), ("deno", "--version"), ("yt-dlp", "--version") })
        {
            var said = new List<string>();
            await SetupProcess.RunAsync(MediaTools.Find(tool)!, new[] { argument }, MediaTools.Folder, new Dictionary<string, string>(), said.Add, default);
            output.WriteLine($"{tool}: {said[0]}");
        }
        var facts = SetupFacts.Read();
        Assert.True(facts is { YtDlp: true, Ffmpeg: true, JavaScript: true });
    }

    [Fact]
    public async Task KinectSoftware_IsWhereMicrosoftSays()
    {
        if (!Enabled) return;
        var work = Directory.CreateTempSubdirectory().FullName;
        var installer = await new KinectInstaller(new SetupDownloader(new HttpClient())).FetchAsync(work, new Heard(output), default);
        foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)) output.WriteLine($"{new FileInfo(file).Length,12} {Path.GetRelativePath(work, file)}");
        output.WriteLine($"Starts {installer}");
        // The program a person would double-click, not one of the driver's helpers.
        Assert.DoesNotContain("drivers", Path.GetRelativePath(work, installer), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Kinect", System.Diagnostics.FileVersionInfo.GetVersionInfo(installer).FileDescription ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The processor version first, then the switch to the graphics card version, which needs no card to install.</summary>
    [Fact]
    public async Task TheAiPart_Installs_Starts_AndMovesToTheGraphicsCardVersion()
    {
        if (!Enabled) return;
        await using var worker = new KaraokeWorker(NullLoggerFactory.Instance);
        var installer = new AiInstaller(new SetupDownloader(new HttpClient()), worker);
        Assert.False(SetupFacts.Read().EngineInstalled);
        var smallest = AiEngine.MissingModels(InferenceWorkerOptions.DefaultModelDirectory).OrderBy(m => m.Bytes).Take(1).ToList();

        await installer.InstallAsync(new AiPlan(true, false, smallest), new Heard(output), default);
        var facts = SetupFacts.Read();
        Assert.True(facts is { EngineInstalled: true, EngineProcessorOnly: true }, facts.ToString());
        Assert.DoesNotContain(facts.MissingModels, m => m.Name == smallest[0].Name);
        await using (var host = new InferenceWorkerHost(InferenceWorkerOptions.Discover()!, NullLogger<InferenceWorkerHost>.Instance))
            output.WriteLine($"Worker ready on {(await host.StartAsync()).Device}");

        await installer.InstallAsync(new AiPlan(true, true, Array.Empty<AiModel>()), new Heard(output), default);
        facts = SetupFacts.Read();
        Assert.True(facts is { EngineInstalled: true, EngineProcessorOnly: false }, facts.ToString());
        await using (var host = new InferenceWorkerHost(InferenceWorkerOptions.Discover()!, NullLogger<InferenceWorkerHost>.Instance))
            output.WriteLine($"Worker ready on {(await host.StartAsync()).Device}");
    }
}
