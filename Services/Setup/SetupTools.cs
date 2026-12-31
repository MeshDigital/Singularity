using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Singularity.Services.Inference;

namespace Singularity.Services.Setup;

/// <summary>How far an install is.</summary>
/// <param name="Doing">What is happening now, for the user.</param>
/// <param name="Done">Bytes of the whole install so far, estimated where the exact size isn't known yet.</param>
public sealed record SetupProgress(string Doing, long Done, long Total)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp(Done / (double)Total, 0, 1);
}

/// <summary>An install stopped for a reason the user can do something about; the message is for them.</summary>
public sealed class SetupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Downloads a file with progress and checks it before anyone uses it.</summary>
public sealed class SetupDownloader(HttpClient http)
{
    /// <summary>A connection that sends nothing for this long is given up.</summary>
    internal TimeSpan Stall { get; init; } = TimeSpan.FromSeconds(60);

    public Task<string> TextAsync(string url, CancellationToken ct) => Reach(url, () => http.GetStringAsync(url, ct), ct);

    /// <param name="sha256">The expected checksum in hex, or null.</param>
    /// <param name="sha512">The expected checksum in base64, or null.</param>
    /// <param name="progress">Bytes so far, and the size when the server says it.</param>
    public Task FileAsync(string url, string path, string? sha256, string? sha512, Action<long, long?> progress, CancellationToken ct) => Reach(url, async () =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long? size = response.Content.Headers.ContentLength;
            await using (var from = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    stalled.CancelAfter(Stall);
                    int n = await from.ReadAsync(buffer, stalled.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    await to.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    progress(done += n, size);
                }
                if (size is { } expected && done != expected) throw new HttpRequestException("The connection ended too early.");
            }
            await using (var file = File.OpenRead(part))
            {
                bool good = sha256 is not null ? Convert.ToHexString(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false)).Equals(sha256, StringComparison.OrdinalIgnoreCase)
                    : sha512 is null || Convert.ToBase64String(await SHA512.HashDataAsync(file, ct).ConfigureAwait(false)) == sha512;
                if (!good) throw new SetupException($"{Path.GetFileName(path)} arrived damaged. Try again.");
            }
            File.Move(part, path, overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(part);
        }
    }, ct);

    private static async Task<T> Reach<T>(string url, Func<Task<T>> download, CancellationToken ct)
    {
        try
        {
            return await download().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException { InnerException: System.Net.Sockets.SocketException } or HttpIOException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SetupException($"The download from {new Uri(url).Host} didn't work. Check the internet connection and try again.", ex);
        }
    }
}

/// <summary>Runs a program without a window and hands over what it writes, line by line. It ends with the app.</summary>
public static class SetupProcess
{
    private const int KeptLines = 40;

    /// <exception cref="SetupException">It ended with an error; the message holds what it said about it.</exception>
    public static async Task RunAsync(string exe, IEnumerable<string> arguments, string folder, IReadOnlyDictionary<string, string> environment,
        Action<string> line, CancellationToken ct)
    {
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        foreach (var (name, value) in environment) start.Environment[name] = value;
        // Someone's own Python settings would send ours looking in the wrong place.
        start.Environment.Remove("PYTHONHOME");
        start.Environment.Remove("PYTHONPATH");

        using var process = new Process { StartInfo = start };
        var tail = new Queue<string>();
        void Heard(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            lock (tail)
            {
                if (!text.StartsWith("Progress ", StringComparison.Ordinal))
                {
                    tail.Enqueue(text.Trim());
                    if (tail.Count > KeptLines) tail.Dequeue();
                }
                line(text);
            }
        }
        process.OutputDataReceived += (_, e) => Heard(e.Data);
        process.ErrorDataReceived += (_, e) => Heard(e.Data);
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new SetupException($"{Path.GetFileName(exe)} couldn't be started: {ex.Message}", ex); }

        using var job = WindowsJobObject.TryCreateKillOnClose();
        job?.TryAssign(process);
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000); // or its files are still locked when the user tries again
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { /* already gone */ }
            throw;
        }
        if (process.ExitCode == 0) return;
        string[] said;
        lock (tail) said = tail.ToArray();
        Serilog.Log.Warning("Setup: {Exe} ended with {Code}: {Output}", exe, process.ExitCode, string.Join(Environment.NewLine, said));
        throw new SetupException(Explain(said));
    }

    /// <summary>The line that says what went wrong, or what to do about the usual causes.</summary>
    internal static string Explain(IReadOnlyList<string> said)
    {
        bool Says(params string[] any) => said.Any(l => any.Any(a => l.Contains(a, StringComparison.OrdinalIgnoreCase)));
        if (Says("No space left", "not enough space", "WinError 112", "Errno 28")) return "The disk is full. Free some space and try again; it carries on where it stopped.";
        if (Says("getaddrinfo", "NewConnectionError", "ConnectionError", "Read timed out", "ReadTimeout", "Max retries exceeded", "ConnectionResetError", "IncompleteRead"))
            return "The connection was lost. Try again; it carries on where it stopped.";
        if (Says("WinError 32", "WinError 5]", "Access is denied")) return "Another program is using these files. Close other copies of Singularity and try again.";
        var error = said.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) ?? said.LastOrDefault() ?? "It stopped without saying why.";
        return error.Length > 300 ? error[..300] + "…" : error;
    }
}
