using System;
using System.Threading;
using System.Windows.Input;
using ReactiveUI;
using Singularity.Services.Setup;
using Singularity.Views;

namespace Singularity.ViewModels.Setup;

/// <summary>One part on the setup page, with its install while that runs.</summary>
public sealed class SetupItem : ReactiveObject
{
    private SetupCheck _check;
    private CancellationTokenSource? _running;
    private SetupProgress? _progress;
    private string? _error;
    private bool _held;

    internal SetupItem(SetupCheck check, Action<SetupItem> install, Action<string> open)
    {
        _check = check;
        InstallCommand = new RelayCommand(() => install(this));
        CancelCommand = new RelayCommand(() => _running?.Cancel());
        OpenCommand = new RelayCommand(() => { if (_check.Link is { } link) open(link); });
    }

    public SetupPart Part => _check.Part;
    public string Name => _check.Name;
    public string Found => _check.Found;
    public bool IsReady => _check.State == SetupState.Ready;
    public bool IsMissing => _check.State == SetupState.Missing;
    public bool IsOptional => _check.State == SetupState.Optional;

    public bool CanInstall => _check.Install is not null && !IsInstalling && !_held;
    public string InstallText => $"{(_error is null ? _check.Install : "Try again")} ({SetupText.Size(_check.Bytes)})";
    public long Bytes => _check.Bytes;

    public bool HasLink => _check.LinkText is not null && !IsInstalling;
    public string? LinkText => _check.LinkText;

    public bool IsInstalling => _running is not null;
    public double Percent => (_progress?.Fraction ?? 0) * 100;
    public string ProgressText => _progress is null ? "Starting…"
        : $"{_progress.Doing}: {SetupText.Size(_progress.Done)} of {SetupText.Size(_progress.Total)}";
    public string? Error => _error;
    public bool HasError => _error is not null;

    public ICommand InstallCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenCommand { get; }

    internal void Show(SetupCheck check)
    {
        if (check == _check) return; // or buttons would flicker every few seconds
        _check = check;
        if (check.State == SetupState.Ready) _error = null;
        Changed();
    }

    /// <summary>Another install is changing the same files.</summary>
    internal void Hold(bool held)
    {
        _held = held;
        Changed();
    }

    internal CancellationToken Begin()
    {
        _running = new CancellationTokenSource();
        (_error, _progress) = (null, null);
        Changed();
        return _running.Token;
    }

    internal void Show(SetupProgress progress)
    {
        if (_running is null) return;
        _progress = progress;
        this.RaisePropertyChanged(nameof(Percent));
        this.RaisePropertyChanged(nameof(ProgressText));
    }

    internal void End(string? error)
    {
        _running?.Dispose();
        _running = null;
        _error = error;
        Changed();
    }

    private void Changed()
    {
        foreach (var name in new[]
                 {
                     nameof(Found), nameof(IsReady), nameof(IsMissing), nameof(IsOptional), nameof(CanInstall), nameof(InstallText), nameof(HasLink),
                     nameof(LinkText), nameof(IsInstalling), nameof(Percent), nameof(ProgressText), nameof(Error), nameof(HasError),
                 })
            this.RaisePropertyChanged(name);
    }
}
