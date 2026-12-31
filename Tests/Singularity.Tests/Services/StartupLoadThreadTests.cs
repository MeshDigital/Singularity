using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Singularity.Configuration;
using Singularity.Data;
using Singularity.Data.Entities;
using Singularity.Models;
using Singularity.Services;
using Singularity.Services.IO;
using Singularity.Services.Library;
using Singularity.Services.Repositories;
using Xunit;

namespace Singularity.Tests.Services;

/// <summary>
/// The whole-library loads that view models start from their constructors must not run their
/// database work on the calling (UI) thread: together they kept the window away for seconds.
/// </summary>
[Collection(NonParallelCollection.Name)]
public sealed class StartupLoadThreadTests
{
    [Fact]
    public async Task WholeLibraryLoads_DoNotQueryOnTheCallingThread()
    {
        using var scope = new FreshDatabaseScope();
        await using (var db = new AppDbContext())
        {
            await db.Database.EnsureCreatedAsync();
            var playlist = new PlaylistJobEntity { Id = Guid.NewGuid(), SourceTitle = "Set", SourceType = "Test", DestinationFolder = "x" };
            db.Projects.Add(playlist);
            db.LibraryEntries.Add(new LibraryEntryEntity { UniqueHash = "gone1", Artist = "A", Title = "1", FilePath = "/no/such/1.flac" });
            db.LibraryEntries.Add(new LibraryEntryEntity { UniqueHash = "gone2", Artist = "B", Title = "2", FilePath = "/no/such/2.flac" });
            await db.SaveChangesAsync();
        }

        var database = new DatabaseService(
            NullLogger<DatabaseService>.Instance,
            new SchemaMigratorService(NullLogger<SchemaMigratorService>.Instance),
            new TrackRepository(NullLogger<TrackRepository>.Instance),
            new Mock<IFileWriteService>().Object);
        var library = new LibraryService(
            NullLogger<LibraryService>.Instance, database, new AppConfig(), new EventBusService(), new LibraryCacheService());

        Task<List<PlaylistJob>>? playlists = null;
        Task<LifecycleSnapshot>? snapshot = null;
        var queryThreads = new ConcurrentBag<int>();
        var caller = new Thread(() =>
        {
            playlists = library.LoadAllPlaylistJobsAsync();
            snapshot = new LifecycleProjectionService(library).ComputeSnapshotAsync();
        });

        using (new QueryThreadRecorder(queryThreads))
        {
            caller.Start();
            caller.Join();
            await Task.WhenAll(playlists!, snapshot!);
        }

        Assert.NotEmpty(queryThreads);
        Assert.DoesNotContain(caller.ManagedThreadId, queryThreads);
        Assert.Single(await playlists!);
        Assert.Equal(2, (await snapshot!).Metrics.StaleIndexed);

        // Missing files are still logged, now in one transaction.
        await using var check = new AppDbContext();
        Assert.Equal(2, await check.ActivityLogs.CountAsync(l => l.Action == "ingestion_missing_detected"));
    }

    /// <summary>Records the thread of every EF Core command while it is alive.</summary>
    private sealed class QueryThreadRecorder : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly ConcurrentBag<int> _threads;
        private readonly List<IDisposable> _subscriptions = new();

        public QueryThreadRecorder(ConcurrentBag<int> threads)
        {
            _threads = threads;
            _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == DbLoggerCategory.Name)
                lock (_subscriptions) _subscriptions.Add(listener.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Key == Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuting.Name)
                _threads.Add(Environment.CurrentManagedThreadId);
        }

        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose()
        {
            lock (_subscriptions) _subscriptions.ForEach(s => s.Dispose());
        }
    }
}
