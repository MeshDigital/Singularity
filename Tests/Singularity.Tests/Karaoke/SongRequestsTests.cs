using Singularity.Karaoke.Party;
using Xunit;

namespace Singularity.Tests.Karaoke;

public class SongRequestsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"requests-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void ANameAnArtistAndATitle_AreNeeded()
    {
        var r = new SongRequests();
        Assert.Contains("name", r.Add("Green Day", "Holiday", " ", "phone1").Refused);
        Assert.Contains("artist and the title", r.Add("", "Holiday", "Sam", "phone1").Refused);
        Assert.Contains("artist and the title", r.Add("Green Day", "?!", "Sam", "phone1").Refused);
        Assert.Empty(r.Items);
    }

    [Fact]
    public void AGuestHasThreeUnderWay_ByPhoneOrByName()
    {
        var r = new SongRequests();
        foreach (var title in new[] { "One", "Two", "Three" }) Assert.NotNull(r.Add("Band", title, "Sam", "phone1").Added);

        Assert.Contains("already have 3", r.Add("Band", "Four", "Alex", "phone1").Refused); // same phone, new name
        Assert.Contains("already have 3", r.Add("Band", "Four", "sam", "phone2").Refused);  // same name, new phone
        Assert.NotNull(r.Add("Band", "Four", "Robin", "phone3").Added);

        r.Finish(r.Items[0].SongKey, ready: true);
        Assert.NotNull(r.Add("Band", "Five", "Sam", "phone1").Added);
    }

    [Fact]
    public void TheRoomHasALimit()
    {
        var r = new SongRequests();
        for (int i = 0; i < SongRequests.MaxOpen; i++) Assert.NotNull(r.Add("Band", $"Song {i}", $"Guest {i}", $"phone{i}").Added);
        Assert.Contains("a lot of requests", r.Add("Band", "One more", "Late", "late").Refused);
    }

    [Fact]
    public void AnArrivedSong_IsReadyForEveryoneWhoAsked()
    {
        var r = new SongRequests();
        r.Add("Green Day", "Holiday", "Sam", "phone1");
        r.Add("green day", "Holiday (Radio Edit)", "Robin", "phone2");
        Assert.Contains("already on its way", r.Add("Green Day", "Holiday", "Sam", "phone1").Refused);

        r.Finish(r.Items[0].SongKey, ready: true);

        Assert.All(r.Items, x => Assert.Equal(SongRequestState.Ready, x.State));
        Assert.All(r.Items, x => Assert.NotNull(x.FinishedUtc));
    }

    [Fact]
    public void AFailedRequest_CanBeAskedAgain_AndCanStillArrive()
    {
        var r = new SongRequests();
        var first = r.Add("Green Day", "Holiday", "Sam", "phone1").Added!;
        r.Finish(first.SongKey, ready: false);
        Assert.Equal(SongRequestState.Failed, Assert.Single(r.Items).State);

        Assert.NotNull(r.Add("Green Day", "Holiday", "Sam", "phone1").Added);
        Assert.Equal(SongRequestState.Open, Assert.Single(r.Items).State);

        r.Finish(first.SongKey, ready: false);
        r.Finish(first.SongKey, ready: true);
        Assert.Equal(SongRequestState.Ready, Assert.Single(r.Items).State);
    }

    [Fact]
    public void Requests_SurviveARestart()
    {
        var added = new SongRequests(_file).Add("Green Day", "Holiday", "Sam", "phone1").Added;
        Assert.Equal(added, Assert.Single(new SongRequests(_file).Items));
    }
}
