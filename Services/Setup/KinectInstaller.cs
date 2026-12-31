using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Singularity.Services.Setup;

/// <summary>
/// Installs Microsoft's Kinect software the way their download page says: the package is a driver, installed through its
/// kinectsensor.inf (never its .msi), with the Kinect unplugged. Windows asks for permission, and puts the rest in place
/// when the Kinect is plugged in.
/// </summary>
public sealed class KinectInstaller(SetupDownloader downloader)
{
    // Linked from https://www.microsoft.com/en-us/download/details.aspx?id=57578
    private const string Url = "https://download.microsoft.com/download/5/0/3/503f0020-b1f0-4da6-a575-ea5c5b9ebf95/KinectRuntime-v2.2_1811.zip";
    public const long Bytes = 75_000_000;

    /// <summary>Windows holds the driver, whether or not a Kinect was ever plugged in.</summary>
    public static bool IsDriverStored
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            var store = Path.Combine(Environment.SystemDirectory, "DriverStore", "FileRepository");
            return Directory.Exists(store) && Directory.EnumerateDirectories(store, "kinectsensor.inf_*").Any();
        }
    }

    public async Task InstallAsync(IProgress<SetupProgress> progress, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new SetupException("The Kinect only works on Windows.");
        var work = Directory.CreateTempSubdirectory("singularity-kinect-").FullName;
        try
        {
            var driver = await FetchAsync(work, progress, ct).ConfigureAwait(false);
            progress.Report(new SetupProgress("Say yes to Windows' question", Bytes, Bytes));
            // Hands the driver to Windows as "Install" in the file's right-click menu does, without a box to click away.
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
            {
                Arguments = $"/add-driver \"{driver}\" /install", UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is not null) await process.WaitForExitAsync(ct).ConfigureAwait(false);
            if (!IsDriverStored) throw new SetupException("Windows didn't install the Kinect software. Try again, or follow the steps on Microsoft's page.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // "no" to Windows' question
        {
            throw new SetupException("Windows needs your permission to install the Kinect software. Try again and choose Yes.", ex);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new SetupException("The Kinect software couldn't be installed: " + ex.Message, ex);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* still open after a stop; Windows clears its temp folder */ }
        }
    }

    /// <summary>Downloads and unpacks Microsoft's package; the path of its kinectsensor.inf.</summary>
    internal async Task<string> FetchAsync(string work, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        var zip = Path.Combine(work, "kinect.zip");
        await downloader.FileAsync(Url, zip, null, null,
            (done, size) => progress.Report(new SetupProgress("Downloading from Microsoft", done, size ?? Bytes)), ct).ConfigureAwait(false);
        var files = Path.Combine(work, "files");
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, files), ct).ConfigureAwait(false);
        return Directory.EnumerateFiles(files, "kinectsensor.inf", SearchOption.AllDirectories).FirstOrDefault()
               ?? throw new SetupException("Microsoft's download isn't what was expected. Use the link to their page instead.");
    }
}
