using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Singularity.Configuration;
using Singularity.Data;
using Singularity.Models;
using Singularity.Services;
using Singularity.Services.AutoDownload;
using Singularity.Services.IO;
using Singularity.Services.Models;
using Singularity.Services.Repositories;

namespace Singularity.Tests.Services.Downloads;

/// <summary>
/// A real DownloadManager with its own database, settings file and download folder, and a pretend Soulseek client.
/// Songs are given their source directly; nothing is searched.
/// </summary>
internal sealed class DownloadTestEnv : IDisposable
{
    public delegate Task<bool> Peer(string user, string partPath, Action<TransferLifecycleUpdate> lifecycle, long offset, CancellationToken ct);

    private readonly string? _previousDb = Environment.GetEnvironmentVariable(SingularityPaths.DbPathEnvironmentVariable);
    private readonly string _folder = Directory.CreateTempSubdirectory("singularity-downloads-").FullName;

    public Mock<ISoulseekAdapter> Soulseek { get; } = new();
    public DownloadManager Manager { get; }
    public CrashRecoveryJournal Journal { get; }
    public AppConfig Config { get; }

    public DownloadTestEnv(Peer peer)
    {
        Environment.SetEnvironmentVariable(SingularityPaths.DbPathEnvironmentVariable, Path.Combine(_folder, "library.db"));

        Soulseek.SetupGet(s => s.IsConnected).Returns(true);
        Soulseek.SetupGet(s => s.IsLoggedIn).Returns(true);
        Soulseek.Setup(s => s.DownloadAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<IProgress<double>?>(),
                It.IsAny<Action<TransferLifecycleUpdate>?>(), It.IsAny<CancellationToken>(), It.IsAny<long>(), It.IsAny<bool>()))
            .Returns((string user, string _, string path, long? _, IProgress<double>? _, Action<TransferLifecycleUpdate>? lifecycle,
                CancellationToken ct, long offset, bool _) => peer(user, path, lifecycle ?? (_ => { }), offset, ct));

        Config = new AppConfig
        {
            DownloadDirectory = Path.Combine(_folder, "Downloads"),
            MaxConcurrentDownloads = 2,
            StallTimeoutSeconds = 600,
            PreferredFormats = new List<string> { "flac" },
        };
        Directory.CreateDirectory(Config.DownloadDirectory);

        var database = new DatabaseService(
            NullLogger<DatabaseService>.Instance,
            new SchemaMigratorService(NullLogger<SchemaMigratorService>.Instance),
            new TrackRepository(NullLogger<TrackRepository>.Instance),
            new Mock<IFileWriteService>().Object);
        database.InitAsync().GetAwaiter().GetResult();
        Journal = new CrashRecoveryJournal(NullLogger<CrashRecoveryJournal>.Instance);
        Journal.InitAsync().GetAwaiter().GetResult();

        var formatter = new FileNameFormatter();
        Manager = new DownloadManager(
            NullLogger<DownloadManager>.Instance, Config, new ConfigManager(Path.Combine(_folder, "config.ini")),
            Soulseek.Object, formatter, database, new Mock<ILibraryService>().Object, new EventBusService(),
            Uninitialized<DownloadDiscoveryService>(), Uninitialized<AutoSearchService>(),
            new PathProviderService(Config, formatter, NullLogger<PathProviderService>.Instance),
            new SafeWriteService(NullLogger<SafeWriteService>.Instance, Journal),
            new PrefetchVerifier(NullLogger<PrefetchVerifier>.Instance, Config, database),
            Journal, new PeerReliabilityService(database), new Mock<INetworkHealthService>().Object,
            new Mock<Singularity.Services.Diagnostics.ITrackAuditLogger>().Object)
        {
            SamePeerRetryDelay = TimeSpan.Zero,
        };
    }

    public static Track Source(string peer, string title = "Song", long size = 100_000) => new()
    {
        Artist = "Artist", Title = title, Username = peer, Filename = $@"music\{peer}\{title}.flac",
        Size = size, Bitrate = 1000, Format = "flac", Length = 240,
    };

    /// <summary>Queues a song with a source and lets the engine run.</summary>
    public async Task<DownloadContext> QueueAsync(string peer, string title = "Song")
    {
        await Manager.StartAsync();
        if (!Manager.IsPaused) await Manager.TogglePauseEngineAsync();
        var hash = Guid.NewGuid().ToString("N");
        await Manager.QueueTracksAsync(new List<PlaylistTrack>
        {
            new() { Id = Guid.NewGuid(), TrackUniqueHash = hash, Artist = "Artist", Title = title, Status = TrackStatus.Missing, Priority = 0 },
        });
        var ctx = Manager.ActiveDownloads.Single(d => d.GlobalId == hash);
        ctx.OverrideCandidate = Source(peer, title);
        await Manager.TogglePauseEngineAsync();
        return ctx;
    }

    public static async Task UntilAsync(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Not within 20 s: {what}");
            await Task.Delay(20);
        }
    }

    private static T Uninitialized<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    public void Dispose()
    {
        try
        {
            Manager.StopAsync().GetAwaiter().GetResult();
            Manager.Dispose();
            Journal.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
        finally
        {
            Environment.SetEnvironmentVariable(SingularityPaths.DbPathEnvironmentVariable, _previousDb);
            try { Directory.Delete(_folder, recursive: true); }
            catch (IOException) { /* a file still held by SQLite; the system cleans the temp folder */ }
        }
    }
}
