using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Singularity.Configuration;
using Singularity.Karaoke.Library;
using Singularity.Karaoke.Party;
using Singularity.Services.Karaoke.Ingest;

namespace Singularity.Services.Karaoke.Party;

/// <summary>
/// Songs guests ask for from their phones: hands each new one to the ordinary song import (Soulseek, then a community
/// or AI chart) and follows it there until it's ready or failed.
/// </summary>
public sealed class SongRequestService
{
    private readonly SongRequests _requests;
    private readonly Func<string, string, Task> _import;
    private readonly Func<string, string, Task<bool>> _hasSong;
    private readonly Func<IReadOnlyList<IngestItem>> _imports;
    private readonly Func<bool> _isHeld;
    private readonly Func<bool> _isOn;
    private readonly SemaphoreSlim _adding = new(1, 1);

    public SongRequestService(SongRequests requests, KaraokeIngestService ingest, KaraokeLibrary library, AppConfig config)
        : this(requests, ingest.RequestAsync, (artist, title) => library.HasSongAsync(artist, title, includeImported: true),
            () => ingest.Queue.Items, () => ingest.Queue.IsHeld, () => config.KaraokePhoneRequests && !RuntimeOptions.Offline)
    {
        ingest.Queue.Changed += Follow;
    }

    internal SongRequestService(SongRequests requests, Func<string, string, Task> import, Func<string, string, Task<bool>> hasSong,
        Func<IReadOnlyList<IngestItem>> imports, Func<bool> isHeld, Func<bool> isOn)
    {
        _requests = requests;
        _import = import;
        _hasSong = hasSong;
        _imports = imports;
        _isHeld = isHeld;
        _isOn = isOn;
    }

    /// <summary>Guests may ask for songs (Settings), and Singularity can download them.</summary>
    public bool IsOn => _isOn();

    public IReadOnlyList<SongRequest> Items => _requests.Items;

    public event Action? Changed
    {
        add => _requests.Changed += value;
        remove => _requests.Changed -= value;
    }

    /// <summary>Asks for a song: starts its import unless it's under way already. Returns what to tell the guest.</summary>
    public async Task<(bool Ok, string Message)> RequestAsync(string? artist, string? title, string? singer, string device)
    {
        if (!IsOn) return (false, "Song requests are off right now.");
        artist = SongRequests.CleanText(artist);
        title = SongRequests.CleanText(title);
        await _adding.WaitAsync();
        try
        {
            if (_requests.Refusal(artist, title, singer ?? "", device) is { } refused) return (false, refused);
            if (await _hasSong(artist, title)) return (false, $"{title} is already here: search for it above.");
            // Before the request is listed, so an earlier failed try of the same song isn't taken for this one's result.
            await _import(artist, title);
            var (added, late) = _requests.Add(artist, title, singer ?? "", device);
            if (added is null) return (false, late!);
        }
        finally
        {
            _adding.Release();
        }
        Follow();
        return (true, $"Looking for {title}. You'll see it here when it's ready.");
    }

    /// <summary>Marks requests whose import finished. Runs on every step of every import, so it stops early when nothing is open.</summary>
    internal void Follow()
    {
        var waiting = _requests.Items.Where(r => r.State != SongRequestState.Ready).Select(r => r.SongKey).ToHashSet();
        if (waiting.Count == 0) return;
        foreach (var song in _imports().GroupBy(i => SongClusters.KeyOf(i.Artist, i.Title)).Where(g => waiting.Contains(g.Key)))
        {
            if (song.Any(i => i.State == IngestState.Ready)) _requests.Finish(song.Key, ready: true);
            else if (song.All(i => i.State == IngestState.Failed)) _requests.Finish(song.Key, ready: false);
        }
    }

    /// <summary>Where a request is, for the guest: "Downloading it", "Making the karaoke version".</summary>
    public string StatusText(SongRequest request)
    {
        if (request.State == SongRequestState.Failed) return "Couldn't get this one";
        if (request.State == SongRequestState.Ready) return "Almost ready";
        var import = _imports().LastOrDefault(i => i.State != IngestState.Failed && SongClusters.KeyOf(i.Artist, i.Title) == request.SongKey);
        return import?.State switch
        {
            IngestState.Downloading => "Downloading it",
            IngestState.InQueue or IngestState.Building when _isHeld() => "Waiting until nobody is singing",
            IngestState.InQueue => "Downloaded, waiting its turn",
            IngestState.Building => "Making the karaoke version",
            IngestState.Ready => "Almost ready",
            _ => "Looking for it",
        };
    }
}
