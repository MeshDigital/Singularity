using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Singularity.Services.Inference;
using Singularity.Services.Karaoke;

namespace Singularity.Services.Setup;

/// <summary>What an AI install still has to do, and what that costs.</summary>
/// <param name="Engine">Install Python and the packages (again).</param>
/// <param name="ForGraphicsCard">The PyTorch build that uses an NVIDIA card.</param>
public sealed record AiPlan(bool Engine, bool ForGraphicsCard, IReadOnlyList<AiModel> Models)
{
    private const long Python = 18_000_000, Packages = 200_000_000, TorchCard = 3_000_000_000, TorchProcessor = 250_000_000;

    public long TorchBytes => ForGraphicsCard ? TorchCard : TorchProcessor;
    public long PackageBytes => Packages;
    public long PythonBytes => Python;
    public long EngineBytes => Engine ? Python + TorchBytes + Packages : 0;
    public long DownloadBytes => EngineBytes + Models.Sum(m => m.Bytes);

    /// <summary>Packages are on the disk twice while they are unpacked, and unpacked about twice as large.</summary>
    public long DiskBytes => EngineBytes * 3 + Models.Sum(m => m.Bytes) + 1_000_000_000;

    public static AiPlan For(SetupFacts facts) =>
        new(!facts.EngineInstalled || (facts.EngineProcessorOnly && facts.NvidiaDriver), facts.NvidiaDriver, facts.MissingModels);
}

/// <summary>
/// Installs the AI worker without a console window: a Python of its own, PyTorch, the worker and the models. Safe to run
/// again: finished downloads are kept. inference/setup.ps1 does the same from a command line; keep the versions alike.
/// </summary>
public sealed class AiInstaller(SetupDownloader downloader, KaraokeWorker worker)
{
    // The Python Software Foundation's own package: a complete Python in a folder, with no installer and no trace elsewhere in Windows.
    private const string PythonUrl = "https://api.nuget.org/v3-flatcontainer/python/3.11.9/python.3.11.9.nupkg";
    private const string PythonSha256 = "9283876d58c017e0e846f95b490da3bca0fc0a6ee1134b2870677cfb7eec3c67";

    private static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Singularity");
    private static string PythonFolder => Path.Combine(Home, "python-3.11.9");
    private static string PipCache => Path.Combine(Home, "setup-cache");

    public async Task InstallAsync(AiPlan plan, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new SetupException("Set the AI part up by hand here: see inference/README.md.");
        var existing = InferenceWorkerOptions.Discover();
        var source = AiEngine.SourceFolder() ?? throw new SetupException("The AI part's own files are missing. Install Singularity again.");
        var folder = existing?.WorkerDirectory ?? source;
        if (File.Exists(Path.Combine(folder, "pyproject.toml"))) source = folder;
        var venv = Path.Combine(folder, ".venv");
        var python = AiEngine.PythonIn(venv);
        CheckSpace(folder, plan.DiskBytes);

        // Its files are in use while it runs, and songs added meanwhile wait until it's back.
        progress.Report(new SetupProgress("Waiting for the song being made", 0, plan.DownloadBytes));
        await using var paused = await worker.PauseAsync(ct).ConfigureAwait(false);
        try
        {
            long before = 0;
            void Report(string doing, double done) => progress.Report(new SetupProgress(doing, before + (long)done, plan.DownloadBytes));

            if (plan.Engine)
            {
                if (!await WorksAsync(python, folder, ct).ConfigureAwait(false))
                {
                    Report("Downloading Python", 0);
                    var basePython = await EnsurePythonAsync(b => Report("Downloading Python", b), ct).ConfigureAwait(false);
                    Report("Preparing Python", plan.PythonBytes);
                    await RunAsync(basePython, new[] { "-m", "venv", "--clear", venv }, folder, _ => { }, ct).ConfigureAwait(false);
                }
                var unfinished = Path.Combine(venv, AiEngine.UnfinishedMarker);
                await File.WriteAllTextAsync(unfinished, "", ct).ConfigureAwait(false);
                await RunAsync(python, new[] { "-m", "pip", "install", "--upgrade", "pip" }, folder, _ => { }, ct).ConfigureAwait(false);
                before += plan.PythonBytes;

                var torch = new List<string> { "torch>=2.7,<2.9", "torchaudio>=2.7,<2.9", "--index-url", plan.ForGraphicsCard ? "https://download.pytorch.org/whl/cu128" : "https://download.pytorch.org/whl/cpu" };
                // pip counts a processor-only PyTorch as good enough and would leave it there, so that one is replaced.
                if (plan.ForGraphicsCard && InferenceWorkerOptions.IsProcessorOnly(folder)) torch.AddRange(new[] { "--force-reinstall", "--no-deps" });
                await PipAsync(python, torch, folder, "PyTorch, the AI engine", plan.TorchBytes, Report, ct).ConfigureAwait(false);
                before += plan.TorchBytes;

                await PipAsync(python, new[] { source + "[ml]" }, folder, "what the AI part needs", plan.PackageBytes, Report, ct).ConfigureAwait(false);
                before += plan.PackageBytes;
                File.Delete(unfinished);
                DeleteCache();
            }

            foreach (var model in plan.Models)
            {
                await FetchModelAsync(python, folder, model, Report, ct).ConfigureAwait(false);
                before += model.Bytes;
            }
            progress.Report(new SetupProgress("Done", plan.DownloadBytes, plan.DownloadBytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("Couldn't save the files: " + ex.Message, ex);
        }
    }

    private static void CheckSpace(string folder, long needed)
    {
        foreach (var root in new[] { folder, Home }.Select(f => Path.GetPathRoot(Path.GetFullPath(f))!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            long free;
            try { free = new DriveInfo(root).AvailableFreeSpace; }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { continue; } // a network folder
            if (free < needed) throw new SetupException($"This needs about {SetupText.Size(needed)} free on {root} while it installs, and {SetupText.Size(free)} is free.");
        }
    }

    private static async Task<bool> WorksAsync(string python, string folder, CancellationToken ct)
    {
        if (!File.Exists(python)) return false;
        try
        {
            await RunAsync(python, new[] { "-m", "pip", "--version" }, folder, _ => { }, ct).ConfigureAwait(false);
            return true;
        }
        catch (SetupException)
        {
            return false; // the Python it was made from is gone
        }
    }

    private async Task<string> EnsurePythonAsync(Action<long> progress, CancellationToken ct)
    {
        var exe = Path.Combine(PythonFolder, "tools", "python.exe");
        if (File.Exists(exe)) return exe;
        var package = PythonFolder + ".nupkg";
        await downloader.FileAsync(PythonUrl, package, PythonSha256, null, (done, _) => progress(done), ct).ConfigureAwait(false);
        // Unpacked beside its place and then moved, so a half-unpacked one is never taken for a whole one.
        var fresh = PythonFolder + ".new";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        await Task.Run(() => ZipFile.ExtractToDirectory(package, fresh), ct).ConfigureAwait(false);
        if (Directory.Exists(PythonFolder)) Directory.Delete(PythonFolder, recursive: true);
        Directory.Move(fresh, PythonFolder);
        File.Delete(package);
        return exe;
    }

    private static async Task PipAsync(string python, IEnumerable<string> what, string folder, string name, long estimate, Action<string, double> report, CancellationToken ct)
    {
        var meter = new PipMeter(estimate);
        report($"Downloading {name}", 0);
        await RunAsync(python, new[] { "-m", "pip", "install", "--progress-bar", "raw" }.Concat(what), folder, line =>
        {
            meter.Hear(line);
            report(meter.Installing ? $"Unpacking {name} (this takes a few minutes)" : $"Downloading {name}", meter.Bytes);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>The model libraries don't report progress in a way that can be read, so the growing folder is measured.</summary>
    private static async Task FetchModelAsync(string python, string folder, AiModel model, Action<string, double> report, CancellationToken ct)
    {
        var models = InferenceWorkerOptions.DefaultModelDirectory;
        long before = SizeOf(models);
        var fetch = RunAsync(python, new[] { "-m", "singularity_inference.models", "fetch", model.Name }, folder, _ => { }, ct);
        while (await Task.WhenAny(fetch, Task.Delay(1000, CancellationToken.None)).ConfigureAwait(false) != fetch)
            report($"Downloading the AI model that {model.Does}", Math.Clamp(SizeOf(models) - before, 0, model.Bytes * 0.99));
        await fetch.ConfigureAwait(false);
    }

    private static long SizeOf(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0; // a file was renamed while it was counted
        }
    }

    private static void DeleteCache()
    {
        try
        {
            if (Directory.Exists(PipCache)) Directory.Delete(PipCache, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only costs space */ }
    }

    private static Task RunAsync(string exe, IEnumerable<string> arguments, string folder, Action<string> line, CancellationToken ct) =>
        SetupProcess.RunAsync(exe, arguments, folder, new Dictionary<string, string>
        {
            ["PYTHONUTF8"] = "1", ["PYTHONUNBUFFERED"] = "1",
            ["PIP_NO_INPUT"] = "1", ["PIP_DISABLE_PIP_VERSION_CHECK"] = "1", ["PIP_CACHE_DIR"] = PipCache,
            ["SINGULARITY_MODEL_DIR"] = InferenceWorkerOptions.DefaultModelDirectory,
        }, line, ct);
}

/// <summary>Adds up what pip says with --progress-bar raw ("Progress 1024 of 4096", from zero for each file).</summary>
internal sealed class PipMeter(long estimate)
{
    private long _finished, _current;

    public bool Installing { get; private set; }

    /// <summary>Never past the estimate, which the installs behind this one build on.</summary>
    public long Bytes => Math.Min(_finished + _current, estimate);

    public void Hear(string line)
    {
        if (line.StartsWith("Installing collected packages", StringComparison.Ordinal)) Installing = true;
        var words = line.Split(' ');
        if (words is not ["Progress", var done, "of", _] || !long.TryParse(done, out var bytes)) return;
        if (bytes < _current) _finished += _current;
        _current = bytes;
    }
}

internal static class SetupText
{
    /// <summary>"3.2 GB", "75 MB".</summary>
    public static string Size(long bytes) => bytes >= 950_000_000
        ? (bytes / 1e9).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " GB"
        : Math.Max(1, Math.Round(bytes / 1e6)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
}
