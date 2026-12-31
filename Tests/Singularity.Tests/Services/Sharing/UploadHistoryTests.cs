using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Data.Entities;
using Singularity.Models;
using Singularity.Services;
using Singularity.Services.Sharing;
using Singularity.Tests.Architecture;
using Singularity.ViewModels;
using Xunit;

namespace Singularity.Tests.Services.Sharing;

public sealed class UploadRowsTests
{
    private static readonly DateTime T = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheQueueSnapshot_ShowsUploadingWaitingAndWaitingForWord()
    {
        var queue = new UploadQueue(() => new UploadLimits(1, 100), name => name == "carl");
        queue.Request("ann", "a1");
        queue.Request("bob", "b1");
        queue.Request("carl", "c1");

        var snapshot = queue.Snapshot();

        Assert.Equal(UploadEntryState.Uploading, snapshot[0].State);
        Assert.Equal("ann", snapshot[0].Username);
        Assert.Equal(UploadEntryState.Waiting, snapshot.Single(e => e.Username == "bob").State);
        Assert.Equal(UploadEntryState.WaitingForWord, snapshot.Single(e => e.Username == "carl").State);
    }
}

[Collection(NonParallelCollection.Name)]
public sealed class UploadHistoryDatabaseTests
{
    [Fact]
    public async Task SavedUploads_AreListedPerPerson_AndSummed()
    {
        var db = FreshDatabaseSchemaParityTests.CreateDatabaseService();
        var bus = new EventBusService();
        using var service = new UploadHistoryService(db, bus, NullLogger<UploadHistoryService>.Instance);
        var person = "ann-" + Guid.NewGuid().ToString("N");
        var changed = 0;
        using var _ = bus.GetEvent<UploadsChangedEvent>().Subscribe(e => changed++);
        var t = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        await service.SaveAsync(new UploadFinishedEvent(new UploadHistoryEntity { PeerUsername = person, Filename = "a.flac", SizeBytes = 100, RequestedAtUtc = t, FinishedAtUtc = t.AddMinutes(1), Outcome = UploadHistoryEntity.Completed }));
        await service.SaveAsync(new UploadFinishedEvent(new UploadHistoryEntity { PeerUsername = person, Filename = "b.flac", SizeBytes = 200, RequestedAtUtc = t, FinishedAtUtc = t.AddMinutes(2), Outcome = UploadHistoryEntity.Completed }));
        await service.SaveAsync(new UploadFinishedEvent(new UploadHistoryEntity { PeerUsername = person, Filename = "c.flac", SizeBytes = 300, RequestedAtUtc = t, FinishedAtUtc = t.AddMinutes(3), Outcome = UploadHistoryEntity.Failed }));

        var history = await db.GetUploadHistoryForUserAsync(person);
        Assert.Equal(new[] { "c.flac", "b.flac", "a.flac" }, history.Select(h => h.Filename).ToArray());

        var summary = (await db.GetUploadedUsersSummaryAsync()).Single(s => s.Username == person);
        Assert.Equal(3, summary.TotalFiles);
        Assert.Equal(2, summary.CompletedFiles);
        Assert.Equal(300, summary.CompletedBytes);
        Assert.Equal(t.AddMinutes(3), summary.LastAtUtc);
        Assert.Equal(3, changed);
    }
}
