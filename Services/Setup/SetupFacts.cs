#pragma warning disable CA1416 // the Windows parts check for Windows first
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;
using Singularity.Services.AudioAnalysis;
using Singularity.Services.Inference;
using Singularity.Services.Karaoke;
using Singularity.Services.Karaoke.Dance;
using Singularity.Services.Karaoke.Ingest;

namespace Singularity.Services.Setup;

/// <summary>One model the AI part needs, with its download size.</summary>
public sealed record AiModel(string Name, string Does, long Bytes);

/// <summary>What this PC has of everything Singularity can use. Reading it changes nothing and starts nothing.</summary>
/// <param name="EngineInstalled">The AI worker's Python packages are all there.</param>
/// <param name="EngineProcessorOnly">The installed PyTorch can't use a graphics card.</param>
/// <param name="MissingModels">Models still to download.</param>
/// <param name="AiSource">The worker's own files came with the app; without them there is nothing to install.</param>
/// <param name="GraphicsCards">Names as Windows gives them; empty when unknown.</param>
/// <param name="NvidiaDriver">An NVIDIA driver that can run the AI part.</param>
/// <param name="JavaScript">Deno, which yt-dlp needs to read YouTube.</param>
/// <param name="Microphones">Names of the recording devices; null when they can't be listed.</param>
/// <param name="MicrophonesBlocked">Windows' privacy settings keep apps from the microphones.</param>
/// <param name="KinectDriver">Windows holds the Kinect's driver and finishes installing it when a Kinect is plugged in.</param>
public sealed record SetupFacts(
    bool EngineInstalled, bool EngineProcessorOnly, IReadOnlyList<AiModel> MissingModels, bool AiSource,
    IReadOnlyList<string> GraphicsCards, bool NvidiaDriver,
    bool YtDlp, bool Ffmpeg, bool JavaScript,
    IReadOnlyList<string>? Microphones, bool MicrophonesBlocked,
    KinectFacts Kinect, bool KinectDriver = false)
{
    public static SetupFacts Read()
    {
        var worker = InferenceWorkerOptions.Discover();
        return new SetupFacts(
            worker is not null && AiEngine.IsComplete(worker.WorkerDirectory),
            worker is not null && InferenceWorkerOptions.IsProcessorOnly(worker.WorkerDirectory),
            AiEngine.MissingModels(InferenceWorkerOptions.DefaultModelDirectory),
            AiEngine.SourceFolder() is not null,
            Try(ReadGraphicsCards, Array.Empty<string>()),
            HasNvidiaDriver,
            YtDlpVideoFinder.Locate() is not null,
            MediaTools.HasFfmpeg,
            MediaTools.LocateJavaScript() is not null,
            OperatingSystem.IsWindows() ? Try<IReadOnlyList<string>?>(() => MicrophoneCapture.ListDevices().Select(d => d.Name).ToList(), null) : null,
            Try(AreMicrophonesBlocked, false),
            Try(KinectHardware.Read, new KinectFacts(OperatingSystem.IsWindows(), null, false, false, 0, null, null, false)),
            Try(() => KinectInstaller.IsDriverStored, false));
    }

    /// <summary>The driver's own DLL: there even while a laptop has the card switched off.</summary>
    public static bool HasNvidiaDriver => OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "nvcuda.dll"));

    /// <summary>The display adapters' names from the registry.</summary>
    private static IReadOnlyList<string> ReadGraphicsCards()
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<string>();
        using var adapters = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        var names = new List<string>();
        foreach (var number in adapters?.GetSubKeyNames().Where(n => n.All(char.IsDigit)) ?? Array.Empty<string>())
        {
            using var adapter = adapters!.OpenSubKey(number);
            // Adapters that are plugged in have a hardware id on the PCI bus; virtual displays don't.
            if (adapter?.GetValue("DriverDesc") is string { Length: > 0 } name
                && adapter.GetValue("MatchingDeviceId") is string id && id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names.Distinct().OrderByDescending(IsNvidia).ToList();
    }

    public static bool IsNvidia(string card) => card.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);

    /// <summary>Settings, Privacy, Microphone: off for all apps, or for desktop apps.</summary>
    private static bool AreMicrophonesBlocked()
    {
        if (!OperatingSystem.IsWindows()) return false;
        const string consent = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        static bool Denied(RegistryKey root, string path)
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue("Value") is "Deny";
        }
        return Denied(Registry.LocalMachine, consent) || Denied(Registry.CurrentUser, consent) || Denied(Registry.CurrentUser, consent + @"\NonPackaged");
    }

    private static T Try<T>(Func<T> read, T otherwise)
    {
        try { return read(); }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Setup: a check failed");
            return otherwise;
        }
    }
}

/// <summary>Where the AI worker's parts live on disk, and which of them are there.</summary>
public static class AiEngine
{
    /// <summary>In .venv while an install is under way or was cut short; <see cref="InferenceWorkerOptions.Discover"/> passes such a worker by.</summary>
    public const string UnfinishedMarker = InferenceWorkerOptions.UnfinishedMarker;

    /// <summary>The packages the worker can't do without, as pip names their folders.</summary>
    private static readonly string[] Packages = { "torch", "torchaudio", "demucs", "faster_whisper", "swift_f0", "singularity_inference" };

    /// <summary>As in inference/singularity_inference/models.py, which downloads them and leaves a marker for each.</summary>
    private static readonly AiModel[] Models =
    {
        new("htdemucs_ft", "removes vocals", 320_000_000),
        new(Environment.GetEnvironmentVariable("SINGULARITY_WHISPER_MODEL") is { Length: > 0 } whisper ? whisper : "large-v3", "hears the lyrics", 3_100_000_000),
        new("mms_fa", "times every word", 1_200_000_000),
    };

    public static IReadOnlyList<AiModel> MissingModels(string modelFolder) =>
        Models.Where(m => !File.Exists(Path.Combine(modelFolder, ".fetched", m.Name))).ToList();

    /// <summary>The worker's own files (pyproject.toml): next to the app when installed, up the folder tree in a source checkout.</summary>
    public static string? SourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var folder = Path.Combine(dir.FullName, "inference");
            if (File.Exists(Path.Combine(folder, "pyproject.toml"))) return folder;
        }
        return null;
    }

    public static string PythonIn(string venv) => OperatingSystem.IsWindows()
        ? Path.Combine(venv, "Scripts", "python.exe")
        : Path.Combine(venv, "bin", "python");

    public static bool IsComplete(string workerFolder)
    {
        var venv = Path.Combine(workerFolder, ".venv");
        if (!File.Exists(PythonIn(venv)) || File.Exists(Path.Combine(venv, UnfinishedMarker))) return false;
        var packages = OperatingSystem.IsWindows()
            ? Path.Combine(venv, "Lib", "site-packages")
            : Directory.EnumerateDirectories(Path.Combine(venv, "lib"), "python3*").Select(d => Path.Combine(d, "site-packages")).FirstOrDefault() ?? "";
        return Directory.Exists(packages) && Packages.All(p => Directory.EnumerateDirectories(packages, p + "-*.dist-info").Any());
    }
}
