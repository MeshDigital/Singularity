using Microsoft.Extensions.DependencyInjection;
using Singularity.Configuration;
using Singularity.Services;
using Singularity.Services.Karaoke.Dance;
using Singularity.Services.Setup;
using Singularity.ViewModels.Setup;
using Singularity.Views.Avalonia.Setup;
using Xunit;

namespace Singularity.HeadlessTests;

/// <summary>The first-start setup in the real window, on a pretend PC with pretend installs.</summary>
public class SetupPageTests
{
    private static readonly KinectFacts NoKinect = new(true, null, false, false, 0, null, null, false);
    private static readonly AiModel[] Models = { new("htdemucs_ft", "removes vocals", 320_000_000), new("large-v3", "hears the lyrics", 3_100_000_000) };
    private static readonly SetupFacts Bare = new(false, false, Models, true, new[] { "NVIDIA GeForce RTX 4070" }, true,
        false, false, false, new[] { "Wireless mic A", "Wireless mic B" }, false, NoKinect);
    private static readonly SetupFacts Complete = Bare with { EngineInstalled = true, MissingModels = Array.Empty<AiModel>(), YtDlp = true, Ffmpeg = true, JavaScript = true };

    private static SetupViewModel Make(HeadlessUi ui, AppConfig config, Func<SetupFacts> read, SetupInstall? install = null) =>
        new(config, new ConfigManager(Path.Combine(Path.GetTempPath(), $"setup-{Guid.NewGuid():N}.ini")), ui.Services.GetRequiredService<INavigationService>(),
            read, install ?? ((_, _, _, _) => Task.CompletedTask));

    /// <summary>The page the navigation keeps is the app's own; give it the pretend PC.</summary>
    private static SetupPage Show(HeadlessUi ui, SetupViewModel vm)
    {
        ui.Open(SetupViewModel.Page);
        var page = Assert.IsType<SetupPage>(ui.Services.GetRequiredService<INavigationService>().CurrentPage);
        (page.DataContext as SetupViewModel)?.Deactivate();
        page.DataContext = vm;
        vm.Activate();
        ui.Until(() => vm.Items.Count > 0, "the checks");
        return page;
    }

    [Fact]
    public void FirstStart_ShowsWhatIsMissing_Once() => HeadlessUi.Run(ui =>
    {
        ui.Open("Home");
        var config = new AppConfig();
        var vm = Make(ui, config, () => Bare);
        int opened = 0, left = 0;
        _ = vm.ShowAtFirstStartAsync(() => opened++, () => left++);
        ui.Until(() => ui.Services.GetRequiredService<INavigationService>().CurrentPage is SetupPage, "the setup page");
        Assert.Equal((1, 0, false), (opened, left, config.KaraokeSetupSeen));
        Assert.Equal("Skip for now", vm.FinishText);

        vm.FinishCommand.Execute(null);
        ui.Settle();
        Assert.Equal((1, true), (left, config.KaraokeSetupSeen));
        Assert.IsNotType<SetupPage>(ui.Services.GetRequiredService<INavigationService>().CurrentPage);

        _ = vm.ShowAtFirstStartAsync(() => opened++, () => left++);
        ui.Settle();
        Assert.Equal((1, 1), (opened, left));
    });

    [Fact]
    public void FirstStart_StaysAway_WhenNothingIsMissing() => HeadlessUi.Run(ui =>
    {
        ui.Open("Home");
        var config = new AppConfig();
        _ = Make(ui, config, () => Complete).ShowAtFirstStartAsync(() => Assert.Fail("opened"), () => { });
        ui.Until(() => config.KaraokeSetupSeen, "the check");
        Assert.IsNotType<SetupPage>(ui.Services.GetRequiredService<INavigationService>().CurrentPage);
    });

    [Fact]
    public void Installing_ShowsProgress_AndLeavesEverythingReady() => HeadlessUi.Run(ui =>
    {
        var pc = Bare;
        var finish = new TaskCompletionSource();
        var vm = Make(ui, new AppConfig(), () => pc, async (part, _, progress, ct) =>
        {
            progress.Report(part == SetupPart.Ai
                ? new SetupProgress("Downloading PyTorch, the AI engine", 1_900_000_000, 6_900_000_000)
                : new SetupProgress("Downloading FFmpeg", 110_000_000, 258_000_000));
            await finish.Task.WaitAsync(ct);
        });
        Show(ui, vm);
        ui.Photo("setup");
        vm.InstallAllCommand.Execute(null);
        var ai = vm.Items.Single(i => i.Part == SetupPart.Ai);
        ui.Until(() => ai.Percent > 0, "progress");
        Assert.Equal(2, vm.Items.Count(i => i.IsInstalling)); // not the Kinect
        Assert.Contains("1.9 GB of 6.9 GB", ai.ProgressText);
        ui.Photo("setup-installing");

        pc = Complete;
        finish.SetResult();
        ui.Until(() => vm.Items.All(i => !i.IsMissing && !i.IsInstalling), "the installs to show");
        Assert.Equal("Start singing", vm.FinishText);
        ui.Photo("setup-ready");
    });

    [Fact]
    public void AFailedInstall_SaysWhy_AndAStoppedOneDoesnt() => HeadlessUi.Run(ui =>
    {
        bool fail = true;
        var vm = Make(ui, new AppConfig(), () => Bare, async (_, _, _, ct) =>
        {
            if (fail) throw new SetupException("The disk is full.");
            await Task.Delay(Timeout.Infinite, ct);
        });
        Show(ui, vm);
        var ai = vm.Items.Single(i => i.Part == SetupPart.Ai);
        ai.InstallCommand.Execute(null);
        ui.Until(() => ai.HasError, "the error");
        Assert.StartsWith("Try again", ai.InstallText);
        ui.Photo("setup-failed");

        fail = false;
        ai.InstallCommand.Execute(null);
        ui.Settle();
        ai.CancelCommand.Execute(null);
        ui.Until(() => !ai.IsInstalling, "the stop");
        Assert.False(ai.HasError);
        Assert.True(ai.CanInstall);
    });
}
