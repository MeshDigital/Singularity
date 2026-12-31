using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Singularity.Services.Downloads;

/// <summary>Whether an existing <c>.part</c> file may be continued.</summary>
/// <param name="Resume">True: continue from <paramref name="ConfirmedBytes"/>. False: delete the .part and start from 0.</param>
/// <param name="Reason">Why, for the log.</param>
public readonly record struct PartResumeDecision(bool Resume, long ConfirmedBytes, string Reason);

/// <summary>
/// Rules for <c>.part</c> files. A partial download may only be continued from the <b>same</b> source: the same
/// peer, the same remote file and the same size. Bytes from another peer's file (a different encode, edit or remix
/// of the "same" song) must never be glued onto it, so without proof of origin the .part is discarded.
/// Only one transfer at a time may write to a .part (<see cref="OpenAsync"/>), and every clean-up deletes the real
/// file instead of rebuilding a path from Artist/Album/Title (which never existed and created empty folders).
/// </summary>
public static class PartFileGuard
{
    public const string PartSuffix = ".part";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Writers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Waits until no other transfer writes to this .part, and keeps others out until the result is disposed. Two
    /// transfers of one song (a retry beside the one it replaces, or the same song queued twice) resolve to the
    /// same file.
    /// </summary>
    public static async Task<IDisposable> OpenAsync(string partPath, CancellationToken ct)
    {
        // Entries are kept: one small semaphore per song downloaded in this session.
        var writer = Writers.GetOrAdd(Path.GetFullPath(partPath), _ => new SemaphoreSlim(1, 1));
        await writer.WaitAsync(ct).ConfigureAwait(false);
        return new Turn(writer);
    }

    private sealed class Turn(SemaphoreSlim writer) : IDisposable
    {
        private SemaphoreSlim? _writer = writer;
        public void Dispose() => Interlocked.Exchange(ref _writer, null)?.Release();
    }

    /// <summary>Decides whether to continue a .part, from the crash journal's record of the previous attempt.</summary>
    /// <param name="journalUser">Peer of the previous attempt (from the journal); null when there is no record.</param>
    public static PartResumeDecision DecideResume(
        string? journalUser, string? journalFile, long journalSize, long journalConfirmedBytes,
        string? newUser, string? newFile, long newSize)
    {
        if (string.IsNullOrEmpty(journalUser) || string.IsNullOrEmpty(journalFile))
            return new(false, 0, "no record of which source wrote the partial file");
        if (!string.Equals(journalUser, newUser, StringComparison.OrdinalIgnoreCase))
            return new(false, 0, $"partial file came from peer '{journalUser}', the new source is '{newUser}'");
        if (!string.Equals(journalFile, newFile, StringComparison.Ordinal))
            return new(false, 0, "partial file came from a different remote file");
        if (journalSize > 0 && newSize > 0 && journalSize != newSize)
            return new(false, 0, $"partial file was for {journalSize} bytes, the new source has {newSize}");
        return new(true, Math.Max(0, journalConfirmedBytes), "same peer, file and size");
    }

    /// <summary>
    /// Every place the track's .part can be: the path recorded when the download started, and the resolved final
    /// path + ".part" (saved with the track, so it survives a restart). Never builds a path from tags.
    /// </summary>
    public static IReadOnlyList<string> CandidatePartPaths(string? recordedPartPath, string? resolvedFilePath)
    {
        var paths = new List<string>(2);
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                paths.Add(path);
        }

        Add(recordedPartPath);
        if (!string.IsNullOrWhiteSpace(resolvedFilePath))
            Add(resolvedFilePath.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase) ? resolvedFilePath : resolvedFilePath + PartSuffix);
        return paths;
    }

    /// <summary>Deletes whichever candidate .part files exist; returns the paths deleted.</summary>
    public static IReadOnlyList<string> DeletePartFiles(string? recordedPartPath, string? resolvedFilePath)
    {
        var deleted = new List<string>();
        foreach (var path in CandidatePartPaths(recordedPartPath, resolvedFilePath))
        {
            if (!File.Exists(path)) continue;
            File.Delete(path);
            deleted.Add(path);
        }
        return deleted;
    }
}
