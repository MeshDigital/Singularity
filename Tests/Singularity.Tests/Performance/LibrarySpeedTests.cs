using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Data;
using Singularity.Models;
using Singularity.Services.Repositories;
using Singularity.Tests.Architecture;
using Xunit;
using Xunit.Abstractions;

namespace Singularity.Tests.Performance;

/// <summary>Speed of the library's hot paths on a large library, built the way the app builds it.</summary>
[Collection(NonParallelCollection.Name)]
public sealed class LibrarySpeedTests
{
    private readonly ITestOutputHelper _output;

    public LibrarySpeedTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Counts what SQLite plans to do instead of timing it, so a busy computer can't fail it:
    /// the newest-first page must come straight from an index, not from sorting every song.
    /// </summary>
    [Fact]
    public async Task NewestFirstPage_IsReadFromAnIndex()
    {
        using var scope = new FreshDatabaseScope();
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();

        using var connection = scope.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN SELECT * FROM LibraryEntries ORDER BY AddedAt DESC LIMIT 100";
        using var reader = cmd.ExecuteReader();
        var plan = new List<string>();
        while (reader.Read()) plan.Add(reader.GetString(3));

        Assert.Contains(plan, step => step.Contains("IX_LibraryEntries_AddedAt"));
        Assert.DoesNotContain(plan, step => step.Contains("TEMP B-TREE"));
    }

    /// <summary>Prints timings; needs <c>SINGULARITY_PERF=1</c>, so normal runs stay quick.</summary>
    [Fact, Trait("Category", "Perf")]
    public async Task PrintTimings()
    {
        if (Environment.GetEnvironmentVariable("SINGULARITY_PERF") != "1") return;

        const int songs = 20_000, playlists = 40;
        using var scope = new FreshDatabaseScope();
        var db = FreshDatabaseSchemaParityTests.CreateDatabaseService();
        await db.InitAsync();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var context = new AppDbContext())
        {
            context.ChangeTracker.AutoDetectChangesEnabled = false;
            var lists = Enumerable.Range(0, playlists).Select(i => new PlaylistJobEntity
                { Id = Guid.NewGuid(), SourceTitle = $"List {i}", SourceType = "Test", DestinationFolder = "x", CreatedAt = start }).ToList();
            context.Projects.AddRange(lists);
            for (var i = 0; i < songs; i++)
            {
                var added = start.AddSeconds(i * 7919L % songs);
                context.LibraryEntries.Add(new LibraryEntryEntity
                {
                    UniqueHash = $"h{i}", Artist = $"Artist {i % 500}", Title = $"Song {i}", FilePath = $"/music/{i}.flac", AddedAt = added,
                });
                context.PlaylistTracks.Add(new PlaylistTrackEntity
                {
                    Id = Guid.NewGuid(), PlaylistId = lists[i % playlists].Id, Artist = $"Artist {i % 500}", Title = $"Song {i}",
                    TrackUniqueHash = $"h{i}", Status = TrackStatus.Downloaded, ResolvedFilePath = $"/music/{i}.flac", AddedAt = added,
                });
            }
            await context.SaveChangesAsync();
        }

        var repository = new TrackRepository(NullLogger<TrackRepository>.Instance);
        await repository.GetPagedAllTracksAsync(0, 100);
        await MeasureAsync("first page of the library", () => repository.GetPagedAllTracksAsync(0, 100));
        await MeasureAsync("page 100 of the library", () => repository.GetPagedAllTracksAsync(10_000, 100));
        await MeasureAsync("search", () => repository.GetPagedAllTracksAsync(0, 100, filter: "Song 19"));
        await MeasureAsync("every playlist with its tracks", () => db.LoadAllPlaylistJobsAsync());
        await MeasureAsync("whole library", () => db.GetAllLibraryEntriesAsync());
        await MeasureAsync("open a database context", async () =>
        {
            await using var context = new AppDbContext();
            return context.Model;
        });
    }

    private async Task MeasureAsync<T>(string what, Func<Task<T>> work)
    {
        var times = new List<double>();
        for (var i = 0; i < 7; i++)
        {
            var clock = Stopwatch.StartNew();
            await work();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        _output.WriteLine($"{what}: {times.OrderBy(t => t).ElementAt(3):F2} ms");
    }
}
