using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using ReactiveUI;
using Singularity.Configuration;
using Singularity.Services;
using Singularity.Services.Setup;
using Singularity.Views;

namespace Singularity.ViewModels.Setup;

/// <summary>Installs one part, given what was found.</summary>
public delegate Task SetupInstall(SetupPart part, SetupFacts facts, IProgress<SetupProgress> progress, CancellationToken ct);

/// <summary>
/// The setup page: what this PC has of everything Singularity can use, and an install for what it lacks. Shown once at the
/// first start when something is missing, and from Settings afterwards. Installs go on when the page is left.
/// </summary>
public sealed class SetupViewModel : ReactiveObject, IDisposable
{
    public const string Page = "Setup";

    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;
    private readonly INavigationService _navigation;
    private readonly Func<SetupFacts> _read;
    private readonly SetupInstall _install;
    private DispatcherTimer? _refresh;
    private SetupFacts? _facts;
    private Task? _reading;

    public SetupViewModel(AppConfig config, ConfigManager configManager, INavigationService navigation, AiInstaller ai, MediaTools tools, KinectInstaller kinect)
        : this(config, configManager, navigation, SetupFacts.Read, (part, facts, progress, ct) => part switch
        {
            SetupPart.Ai or SetupPart.Graphics => ai.InstallAsync(AiPlan.For(facts), progress, ct),
            SetupPart.Videos => tools.InstallAsync(!facts.Ffmpeg, !facts.YtDlp || !facts.JavaScript, progress, ct),
            SetupPart.Kinect => kinect.InstallAsync(progress, ct),
            _ => Task.CompletedTask,
        }) { }

    internal SetupViewModel(AppConfig config, ConfigManager configManager, INavigationService navigation, Func<SetupFacts> read, SetupInstall install)
    {
        (_config, _configManager, _navigation, _read, _install) = (config, configManager, navigation, read, install);
        InstallAllCommand = new RelayCommand(() =>
        {
            foreach (var item in ForInstallAll.ToList()) _ = InstallAsync(item);
        });
        FinishCommand = new RelayCommand(() => _navigation.NavigateTo("Karaoke"));
    }

    public IReadOnlyList<SetupItem> Items { get; private set; } = Array.Empty<SetupItem>();

    /// <summary>The Kinect has its own window and is optional, so it only installs on its own button.</summary>
    private IEnumerable<SetupItem> ForInstallAll => Items.Where(i => i.CanInstall && i.Part != SetupPart.Kinect);

    public bool CanInstallAll => ForInstallAll.Any();
    public string InstallAllText => $"Install everything ({SetupText.Size(ForInstallAll.Sum(i => i.Bytes))})";
    private bool IsInstalling => Items.Any(i => i.IsInstalling);

    public string Lead => Items.Count == 0 ? "Looking at your PC…"
        : IsInstalling ? "You can already look around or sing. This goes on in the background while Singularity is open."
        : Items.Any(i => i.IsMissing) ? "This is what your PC has, and what it still lacks. You can skip this and come back from Settings."
        : "Everything you need is there.";

    public string FinishText => CanInstallAll && !IsInstalling ? "Skip for now" : "Start singing";
    public bool FinishIsPrimary => !CanInstallAll;

    public ICommand InstallAllCommand { get; }
    public ICommand FinishCommand { get; }

    /// <summary>
    /// Opens the page when it was never seen and something is missing. <paramref name="opening"/> runs just before, and
    /// <paramref name="left"/> once, when the user goes on to another page.
    /// </summary>
    public async Task ShowAtFirstStartAsync(Action opening, Action left)
    {
        if (_config.KaraokeSetupSeen) return;
        await ReadAsync();
        if (Items.All(i => !i.IsMissing))
        {
            await MarkSeenAsync();
            return;
        }
        opening();
        _navigation.NavigateTo(Page);
        _navigation.Navigated += OnLeft;

        void OnLeft(object? sender, Avalonia.Controls.UserControl page)
        {
            if (page is Views.Avalonia.Setup.SetupPage) return;
            _navigation.Navigated -= OnLeft;
            _ = MarkSeenAsync();
            left();
        }
    }

    private Task MarkSeenAsync()
    {
        _config.KaraokeSetupSeen = true;
        return _configManager.SaveAsync(_config);
    }

    /// <summary>The page is on screen: look again every few seconds, so plugging something in shows by itself.</summary>
    public void Activate()
    {
        _refresh ??= new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => _ = ReadAsync());
        _refresh.Start();
        _ = ReadAsync();
    }

    public void Deactivate() => _refresh?.Stop();

    public void Dispose() => Deactivate();

    internal async Task ReadAsync()
    {
        if (_reading is null) _reading = LookAsync();
        var reading = _reading;
        await reading;
        if (_reading == reading) _reading = null;
    }

    private async Task LookAsync()
    {
        try
        {
            var facts = await Task.Run(_read);
            var checks = SetupCheckup.Evaluate(facts);
            _facts = facts;
            if (Items.Count == 0) Items = checks.Select(c => new SetupItem(c, i => _ = InstallAsync(i), Open)).ToList();
            else
                foreach (var (item, check) in Items.Zip(checks))
                    if (!item.IsInstalling) item.Show(check);
            Changed();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Setup: couldn't look at this PC");
        }
    }

    internal async Task InstallAsync(SetupItem item)
    {
        if (!item.CanInstall || _facts is not { } facts) return;
        // Both change the AI's files.
        SetupPart? other = item.Part switch { SetupPart.Ai => SetupPart.Graphics, SetupPart.Graphics => SetupPart.Ai, _ => null };
        var held = Items.FirstOrDefault(i => i.Part == other);
        var ct = item.Begin();
        held?.Hold(true);
        Changed();
        string? error = null;
        try
        {
            await Task.Run(() => _install(item.Part, facts, new Latest(item.Show), ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (SetupException ex)
        {
            Serilog.Log.Warning(ex, "Setup: {Part} wasn't installed", item.Part);
            error = ex.Message;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Setup: {Part} wasn't installed", item.Part);
            error = "Something went wrong: " + ex.Message;
        }
        if (_reading is not null) await ReadAsync(); // that one may have looked before the install was done
        item.End(error);
        held?.Hold(false);
        await ReadAsync();
        Changed();
    }

    private void Open(string link)
    {
        if (link.StartsWith("page:", StringComparison.Ordinal)) _navigation.NavigateTo(link["page:".Length..]);
        else Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
    }

    private void Changed()
    {
        foreach (var name in new[] { nameof(Items), nameof(CanInstallAll), nameof(InstallAllText), nameof(Lead), nameof(FinishText), nameof(FinishIsPrimary) })
            this.RaisePropertyChanged(name);
    }

    /// <summary>Hands on only the newest progress, however fast it comes.</summary>
    private sealed class Latest(Action<SetupProgress> show) : IProgress<SetupProgress>
    {
        private SetupProgress? _newest;

        public void Report(SetupProgress value)
        {
            if (Interlocked.Exchange(ref _newest, value) is null)
                Dispatcher.UIThread.Post(() => { if (Interlocked.Exchange(ref _newest, null) is { } newest) show(newest); }, DispatcherPriority.Background);
        }
    }
}
