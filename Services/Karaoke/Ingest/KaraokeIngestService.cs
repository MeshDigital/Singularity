using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Models;
using Singularity.Services.ImportProviders;
using Singularity.Services.InputParsers;
using Singularity.Services.Lyrics;

namespace Singularity.Services.Karaoke.Ingest;

/// <summary>
/// One-click songs from Spotify links. The link goes through ORBIT's own import, so its Soulseek
/// search, ranking and download do the finding; this service only remembers which tracks were
/// asked for as karaoke, follows their download events, and hands each finished download to the
/// <see cref="IngestQueue"/>, which builds the song folder in <see cref="KaraokeLibrary.IngestFolder"/>.
/// What's still on its way is saved, so a restart mid-download picks up where it was.
/// </summary>
public sealed class KaraokeIngestService : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly ImportOrchestrator _orchestrator;
    private readonly SpotifyImportProvider _spotify;
    private readonly TracklistImportProvider _tracklist;
    private readonly DownloadManager _downloads;

    /// <summary>Single tracks queued this session, by hash: their download context fills in the file path.</summary>
    private readonly Dictionary<string, PlaylistTrack> _singles = new(StringComparer.Ordinal);
    private readonly ILibraryService _library;
    private readonly KaraokeLibrary _songs;
    private readonly YtDlpVideoFinder _youTube;
    private readonly FfmpegIngestMedia _media;
    private readonly Singularity.Configuration.AppConfig _config;

    /// <summary>Songs (by cluster key) queued or made this session, so a second download of one isn't charted twice.</summary>
    private readonly HashSet<string> _made = new(StringComparer.Ordinal);
    /// <summary>Lists from elsewhere: list files on disk, SoundCloud and YouTube playlists.</summary>
    private readonly List<IImportProvider> _otherLists;
    private readonly ILogger<KaraokeIngestService> _logger;
    private readonly IDisposable _subscription;
    private readonly string _statePath;
    private readonly object _lock = new();
    private readonly Dictionary<string, Pending> _pending = new(StringComparer.Ordinal);

    /// <summary>
    /// A track asked for as karaoke whose song isn't built yet, with what Spotify said about it at import.
    /// Kept here because ORBIT's database row can lose those details (re-linking a file that was already
    /// downloaded refills it from the library entry), while the song needs them for its metadata.
    /// </summary>
    internal sealed record Pending(string Artist, string Title, List<Guid> JobIds, TrackDetails? Details = null, string? YouTubeId = null);

    internal sealed record TrackDetails(string? Album, string? SpotifyTrackId, string? Isrc, int? DurationMs, string? CoverUrl, int? Year)
    {
        public static TrackDetails Of(PlaylistTrack t) => new(
            string.IsNullOrWhiteSpace(t.Album) ? null : t.Album,
            string.IsNullOrWhiteSpace(t.SpotifyTrackId) ? null : t.SpotifyTrackId,
            string.IsNullOrWhiteSpace(t.ISRC) ? null : t.ISRC,
            t.CanonicalDuration is > 30_000 and var ms ? ms : null,
            string.IsNullOrWhiteSpace(t.AlbumArtUrl) ? null : t.AlbumArtUrl,
            t.ReleaseDate?.Year);
    }

    public KaraokeIngestService(
        ImportOrchestrator orchestrator,
        SpotifyImportProvider spotify,
        TracklistImportProvider tracklist,
        DownloadManager downloads,
        ILibraryService library,
        IEventBus events,
        KaraokeWorker worker,
        KaraokeLibrary songs,
        Singularity.Configuration.AppConfig config,
        ILoggerFactory loggers,
        string? statePath = null,
        PlaylistFileImportProvider? listFiles = null,
        CsvImportProvider? csvFiles = null,
        SoundCloudImportProvider? soundCloud = null,
        YouTubeImportProvider? youTubeLists = null)
    {
        _otherLists = new IImportProvider?[] { listFiles, csvFiles, soundCloud, youTubeLists }.OfType<IImportProvider>().ToList();
        _songs = songs;
        _config = config;
        _orchestrator = orchestrator;
        _spotify = spotify;
        _tracklist = tracklist;
        _downloads = downloads;
        _library = library;
        _logger = loggers.CreateLogger<KaraokeIngestService>();
        _youTube = new YtDlpVideoFinder(loggers.CreateLogger<YtDlpVideoFinder>());
        _media = new FfmpegIngestMedia(Http);
        var packager = new KaraokePackager(
            worker,
            new LrclibLyricsLookup(new LrclibClient(new HttpClient(), loggers.CreateLogger<LrclibClient>())),
            _media,
            KaraokePackager.DefaultStagingRoot,
            loggers.CreateLogger<KaraokePackager>(),
            new SwitchableVideoFinder(_youTube, () => config.KaraokeDownloadVideos),
            new SwitchableCommunityCharts(
                new Usdb.UsdbCommunityCharts(new Usdb.UsdbClient(Usdb.UsdbCredentials.Load, loggers.CreateLogger<Usdb.UsdbClient>()),
                    loggers.CreateLogger<Usdb.UsdbCommunityCharts>()),
                () => config.KaraokeUseCommunityCharts));
        Queue = new IngestQueue(packager, () => songs.IngestFolder, _logger);
        Queue.Changed += ForgetFinished;
        Queue.PackageReady += _ => songs.NotifySongsAdded();
        IngestFolder = () => songs.IngestFolder;
        _statePath = statePath ?? Path.Combine(Path.GetDirectoryName(KaraokePackager.DefaultStagingRoot)!, "ingest-pending.json");
        _subscription = events.GetEvent<TrackStateChangedEvent>().Subscribe(e => _ = OnTrackStateAsync(e));
        _ = ResumeAsync();
    }

    public IngestQueue Queue { get; }

    /// <summary>Where finished songs go.</summary>
    public Func<string> IngestFolder { get; }

    /// <summary>A Spotify link (song, album, playlist), a YouTube link, or pasted text with at least one "Artist - Title".</summary>
    public bool CanImport(string input) => !string.IsNullOrWhiteSpace(input) && (YouTubeSong.IdOf(input) is not null || _spotify.CanHandle(input.Trim()) || OtherListFor(input) is not null || ParseList(input).Count > 0);

    /// <summary>What the input is, for the page to say before it's added.</summary>
    public string Describe(string input)
    {
        input = input?.Trim() ?? "";
        if (input.Length == 0) return "";
        if (YouTubeSong.IdOf(input) is not null) return "YouTube video";
        if (_spotify.CanHandle(input))
        {
            return SpotifyInputSource.ExtractTrackId(input) is not null ? "Spotify song"
                : input.Contains("/album/") || input.StartsWith("spotify:album:", StringComparison.OrdinalIgnoreCase) ? "Spotify album"
                : "Spotify playlist";
        }
        if (OtherListFor(input) is { } other)
        {
            return other switch
            {
                SoundCloudImportProvider => "SoundCloud link",
                YouTubeImportProvider => "YouTube playlist",
                _ => "List file",
            };
        }
        int n = ParseList(input).Count;
        return n switch { 0 => "", 1 => "1 song", _ => $"{n} songs" };
    }

    /// <summary>Only a single line can be a link or a file path; anything longer is a pasted list.</summary>
    private IImportProvider? OtherListFor(string input)
    {
        input = input.Trim().Trim('"');
        return input.Length == 0 || input.Contains('\n') ? null : _otherLists.FirstOrDefault(p => p.CanHandle(input));
    }

    private static List<SearchQuery> ParseList(string text) =>
        Utils.CommentTracklistParser.Parse(text, out _, out _).Where(q => !string.IsNullOrWhiteSpace(q.Artist) && !string.IsNullOrWhiteSpace(q.Title)).ToList();

    /// <summary>
    /// Adds what was pasted: a Spotify song, album or playlist link, or a list of "Artist - Title" lines.
    /// One song becomes a single library entry; an album, playlist or list becomes a playlist. Returns an
    /// error for the user, or null when the songs are on their way.
    /// </summary>
    public async Task<string?> ImportAsync(string input)
    {
        LastNotice = null;
        try
        {
            return await ImportCoreAsync(input.Trim());
        }
        catch (ImportSourceException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Something to know about the last import that worked, e.g. that Spotify only showed the first 100 songs.</summary>
    public string? LastNotice { get; private set; }

    private async Task<string?> ImportCoreAsync(string input)
    {
        if (YouTubeSong.IdOf(input) is { } youTubeId) return await ImportYouTubeAsync(youTubeId);
        if (_spotify.CanHandle(input))
        {
            if (SpotifyInputSource.ExtractTrackId(input) is not null)
            {
                SearchQuery? song = null;
                await foreach (var batch in _spotify.ImportStreamAsync(input))
                {
                    song ??= batch.Tracks.FirstOrDefault();
                }
                return song is null ? "Spotify didn't return that song." : AddSingle(song, input);
            }
            return await ImportListAsync(_spotify, input);
        }

        if (OtherListFor(input) is { } other) return await ImportListAsync(other, input.Trim('"'));

        var list = ParseList(input);
        if (list.Count == 0) return "Paste a Spotify or YouTube link, or songs as \"Artist - Title\", one per line.";
        if (list.Count == 1) return AddSingle(list[0], "pasted");
        return await ImportListAsync(_tracklist, input);
    }

    /// <summary>A pasted YouTube link: the song's sound and its video both come from that video, without Soulseek.</summary>
    private async Task<string?> ImportYouTubeAsync(string id)
    {
        if (!_youTube.IsAvailable) return "YouTube links need yt-dlp, which isn't installed (see Settings, System).";
        if (Queue.Items.FirstOrDefault(i => i.Key == "youtube:" + id && i.State != IngestState.Failed) is { } listed)
        {
            if (!listed.IsPaused) return "That video is already in the list below.";
            ResumePaused(listed.Key);
            return null;
        }
        if (await _youTube.DescribeAsync(id, CancellationToken.None) is not { } song)
            return "YouTube didn't return that video: it may be private, removed or live.";
        lock (_lock)
        {
            _pending[song.Key] = new Pending(song.Artist, song.Title, new List<Guid>(),
                new TrackDetails(null, null, null, song.DurationMs > 0 ? song.DurationMs : null, null, null), id);
            Save();
        }
        _logger.LogInformation("Karaoke import of a YouTube video ({Id}): {Artist} - {Title}", id, song.Artist, song.Title);
        _ = DownloadYouTubeAsync(song);
        return null;
    }

    /// <summary>More unfinished songs than this wait at the start until someone asks for them.</summary>
    internal const int MostToResume = 10;

    /// <summary>Goes on with the unfinished songs that were paused at the start: one, or all of them.</summary>
    public void ResumePaused(string? key = null)
    {
        foreach (var resumed in Queue.Resume(key))
        {
            Pending? p;
            lock (_lock) p = _pending.GetValueOrDefault(resumed);
            if (p?.YouTubeId is { } id) _ = DownloadYouTubeAsync(new YouTubeSong(id, p.Artist, p.Title, p.Details?.DurationMs ?? 0));
        }
    }

    private static string YouTubeFolder(string id) =>
        Path.Combine(Path.GetDirectoryName(KaraokePackager.DefaultStagingRoot)!, "youtube", id);

    /// <summary>Downloads the video, takes its sound out as the song's audio, and queues both. Runs beside the AI queue.</summary>
    private async Task DownloadYouTubeAsync(YouTubeSong song)
    {
        Queue.Track(song.Key, song.Artist, song.Title, IngestState.Downloading);
        try
        {
            var folder = YouTubeFolder(song.Id);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); // half a download from before a restart
            Directory.CreateDirectory(folder);
            var video = await _youTube.DownloadAsync(song.Id, folder, CancellationToken.None);
            if (video is null)
            {
                Queue.Track(song.Key, song.Artist, song.Title, IngestState.Failed, "YouTube wouldn't give the video. Try again, or paste \"Artist - Title\" instead.");
                return;
            }
            var audio = Path.Combine(folder, "audio.m4a");
            await _media.ExtractAudioAsync(video, audio, CancellationToken.None);
            Queue.Enqueue(song.Key, new IngestSource(audio, song.Artist, song.Title, TrackId: song.Key,
                ExpectedDurationMs: song.DurationMs > 0 ? song.DurationMs : null,
                CoverUrl: $"https://i.ytimg.com/vi/{song.Id}/hqdefault.jpg", VideoPath: video));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Karaoke import: the YouTube download of {Id} failed", song.Id);
            Queue.Track(song.Key, song.Artist, song.Title, IngestState.Failed, "The YouTube download failed: " + ex.Message);
        }
    }

    /// <summary>
    /// One song asked for by artist and title (a guest's request): nothing new when it's being imported already, made
    /// from the download when there is one, and searched for and downloaded otherwise.
    /// </summary>
    public async Task RequestAsync(string artist, string title)
    {
        var key = Singularity.Karaoke.Library.SongClusters.KeyOf(artist, title);
        bool IsIt(string? a, string? t) => Singularity.Karaoke.Library.SongClusters.KeyOf(a ?? "", t ?? "") == key;
        if (Queue.Items.FirstOrDefault(i => i.State is not (IngestState.Ready or IngestState.Failed) && IsIt(i.Artist, i.Title)) is { } listed)
        {
            ResumePaused(listed.Key);
            return;
        }

        // The downloader skips what it has downloaded before, so such a song wouldn't come by itself.
        var downloaded = (await _library.GetAllPlaylistTracksAsync()).FirstOrDefault(t =>
            t.Status == TrackStatus.Downloaded && t.TrackUniqueHash.Length > 0 && !string.IsNullOrEmpty(t.ResolvedFilePath)
            && IsIt(t.Artist, t.Title) && File.Exists(t.ResolvedFilePath));
        if (downloaded is null) AddSingle(new SearchQuery { Artist = artist, Title = title }, "requested");
        else if (!await EnqueueIfNewAsync(downloaded, TrackDetails.Of(downloaded), includeImported: true))
            EnqueueDownloaded(downloaded, TrackDetails.Of(downloaded));
    }

    /// <summary>One song: a library entry of its own (like a download from Search), not a playlist of one.</summary>
    private string? AddSingle(SearchQuery q, string from)
    {
        var hash = !string.IsNullOrEmpty(q.TrackHash) ? q.TrackHash : Utils.TrackHashUtil.Compute(q.Artist!, q.Title!);
        var track = new PlaylistTrack
        {
            Id = Guid.NewGuid(),
            PlaylistId = Guid.Empty,
            Artist = q.Artist ?? "",
            Title = q.Title ?? "",
            Album = q.Album ?? "",
            TrackUniqueHash = hash,
            SpotifyTrackId = q.SpotifyTrackId,
            ISRC = q.ISRC,
            SpotifyAlbumId = q.SpotifyAlbumId,
            SpotifyArtistId = q.SpotifyArtistId,
            AlbumArtUrl = q.AlbumArtUrl,
            CanonicalDuration = q.CanonicalDuration,
            ReleaseDate = q.ReleaseDate,
            Status = TrackStatus.Missing,
            Priority = 0, // asked for now: not held back by the auto-acquire setting
            AddedAt = DateTime.UtcNow,
        };
        lock (_lock)
        {
            _singles[hash] = track;
            _pending[hash] = new Pending(track.Artist, track.Title, new List<Guid> { Guid.Empty }, TrackDetails.Of(track));
            Save();
        }
        Queue.Track(hash, track.Artist, track.Title);
        ResumePaused(hash);
        _downloads.QueueTracks(new List<PlaylistTrack> { track });
        _logger.LogInformation("Karaoke import of one song ({From}): {Artist} - {Title}", from, track.Artist, track.Title);
        return null;
    }

    /// <summary>What the last list import set going: new downloads, and downloaded songs becoming karaoke songs.</summary>
    public (int Downloading, int Making) LastImport { get; private set; }

    private async Task<string?> ImportListAsync(IImportProvider provider, string input)
    {
        var result = await _orchestrator.SilentImportWithResultAsync(provider, input);
        if (result is null) return provider == _spotify ? "Spotify returned no songs for that link." : "No songs found in that list.";
        var link = input.Length > 80 ? input[..80] + "…" : input;

        lock (_lock)
        {
            foreach (var track in result.Queued.Concat(result.AlreadyDownloaded).Where(t => t.TrackUniqueHash.Length > 0))
            {
                if (_pending.TryGetValue(track.TrackUniqueHash, out var known))
                {
                    known.JobIds.AddRange(result.JobIds.Except(known.JobIds));
                    if (known.Details is null) _pending[track.TrackUniqueHash] = known with { Details = TrackDetails.Of(track) };
                }
                else _pending[track.TrackUniqueHash] = new Pending(track.Artist, track.Title, result.JobIds.ToList(), TrackDetails.Of(track));
            }
            Save();
        }
        foreach (var track in result.Queued)
            Queue.Track(track.TrackUniqueHash, track.Artist, track.Title);
        // Downloaded before: made into a song only if the collection doesn't have it yet (a playlist imported again,
        // or re-checked as a watched playlist, must not remake every song).
        int made = 0;
        foreach (var track in result.AlreadyDownloaded)
            if (await EnqueueIfNewAsync(track, DetailsFor(track.TrackUniqueHash), includeImported: true)) made++;
        LastImport = (result.Queued.Count, made);
        LastNotice = result.Notice;
        _logger.LogInformation("Karaoke import of {Link}: {Queued} to download, {Present} already downloaded ({Made} becoming songs, the rest already are)",
            link, result.Queued.Count, result.AlreadyDownloaded.Count, made);
        return null;
    }

    /// <summary>Makes a song from an audio file on disk (no download).</summary>
    /// <summary>
    /// Makes a new chart for a song already in the library: an AI chart (<paramref name="preferAi"/>), or a
    /// community chart when USDB has one. A song Singularity made keeps its track id and details, so the
    /// new chart replaces the old one; a song from the user's own folders gets an extra version.
    /// </summary>
    public void Rechart(Singularity.Karaoke.Library.SongEntry entry, bool preferAi)
    {
        if (entry.AudioPath is null) return;
        Singularity.Contracts.Song.SongPackageMetadata? metadata = null;
        var metadataPath = Path.Combine(entry.Folder, Singularity.Contracts.Song.SongPackage.MetadataFileName);
        try
        {
            if (File.Exists(metadataPath)) metadata = Singularity.Contracts.Song.SongPackage.Deserialize(File.ReadAllText(metadataPath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException)
        {
            _logger.LogDebug(ex, "Karaoke rechart: unreadable metadata in {Folder}", entry.Folder);
        }
        var song = entry.Song;
        var source = new IngestSource(
            entry.AudioPath, metadata?.Artist ?? song.Artist, metadata?.Title ?? song.Title, metadata?.Album,
            TrackId: metadata?.TrackId, Isrc: metadata?.Isrc, ExpectedDurationMs: metadata?.DurationMs,
            CoverUrl: entry.CoverPath,
            // A package's own video has no sound left to sync by; a song from the user's folders still has it.
            VideoPath: metadata is null ? entry.VideoPath : null,
            Year: song.Year, PreferAi: preferAi);
        Queue.Enqueue($"rechart:{entry.TxtPath}", source);
        _logger.LogInformation("Karaoke: new {Kind} chart for {Artist} - {Title}", preferAi ? "AI" : "community", source.Artist, source.Title);
    }

    public void ImportFile(string audioPath, string artist, string title) =>
        Queue.Enqueue("file:" + Path.GetFullPath(audioPath), new IngestSource(audioPath, artist, title));

    private async Task OnTrackStateAsync(TrackStateChangedEvent e)
    {
        Pending? pending;
        lock (_lock)
        {
            if (!_pending.TryGetValue(e.TrackGlobalId, out pending) || !pending.JobIds.Contains(e.ProjectId)) pending = null;
        }
        if (pending is null)
        {
            // Not asked for on the Add songs page: a download from the Import tab, Search, … becomes a
            // karaoke song too (unless switched off), when the collection doesn't have it yet.
            if (e.State == PlaylistTrackState.Completed && _config.KaraokeIngestAllDownloads) await OnOtherDownloadAsync(e);
            return;
        }

        switch (e.State)
        {
            case PlaylistTrackState.Searching or PlaylistTrackState.Queued:
                Queue.Track(e.TrackGlobalId, pending.Artist, pending.Title, IngestState.Searching);
                break;
            case PlaylistTrackState.Downloading or PlaylistTrackState.Converting:
                Queue.Track(e.TrackGlobalId, pending.Artist, pending.Title, IngestState.Downloading);
                break;
            case PlaylistTrackState.WaitingForConnection:
                Queue.Track(e.TrackGlobalId, pending.Artist, pending.Title, IngestState.Waiting, "Waiting for the Soulseek connection.");
                break;
            case PlaylistTrackState.Failed or PlaylistTrackState.Cancelled:
                Queue.Track(e.TrackGlobalId, pending.Artist, pending.Title, IngestState.Failed,
                    e.Error ?? (e.State == PlaylistTrackState.Cancelled ? "The download was cancelled." : "The download failed."));
                break;
            case PlaylistTrackState.Completed:
                try
                {
                    var track = await _library.GetPlaylistTrackByHashAsync(e.ProjectId, e.TrackGlobalId);
                    if (track is null || string.IsNullOrEmpty(track.ResolvedFilePath))
                    {
                        lock (_lock) track = _singles.GetValueOrDefault(e.TrackGlobalId) ?? track;
                    }
                    if (track is not null) EnqueueDownloaded(track, pending.Details);
                    else _logger.LogWarning("Karaoke import: download {Hash} finished but its track isn't in project {Project}", e.TrackGlobalId, e.ProjectId);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Karaoke import: couldn't look up the finished download {Hash}", e.TrackGlobalId);
                }
                break;
        }
    }

    private async Task OnOtherDownloadAsync(TrackStateChangedEvent e)
    {
        try
        {
            if (await _library.GetPlaylistTrackByHashAsync(e.ProjectId, e.TrackGlobalId) is { } track)
                await EnqueueIfNewAsync(track, TrackDetails.Of(track), includeImported: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Karaoke import: couldn't take on the download {Hash}", e.TrackGlobalId);
        }
    }

    /// <summary>
    /// Makes karaoke songs from everything already downloaded (e.g. a playlist imported before this was
    /// switched on), skipping songs the collection has. Returns how many were queued and skipped.
    /// </summary>
    public async Task<(int Queued, int Skipped)> MakeSongsFromDownloadsAsync(CancellationToken ct = default)
    {
        ResumePaused();
        int queued = 0, skipped = 0;
        var tracks = (await _library.GetAllPlaylistTracksAsync())
            .Where(t => t.Status == TrackStatus.Downloaded && !string.IsNullOrEmpty(t.ResolvedFilePath) && File.Exists(t.ResolvedFilePath))
            .GroupBy(t => t.TrackUniqueHash.Length > 0 ? t.TrackUniqueHash : t.ResolvedFilePath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        foreach (var track in tracks)
        {
            ct.ThrowIfCancellationRequested();
            if (await EnqueueIfNewAsync(track, TrackDetails.Of(track), includeImported: true, ct)) queued++;
            else skipped++;
        }
        _logger.LogInformation("Karaoke import from downloads: {Queued} queued, {Skipped} already in the collection", queued, skipped);
        return (queued, skipped);
    }

    /// <summary>Queues the download unless the collection (or this session) already has the song.</summary>
    private async Task<bool> EnqueueIfNewAsync(PlaylistTrack track, TrackDetails? details, bool includeImported, CancellationToken ct = default)
    {
        var key = Singularity.Karaoke.Library.SongClusters.KeyOf(track.Artist, track.Title);
        lock (_lock)
        {
            if (_made.Contains(key)) return false;
        }
        if (await _songs.HasSongAsync(track.Artist, track.Title, includeImported, ct))
        {
            _logger.LogDebug("Karaoke import: {Artist} - {Title} is already in the collection", track.Artist, track.Title);
            return false;
        }
        lock (_lock)
        {
            if (!_made.Add(key)) return false;
            // Remembered until it's made, so a restart picks it up again.
            if (track.TrackUniqueHash.Length > 0 && !_pending.ContainsKey(track.TrackUniqueHash))
            {
                _pending[track.TrackUniqueHash] = new Pending(track.Artist, track.Title, new List<Guid> { track.PlaylistId }, details);
                Save();
            }
        }
        EnqueueDownloaded(track, details);
        return true;
    }

    private TrackDetails? DetailsFor(string hash)
    {
        lock (_lock) return _pending.TryGetValue(hash, out var p) ? p.Details : null;
    }

    private void EnqueueDownloaded(PlaylistTrack track, TrackDetails? details)
    {
        if (string.IsNullOrEmpty(track.ResolvedFilePath) || !File.Exists(track.ResolvedFilePath))
        {
            _logger.LogWarning("Karaoke import: {Artist} - {Title} is downloaded but its file isn't there ({Path})", track.Artist, track.Title, track.ResolvedFilePath);
            Queue.Track(track.TrackUniqueHash, track.Artist, track.Title, IngestState.Failed, "The downloaded file is missing.");
            return;
        }
        _logger.LogInformation("Karaoke import: {Artist} - {Title} downloaded, making the song from {Path}", track.Artist, track.Title, track.ResolvedFilePath);
        Queue.Enqueue(track.TrackUniqueHash, SourceFor(track, details));
    }

    /// <summary>The download as the packager needs it: the file from ORBIT's row, the details as Spotify gave them at import.</summary>
    internal static IngestSource SourceFor(PlaylistTrack t, TrackDetails? details)
    {
        var fromRow = SourceFor(t);
        if (details is null) return fromRow;
        return fromRow with
        {
            Album = details.Album ?? fromRow.Album,
            TrackId = details.SpotifyTrackId is { } id ? "spotify:track:" + id : fromRow.TrackId,
            Isrc = details.Isrc ?? fromRow.Isrc,
            ExpectedDurationMs = details.DurationMs ?? fromRow.ExpectedDurationMs,
            CoverUrl = details.CoverUrl ?? fromRow.CoverUrl,
            Year = details.Year ?? fromRow.Year,
        };
    }

    internal static IngestSource SourceFor(PlaylistTrack t) => new(
        t.ResolvedFilePath,
        t.Artist,
        t.Title,
        string.IsNullOrWhiteSpace(t.Album) ? null : t.Album,
        TrackId: t.SpotifyTrackId is { Length: > 0 } id ? "spotify:track:" + id : null,
        Isrc: string.IsNullOrWhiteSpace(t.ISRC) ? null : t.ISRC,
        // Spotify gives milliseconds; a value under 30 000 was backfilled in seconds by a duration probe.
        ExpectedDurationMs: t.CanonicalDuration is > 30_000 and var ms ? ms : null,
        CoverUrl: t.AlbumArtUrl,
        Year: t.ReleaseDate?.Year);

    /// <summary>
    /// After a restart: songs whose download finished meanwhile are built; the rest are listed as waiting. A long list
    /// (an evening's import of hundreds of songs) is paused instead: it would keep the graphics card busy for hours
    /// from every start.
    /// </summary>
    private async Task ResumeAsync()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, Pending>>(await File.ReadAllTextAsync(_statePath)) ?? new();
            bool paused = saved.Count > MostToResume;
            if (paused)
            {
                Queue.Pause(saved.Keys);
                _logger.LogInformation("Karaoke import: {Count} unfinished songs are paused until asked for", saved.Count);
            }
            lock (_lock)
            {
                foreach (var (hash, p) in saved) _pending.TryAdd(hash, p);
            }
            foreach (var (hash, p) in saved)
            {
                if (p.YouTubeId is { } youTubeId)
                {
                    if (paused) Queue.Track(hash, p.Artist, p.Title);
                    else _ = DownloadYouTubeAsync(new YouTubeSong(youTubeId, p.Artist, p.Title, p.Details?.DurationMs ?? 0));
                    continue;
                }
                PlaylistTrack? done = null;
                foreach (var job in p.JobIds)
                {
                    if (await _library.GetPlaylistTrackByHashAsync(job, hash) is { Status: TrackStatus.Downloaded } t) { done = t; break; }
                }
                if (done is not null) EnqueueDownloaded(done, p.Details);
                else Queue.Track(hash, p.Artist, p.Title);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Karaoke import: couldn't resume the saved import list");
        }
    }

    /// <summary>Made or failed songs leave the saved list (a failure isn't retried at every start).</summary>
    private void ForgetFinished()
    {
        var ready = Queue.Items.Where(i => i.State is IngestState.Ready or IngestState.Failed).Select(i => i.Key).ToList();
        bool any = false;
        var youTube = new List<string>();
        lock (_lock)
        {
            foreach (var key in ready)
            {
                if (!_pending.Remove(key, out var done)) continue;
                any = true;
                if (done.YouTubeId is { } id) youTube.Add(id);
            }
            if (any) Save();
        }
        foreach (var id in youTube)
        {
            try { Directory.Delete(YouTubeFolder(id), recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Karaoke import: couldn't clear the YouTube download {Id}", id);
            }
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            File.WriteAllText(_statePath + ".tmp", JsonSerializer.Serialize(_pending));
            File.Move(_statePath + ".tmp", _statePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Karaoke import: couldn't save the import list");
        }
    }

    public void Dispose() => _subscription.Dispose();
}
