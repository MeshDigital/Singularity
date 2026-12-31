using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Library;
using Singularity.Karaoke.Party;
using Singularity.Services.Karaoke.Ingest;
using Singularity.Services.Karaoke.Party;
using Singularity.ViewModels.Karaoke;
using Xunit;

namespace Singularity.Tests.Services;

public class SongRequestServiceTests
{
    private readonly SongRequests _requests = new();
    private readonly List<string> _imported = new();
    private readonly List<IngestItem> _imports = new();
    private bool _here;
    private bool _held;
    private bool _on = true;

    private SongRequestService Service() => new(_requests,
        (artist, title) => { _imported.Add($"{artist} - {title}"); return Task.CompletedTask; },
        (_, _) => Task.FromResult(_here), () => _imports, () => _held, () => _on);

    private void Import(IngestState state)
    {
        _imports.Clear();
        _imports.Add(new IngestItem("hash", "Green Day", "Holiday", state));
    }

    [Fact]
    public async Task ARequest_StartsAnImport()
    {
        var (ok, _) = await Service().RequestAsync(" Green Day ", "Holiday", "Sam", "phone1");
        Assert.True(ok);
        Assert.Equal("Green Day - Holiday", Assert.Single(_imported));
    }

    [Fact]
    public async Task NothingIsImported_WhenRefusedOffOrAlreadyHere()
    {
        var service = Service();
        Assert.False((await service.RequestAsync("Green Day", "Holiday", "", "phone1")).Ok);
        _here = true;
        Assert.Contains("already here", (await service.RequestAsync("Green Day", "Holiday", "Sam", "phone1")).Message);
        _here = false;
        _on = false;
        Assert.False((await service.RequestAsync("Green Day", "Holiday", "Sam", "phone1")).Ok);
        Assert.Empty(_imported);
        Assert.Empty(_requests.Items);
    }

    [Fact]
    public async Task ARequest_FollowsItsImport()
    {
        var service = Service();
        await service.RequestAsync("Green Day", "Holiday", "Sam", "phone1");
        string Text() => service.StatusText(Assert.Single(service.Items));
        Assert.Equal("Looking for it", Text());

        Import(IngestState.Downloading);
        Assert.Equal("Downloading it", Text());
        Import(IngestState.Building);
        Assert.Equal("Making the karaoke version", Text());
        _held = true;
        Assert.Equal("Waiting until nobody is singing", Text());

        Import(IngestState.Failed);
        service.Follow();
        Assert.Equal(SongRequestState.Failed, Assert.Single(service.Items).State);
        Import(IngestState.Ready);
        service.Follow();
        Assert.Equal(SongRequestState.Ready, Assert.Single(service.Items).State);
    }

    [Fact]
    public async Task ThePhone_SeesItsRequestReady_OnceTheSongIsListed()
    {
        var service = Service();
        await service.RequestAsync("Green Day", "Holiday", "Sam", "phone1");
        var songs = new List<SongCardViewModel>();
        using var server = new PhoneRemoteServer(new PartyQueue(), () => songs, NullLogger<PhoneRemoteServer>.Instance, requests: service);
        JsonElement View(string device) => JsonSerializer.SerializeToElement(server.RequestsView(device)).GetProperty("items")[0];

        Import(IngestState.Ready);
        service.Follow();
        Assert.Equal("open", View("phone1").GetProperty("state").GetString()); // made, but not in the phones' song list yet
        Assert.Single(server.JustArrived(TimeSpan.FromMinutes(1)));

        var song = UltraStarSerializer.Read("#TITLE:Holiday\n#ARTIST:Green Day\n#MP3:a.mp3\n#BPM:300\n#GAP:0\n: 0 4 0 Hey\nE\n");
        var entry = new SongEntry(Path.Combine(Path.GetTempPath(), "Green Day - Holiday", "song.txt"), song, "a.mp3", null, null, null, Array.Empty<string>());
        songs.Add(new SongCardViewModel(SongClusters.Build(new[] { entry }, _ => null, twoPlayers: false)[0], _ => false, _ => false));

        var mine = View("phone1");
        Assert.Equal("ready", mine.GetProperty("state").GetString());
        Assert.True(mine.GetProperty("mine").GetBoolean());
        Assert.Equal(PhoneRemoteServer.IdOf(entry.Folder), mine.GetProperty("song").GetString());
        Assert.False(View("phone2").GetProperty("mine").GetBoolean());
        Assert.False(View("").GetProperty("mine").GetBoolean());
    }
}
