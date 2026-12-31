using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Singularity.Data;
using Singularity.Services;
using Singularity.Tests.Architecture;
using Xunit;

namespace Singularity.Tests.Services.Data;

/// <summary>What happens to the songs when the database is reset or found damaged at startup.</summary>
[Collection(NonParallelCollection.Name)]
public class DatabaseRecoveryTests
{
    private static async Task AddSongAsync(string hash)
    {
        using var context = new AppDbContext();
        context.LibraryEntries.Add(new LibraryEntryEntity
        {
            UniqueHash = hash, Artist = "Artist", Title = hash, FilePath = "/music/" + hash + ".flac", AddedAt = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    private static string[] Songs()
    {
        using var context = new AppDbContext();
        return context.LibraryEntries.Select(e => e.UniqueHash).OrderBy(h => h).ToArray();
    }

    [Fact]
    public async Task UpdatingTheSchema_KeepsSongsAddedSinceTheLastStart()
    {
        using var scope = new FreshDatabaseScope();
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();
        await AddSongAsync("before");
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync(); // the start that takes a backup
        await AddSongAsync("after");

        await File.WriteAllTextAsync(SchemaMigratorService.ForceResetMarkerPath(), "now");
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();

        Assert.Equal(new[] { "after", "before" }, Songs());
        Assert.False(File.Exists(SchemaMigratorService.ForceResetMarkerPath()));
    }

    [Fact]
    public async Task ADamagedDatabase_IsKeptAsideAndTheLastBackupRestored()
    {
        using var scope = new FreshDatabaseScope();
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();
        await AddSongAsync("song");
        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();
        SqliteConnection.ClearAllPools();
        File.WriteAllText(scope.DbPath, "this is not a database, whatever its name says");

        await FreshDatabaseSchemaParityTests.CreateDatabaseService().InitAsync();

        Assert.Equal(new[] { "song" }, Songs());
        var kept = Path.Combine(LibraryDatabaseMaintenance.GetBackupDirectory(scope.DbPath), "library.damaged.db");
        Assert.StartsWith("this is not a database", File.ReadAllText(kept));
    }
}
