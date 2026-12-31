using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Singularity.Models;
using Singularity.Services;
using Singularity.Services.Downloads;
using Xunit;
using static Singularity.Tests.Services.Downloads.DownloadTestEnv;

namespace Singularity.Tests.Services.Downloads;

/// <summary>What the download engine does with a song's transfers, retries and partial file.</summary>
[Collection(NonParallelCollection.Name)]
public class DownloadEngineTests
{
    private static readonly TransferLifecycleUpdate Started = new(TransferLifecyclePhase.Transferring, "Transfer started");
    private static readonly TransferLifecycleUpdate Queued = new(TransferLifecyclePhase.RemoteQueued, "Queued remotely by peer");

    /// <summary>A file that reads as ten seconds of FLAC, so the check after a download accepts it.</summary>
    private static byte[] Flac(int size)
    {
        var file = new byte[size];
        // Marker, one (last) STREAMINFO block of 34 bytes, 4096-sample blocks, 44.1 kHz stereo 16 bit, 441,000 samples.
        byte[] header = [0x66, 0x4C, 0x61, 0x43, 0x80, 0, 0, 34, 0x10, 0, 0x10, 0, 0, 0, 0, 0, 0, 0, 0x0A, 0xC4, 0x42, 0xF0, 0, 0x06, 0xBA, 0xA8];
        header.CopyTo(file, 0);
        return file;
    }

    /// <summary>Records transfers; the count of two writers in one file at the same time must stay zero.</summary>
    private sealed class Transfers
    {
        private readonly ConcurrentDictionary<string, int> _open = new();
        public ConcurrentQueue<(string User, long Offset)> Asked { get; } = new();
        public int Clashes;

        public async Task<bool> RunAsync(string user, string path, long offset, Func<Task<bool>> transfer)
        {
            Asked.Enqueue((user, offset));
            if (_open.AddOrUpdate(path, 1, (_, n) => n + 1) > 1) Interlocked.Increment(ref Clashes);
            try { return await transfer(); }
            finally { _open.AddOrUpdate(path, 0, (_, n) => n - 1); }
        }
    }

    [Fact]
    public void ATrackReadByTwoRefillsAtOnce_IsInTheQueueOnce()
    {
        using var env = new DownloadTestEnv((_, _, _, _, _) => Task.FromResult(true));
        var row = new Singularity.Data.PlaylistTrackEntity { Id = Guid.NewGuid(), Artist = "Artist", Title = "Song", TrackUniqueHash = "artist-song", Status = TrackStatus.Missing };

        env.Manager.HydrateAndAddEntities([row]);
        env.Manager.HydrateAndAddEntities([row]);

        Assert.Single(env.Manager.ActiveDownloads, d => d.Model.Id == row.Id);
    }

    [Fact]
    public async Task TheSameSongQueuedTwice_NeverHasTwoTransfersInOneFile()
    {
        var transfers = new Transfers();
        var finishFirst = new TaskCompletionSource();
        using var env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            lifecycle(Started);
            await finishFirst.Task.WaitAsync(ct);
            await File.WriteAllBytesAsync(path, Flac(100_000), ct);
            return true;
        }));

        await env.QueueAsync("first");
        await UntilAsync(() => transfers.Asked.Count == 1);
        var second = await env.QueueAsync("second");
        await UntilAsync(() => second.State == PlaylistTrackState.Downloading);
        await Task.Delay(300);
        Assert.Single(transfers.Asked); // the second one waits

        finishFirst.SetResult();
        await UntilAsync(() => !second.IsInProgress);

        Assert.Equal(0, transfers.Clashes);
        Assert.Single(transfers.Asked); // and then uses the file that is there
        Assert.Equal(PlaylistTrackState.Completed, second.State);
    }

    [Fact]
    public async Task ASlowPeer_IsLetGoOf_BeforeTheOtherSourceStarts()
    {
        var transfers = new Transfers();
        using var env = new FullDownloadTestEnv();
        env.Config.StallTimeoutSeconds = 600;
        env.Config.EnableHedgedDownloadFailover = true;
        Track Found(string peer, int queue) => new()
        {
            Artist = "Artist", Title = "Title from none", Username = peer, Filename = $@"music\{peer}\Artist - Title from none.flac",
            Size = 30_000_000, Bitrate = 1000, Format = "flac", Length = 240, HasFreeUploadSlot = false, QueueLength = queue,
        };
        env.SearchResults.AddRange([Found("slow", 1), Found("other", 40)]);
        env.Soulseek.Setup(s => s.DownloadAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<IProgress<double>?>(),
                It.IsAny<Action<TransferLifecycleUpdate>?>(), It.IsAny<CancellationToken>(), It.IsAny<long>(), It.IsAny<bool>()))
            .Returns((string user, string file, string path, long? _, IProgress<double>? _, Action<TransferLifecycleUpdate>? lifecycle,
                CancellationToken ct, long offset, bool _) => transfers.RunAsync(user, path, offset, async () =>
            {
                lifecycle?.Invoke(Started);
                await File.WriteAllBytesAsync(path, new byte[10_000], CancellationToken.None);
                if (user != "slow") return false;
                var ctx = env.Manager.ActiveDownloads.Single();
                try
                {
                    // A few hundred bytes a second. The clock is moved on, so the test doesn't take the 15 seconds.
                    for (var bytes = 100L; ; bytes += 100)
                    {
                        env.Soulseek.Raise(s => s.DownloadProgressChanged += null,
                            new DownloadProgressEventArgs(file, user, bytes / 30_000_000d, bytes, 30_000_000));
                        if (ctx.StallStartTime is { } since) ctx.StallStartTime = since.AddSeconds(-4);
                        await Task.Delay(50, ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    await Task.Delay(300, CancellationToken.None); // a transfer takes a moment to end
                    throw;
                }
            }));

        await env.QueueAsync("none", withSource: false);
        await UntilAsync(() => transfers.Asked.Any(t => t.User == "other"));

        Assert.Equal("slow", transfers.Asked.First().User);
        Assert.Equal(0, transfers.Clashes);
        Assert.Equal(0, transfers.Asked.First(t => t.User == "other").Offset); // not glued onto the slow peer's bytes
    }

    [Fact]
    public async Task ASteadyTransfer_IsNotTakenForASlowOne()
    {
        var transfers = new Transfers();
        DownloadTestEnv? env = null;
        using var _ = env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            lifecycle(Started);
            var ctx = env!.Manager.ActiveDownloads.Single();
            ctx.HedgeMatch = Source("other");
            for (var i = 1; i <= 20; i++)
            {
                env.Soulseek.Raise(s => s.DownloadProgressChanged += null,
                    new DownloadProgressEventArgs(Source("steady").Filename!, "steady", i / 20d, i * 5_000L, 100_000));
                if (ctx.StallStartTime is { } since) ctx.StallStartTime = since.AddSeconds(-20);
                await Task.Delay(50, ct); // 100 KB/s
            }
            Assert.True(ctx.CurrentSpeed > 15 * 1024, $"measured {ctx.CurrentSpeed} bytes a second");
            await File.WriteAllBytesAsync(path, new byte[100_000], ct);
            return true;
        }));
        env.Config.EnableHedgedDownloadFailover = true;

        var song = await env.QueueAsync("steady");
        await UntilAsync(() => transfers.Asked.Count > 0 && !song.IsInProgress);

        Assert.Equal("steady", Assert.Single(transfers.Asked).User);
    }

    [Fact]
    public async Task HardRetry_DuringATransfer_StartsOver_AfterThatTransferHasEnded()
    {
        var transfers = new Transfers();
        using var env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            lifecycle(Started);
            await File.WriteAllBytesAsync(path, new byte[30_000], CancellationToken.None);
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException)
            {
                await Task.Delay(500, CancellationToken.None);
                throw;
            }
            return false;
        }));
        var song = await env.QueueAsync("peer");
        await UntilAsync(() => transfers.Asked.Count == 1 && song.State == PlaylistTrackState.Downloading);

        song.OverrideCandidate = Source("peer");
        await env.Manager.HardRetryTrack(song.GlobalId);
        await UntilAsync(() => transfers.Asked.Count == 2);

        Assert.Equal(0, transfers.Clashes);
        Assert.Equal(0, transfers.Asked.Last().Offset); // starting over means from 0, also at the same peer
        await UntilAsync(() => song.State == PlaylistTrackState.Downloading); // it used to end as Cancelled
    }

    [Theory]
    [InlineData("peer", 60_000)]   // the same file of the same peer: continued
    [InlineData("another", 0)]     // someone else's recording: started over
    public async Task APartialFile_IsOnlyContinued_FromTheSourceThatWroteIt(string nextPeer, long expectedOffset)
    {
        var transfers = new Transfers();
        using var env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            lifecycle(Started);
            if (transfers.Asked.Count == 1) await File.WriteAllBytesAsync(path, new byte[60_000], CancellationToken.None);
            await Task.Delay(Timeout.Infinite, ct);
            return false;
        }));
        var song = await env.QueueAsync("peer");
        await UntilAsync(() => transfers.Asked.Count == 1 && song.PartFilePath is { } p && File.Exists(p) && new FileInfo(p).Length == 60_000);

        song.OverrideCandidate = Source(nextPeer);
        await env.Manager.PauseTrackAsync(song.GlobalId);
        await UntilAsync(() => !song.IsInProgress);
        await env.Manager.ForceStartTrack(song.GlobalId);
        await UntilAsync(() => transfers.Asked.Count == 2);

        Assert.Equal((nextPeer, expectedOffset), transfers.Asked.Last());
    }

    [Fact]
    public async Task CrashRecovery_LeavesADownloadInProgressAlone()
    {
        var transfers = new Transfers();
        using var env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            lifecycle(Started);
            await File.WriteAllBytesAsync(path, new byte[50_000], CancellationToken.None);
            await Task.Delay(Timeout.Infinite, ct);
            return false;
        }));
        var song = await env.QueueAsync("peer");
        await UntilAsync(() => song.State == PlaylistTrackState.Downloading && song.PartFilePath is { } p && File.Exists(p) && new FileInfo(p).Length == 50_000);

        await env.Manager.RecoverInterruptedDownloadsAsync();

        Assert.Equal(50_000, new FileInfo(song.PartFilePath!).Length);
        Assert.Equal(PlaylistTrackState.Downloading, song.State);
        Assert.Single(transfers.Asked);
    }

    [Fact]
    public async Task WaitingInAPeersQueue_LetsTheNextSongStart()
    {
        var transfers = new Transfers();
        var peerStarts = new TaskCompletionSource();
        using var env = new DownloadTestEnv((user, path, lifecycle, offset, ct) => transfers.RunAsync(user, path, offset, async () =>
        {
            if (user == "busy")
            {
                lifecycle(Queued);
                await peerStarts.Task.WaitAsync(ct);
            }
            lifecycle(Started);
            await Task.Delay(Timeout.Infinite, ct);
            return false;
        }));
        env.Manager.MaxActiveDownloads = 1;
        await Task.Delay(100); // the lower limit is taken in the background
        env.Config.StallTimeoutSeconds = 1; // the check that gives the place back runs every second
        env.Config.MinThroughputFloorKbps = 1;
        env.Manager.GivePlaceBackAfter = TimeSpan.Zero;

        await env.QueueAsync("busy", "One");
        await UntilAsync(() => env.Manager.WaitingForPeerCount == 1);
        env.Config.StallTimeoutSeconds = 600;
        await env.QueueAsync("free", "Two");
        await UntilAsync(() => transfers.Asked.Any(t => t.User == "free"));

        peerStarts.SetResult(); // its turn came: it runs beside the other one instead of being turned away
        await UntilAsync(() => env.Manager.ActiveWorkerSlots == 2);
        Assert.Equal(0, env.Manager.WaitingForPeerCount);
    }

    [Theory]
    [InlineData("Banned", DownloadFailureReason.RemoteAccessDenied)]
    [InlineData("File not shared.", DownloadFailureReason.PeerRejected)]
    [InlineData("Too many files", DownloadFailureReason.RemoteQueueDenied)]
    public void ARefusalByOnePeer_MeansTryingAnother(string message, DownloadFailureReason reason)
    {
        // Wrapped, as it arrives from some async paths.
        var result = DownloadManager.ClassifyTransferFailure(new AggregateException(new InvalidOperationException(message)));

        Assert.Equal(reason, result.RetryFailureReason);
        Assert.True(result.RetryFailureReason.ShouldAutoRetry());
        Assert.False(result.ResetPartAndRetry);
    }

    [Fact]
    public void AReadErrorAtThePeer_StartsTheFileOver()
        => Assert.True(DownloadManager.ClassifyTransferFailure(new InvalidOperationException("File read error.")).ResetPartAndRetry);
}
