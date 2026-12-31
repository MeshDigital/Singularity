using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Models;
using Singularity.Services.InputParsers;

namespace Singularity.Services.ImportProviders;

/// <summary>
/// Import provider for Spotify songs, albums and playlists. Needs no login: without one the songs come from
/// Spotify's public web pages. A connected account is asked first, because it also sees private playlists and
/// more than 100 songs; when it refuses, the public page is tried too.
/// </summary>
public class SpotifyImportProvider : IStreamingImportProvider
{
    /// <summary>A public playlist page lists no more songs than this.</summary>
    internal const int PublicPageLimit = 100;

    private readonly ILogger<SpotifyImportProvider> _logger;

    public string Name => "Spotify";
    public string IconGlyph => "🎵";

    public SpotifyImportProvider(
        ILogger<SpotifyImportProvider> logger,
        SpotifyInputSource spotifyInputSource,
        SpotifyScraperInputSource spotifyScraperInputSource,
        Configuration.AppConfig config)
    {
        _logger = logger;
        IsApiConfigured = () => spotifyInputSource.IsConfigured;
        ApiParseStream = spotifyInputSource.ParseStreamAsync;
        ScrapeAsync = spotifyScraperInputSource.ParseAsync;
    }

    // Seams over the two sources (neither can be mocked), for tests.
    internal Func<bool> IsApiConfigured { get; set; }
    internal Func<string, IAsyncEnumerable<List<SearchQuery>>> ApiParseStream { get; set; }
    internal Func<string, Task<List<SearchQuery>>> ScrapeAsync { get; set; }

    public bool CanHandle(string input)
    {
        return !string.IsNullOrWhiteSpace(input) &&
               (input.Contains("spotify.com") || input.StartsWith("spotify:"));
    }

    public async Task<ImportResult> ImportAsync(string playlistUrl)
    {
        try
        {
            var tracks = new List<SearchQuery>();
            await foreach (var batch in ImportStreamAsync(playlistUrl)) tracks.AddRange(batch.Tracks);
            if (tracks.Count == 0)
                return new ImportResult { Success = false, ErrorMessage = "No tracks found in the Spotify playlist" };

            return new ImportResult
            {
                Success = true,
                SourceTitle = tracks[0].SourceTitle ?? "Spotify Playlist",
                Tracks = tracks
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to import from Spotify: {Url}", playlistUrl);
            return new ImportResult { Success = false, ErrorMessage = $"Spotify import failed: {ex.Message}" };
        }
    }

    /// <exception cref="ImportSourceException">The link couldn't be read; the message says why.</exception>
    public async IAsyncEnumerable<ImportBatchResult> ImportStreamAsync(string input)
    {
        bool onlyInAccount = input.Equals("liked", StringComparison.OrdinalIgnoreCase) || input.Contains("liked-songs", StringComparison.OrdinalIgnoreCase);
        if (IsApiConfigured())
        {
            bool any = false, refused = false;
            await using var batches = ApiParseStream(input).GetAsyncEnumerator();
            while (true)
            {
                List<SearchQuery> batch;
                try
                {
                    if (!await batches.MoveNextAsync()) break;
                    batch = batches.Current;
                }
                // Only before the first batch: changing source halfway would list songs twice.
                catch (Exception ex) when (!any && !onlyInAccount)
                {
                    _logger.LogWarning(ex, "Spotify's API refused {Url}; reading the public page instead", input);
                    refused = true;
                    break;
                }

                any = true;
                yield return new ImportBatchResult
                {
                    Tracks = batch,
                    SourceTitle = batch.FirstOrDefault()?.SourceTitle ?? "Spotify Playlist",
                    TotalEstimated = batch.FirstOrDefault()?.TotalTracks ?? 0
                };
            }
            if (!refused) yield break;
        }
        else if (onlyInAccount)
        {
            throw new ImportSourceException("Liked Songs are private to your Spotify account. Put them in a public playlist and paste its link.");
        }

        var tracks = await ReadPublicPageAsync(input);
        yield return new ImportBatchResult
        {
            Tracks = tracks,
            SourceTitle = tracks[0].SourceTitle ?? "Spotify Playlist",
            TotalEstimated = tracks.Count,
            Notice = tracks.Count >= PublicPageLimit && input.Contains("playlist", StringComparison.OrdinalIgnoreCase)
                ? $"Spotify's public page lists only a playlist's first {PublicPageLimit} songs. For a longer one, split it into playlists of up to {PublicPageLimit}."
                : null
        };
    }

    private async Task<List<SearchQuery>> ReadPublicPageAsync(string input)
    {
        try
        {
            var tracks = await ScrapeAsync(input);
            if (tracks.Count > 0) return tracks;
        }
        catch (System.Net.Http.HttpRequestException ex)
        {
            throw new ImportSourceException("Couldn't reach Spotify. Check the internet connection and try again.", ex);
        }
        catch (Exception ex)
        {
            throw new ImportSourceException(Unreadable, ex);
        }
        throw new ImportSourceException(Unreadable);
    }

    private const string Unreadable =
        "Couldn't read that Spotify link. A playlist must be public, and not one Spotify made just for you (Daily Mix, Discover Weekly). "
        + "You can also paste the songs as \"Artist - Title\".";
}
