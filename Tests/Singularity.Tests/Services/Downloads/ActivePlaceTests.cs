using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Singularity.Services.Downloads;
using Xunit;

namespace Singularity.Tests.Services.Downloads;

/// <summary>A track waiting in a peer's queue gives its active place back, exactly once.</summary>
public class ActivePlaceTests
{
    [Fact]
    public void APlace_IsGivenBackOnce_HoweverOftenItIsAsked()
    {
        var free = new SemaphoreSlim(1, 50);
        var pool = new ActivePlacePool(free);
        Assert.True(free.Wait(0));
        var place = pool.AlreadyTaken();

        Assert.True(place.GiveBack());
        Assert.False(place.GiveBack());

        Assert.Equal(1, free.CurrentCount);
    }

    [Fact]
    public void APeerStartingWhileAllPlacesAreBusy_RunsAsAnExtra_ThatIsPaidBackFirst()
    {
        var free = new SemaphoreSlim(1, 50);
        var pool = new ActivePlacePool(free);
        Assert.True(free.Wait(0));
        var waiting = pool.AlreadyTaken();
        waiting.GiveBack();
        Assert.True(free.Wait(0)); // the next track took the place
        var next = pool.AlreadyTaken();

        Assert.True(waiting.TakeBackEvenIfFull());
        Assert.Equal(1, pool.Extra);

        next.GiveBack(); // pays the extra back: no new track may start yet
        Assert.Equal(0, pool.Extra);
        Assert.Equal(0, free.CurrentCount);

        waiting.GiveBack();
        Assert.Equal(1, free.CurrentCount);
    }

    [Fact]
    public async Task AWaitThatEndsWithoutADownload_WaitsForAFreePlace()
    {
        var free = new SemaphoreSlim(1, 50);
        var pool = new ActivePlacePool(free);
        Assert.True(free.Wait(0));
        var waiting = pool.AlreadyTaken();
        waiting.GiveBack();
        Assert.True(free.Wait(0));
        var next = pool.AlreadyTaken();

        var retake = waiting.TakeBackWhenFreeAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(retake.IsCompleted);

        next.GiveBack();
        await retake.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(waiting.IsHeld);
        Assert.Equal(0, free.CurrentCount);
    }

    [Fact]
    public async Task GivingAndTakingFromManyThreads_NeverLeaksAPlace()
    {
        var free = new SemaphoreSlim(4, 50);
        var pool = new ActivePlacePool(free);
        var places = Enumerable.Range(0, 4).Select(_ => { Assert.True(free.Wait(0)); return pool.AlreadyTaken(); }).ToList();

        await Task.WhenAll(places.Select(place => Task.Run(() =>
        {
            for (var i = 0; i < 2_000; i++)
            {
                place.GiveBack();
                place.TakeBackEvenIfFull();
                place.GiveBack();
                place.GiveBack();
                place.TakeBackEvenIfFull();
            }
        })));
        foreach (var place in places) place.GiveBack();

        Assert.Equal(0, pool.Extra);
        Assert.Equal(4, free.CurrentCount);
    }
}
