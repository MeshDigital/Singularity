using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Configuration;
using Singularity.Models;

namespace Singularity.Services.ImportProviders;

/// <summary>
/// Imports public and unlisted YouTube and YouTube Music playlists as a list of songs, without an
/// account or API key. The songs are then looked for like any other list.
/// </summary>
public sealed partial class YouTubeImportProvider : IStreamingImportProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<YouTubeImportProvider> _logger;

    public string Name => "YouTube";
    public string IconGlyph => "play";

    public YouTubeImportProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<YouTubeImportProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    [GeneratedRegex(@"(?:^|[\?&])list=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PlaylistIdQueryRegex();

    [GeneratedRegex(@"\s*[\(\[]\s*(official\s*(music\s*)?(video|audio|lyric\s*video|visualizer)|lyric\s*video|lyrics?|audio|visualizer|hd|4k|hq|mv|m/v|explicit|clean|remastered(\s+\d{4})?)\s*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NoiseSuffixRegex();

    [GeneratedRegex(@"\s*-\s*Topic$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TopicChannelRegex();

    [GeneratedRegex(@"\s*(VEVO|Official)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ChannelNoiseRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var trimmed = input.Trim();
        if (trimmed.Equals("youtube:liked", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return false;

        var host = uri.Host;
        var isYouTubeHost =
            host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("www.youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("m.youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase);

        if (!isYouTubeHost)
            return false;

        return !string.IsNullOrEmpty(ExtractPlaylistId(trimmed));
    }

    public static string? ExtractPlaylistId(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var trimmed = input.Trim();
        if (trimmed.Equals("youtube:liked", StringComparison.OrdinalIgnoreCase))
            return "LL";

        var match = PlaylistIdQueryRegex().Match(trimmed);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// Cleans a YouTube video title into (Artist, Title) suitable for Soulseek search and library matching.
    /// Strips "(Official Video)", "[Official Audio]", etc., and falls back to the channel name when no
    /// "Artist - Title" separator is present.
    /// </summary>
    public static (string Artist, string Title) NormalizeVideoTitle(string rawTitle, string? channelName)
    {
        var cleaned = NoiseSuffixRegex().Replace(rawTitle ?? string.Empty, string.Empty).Trim();
        cleaned = MultiSpaceRegex().Replace(cleaned, " ");

        // Try common "Artist - Title" separators (hyphen, en-dash, em-dash, pipe)
        string[] separators = { " - ", " – ", " — ", " | " };
        foreach (var sep in separators)
        {
            var idx = cleaned.IndexOf(sep, StringComparison.Ordinal);
            if (idx > 0 && idx + sep.Length < cleaned.Length)
            {
                var artist = cleaned[..idx].Trim();
                var title = cleaned[(idx + sep.Length)..].Trim();
                if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title))
                    return (artist, title);
            }
        }

        // Fallback: use channel name (stripping " - Topic", "VEVO", "Official") as Artist
        var fallbackArtist = TopicChannelRegex().Replace(channelName ?? string.Empty, string.Empty).Trim();
        fallbackArtist = ChannelNoiseRegex().Replace(fallbackArtist, string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(fallbackArtist))
            fallbackArtist = "Unknown Artist";

        return (fallbackArtist, string.IsNullOrWhiteSpace(cleaned) ? "Unknown Track" : cleaned);
    }

    public async Task<ImportResult> ImportAsync(string input)
    {
        var tracks = new List<SearchQuery>();
        var title = string.Empty;
        string? sourceUrl = null;
        try
        {
            await foreach (var batch in ImportStreamAsync(input))
            {
                if (string.IsNullOrEmpty(title) && !string.IsNullOrWhiteSpace(batch.SourceTitle))
                    title = batch.SourceTitle;
                sourceUrl ??= batch.SourceUrl;
                tracks.AddRange(batch.Tracks);
            }

            if (tracks.Count == 0)
                return new ImportResult { Success = false, ErrorMessage = "No playable videos found in this YouTube playlist." };

            return new ImportResult
            {
                Success = true,
                SourceTitle = string.IsNullOrWhiteSpace(title) ? "YouTube Playlist" : title,
                SourceType = Name,
                SourceUrl = sourceUrl ?? input.Trim(),
                Tracks = tracks,
            };
        }
        catch (ImportSourceException ex)
        {
            return new ImportResult { Success = false, ErrorMessage = ex.Message };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "YouTube import failed for {Input}", input);
            return new ImportResult { Success = false, ErrorMessage = $"YouTube import failed: {ex.Message}" };
        }
    }

    public async IAsyncEnumerable<ImportBatchResult> ImportStreamAsync(string input)
    {
        var playlistId = ExtractPlaylistId(input);
        if (string.IsNullOrWhiteSpace(playlistId))
            throw new ImportSourceException("That doesn't look like a YouTube playlist URL (expected ?list=...).");

        var canonicalUrl = playlistId.Equals("LL", StringComparison.OrdinalIgnoreCase)
            ? "youtube:liked"
            : $"https://www.youtube.com/playlist?list={playlistId}";

        if (playlistId.Equals("LL", StringComparison.OrdinalIgnoreCase))
            throw new ImportSourceException("Your Liked videos are private. Put the songs in a public or unlisted playlist and paste that link.");

        // Zero-config public playlist path via ytInitialData
        var publicBatch = await FetchPublicPlaylistHtmlAsync(playlistId, canonicalUrl).ConfigureAwait(false);
        yield return publicBatch;
    }

    private async Task<ImportBatchResult> FetchPublicPlaylistHtmlAsync(string playlistId, string canonicalUrl)
    {
        var client = _httpClientFactory.CreateClient("YouTubeImport");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(playlistId)}");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Singularity/1.0)");

        using var resp = await client.SendAsync(req).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new ImportSourceException($"Could not load YouTube playlist (HTTP {(int)resp.StatusCode}). Make sure the playlist is Public or Unlisted.");

        var html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        var json = ExtractYtInitialDataJson(html);
        if (string.IsNullOrWhiteSpace(json))
            throw new ImportSourceException("Could not read playlist data from YouTube. Make sure the playlist is Public or Unlisted, or set a YouTube API key in config.");

        return ParseYtInitialData(json, playlistId, canonicalUrl);
    }

    internal static string? ExtractYtInitialDataJson(string html)
    {
        const string marker = "var ytInitialData = ";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            const string altMarker = "ytInitialData = ";
            start = html.IndexOf(altMarker, StringComparison.Ordinal);
            if (start < 0) return null;
            start += altMarker.Length;
        }
        else
        {
            start += marker.Length;
        }

        // Balance braces to find the end of the JSON object
        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < html.Length; i++)
        {
            var c = html[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') { inString = true; continue; }
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                    return html[start..(i + 1)];
            }
        }
        return null;
    }

    internal static ImportBatchResult ParseYtInitialData(string json, string playlistId, string canonicalUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var playlistTitle = TryFindMetadataTitle(root) ?? $"YouTube Playlist ({playlistId})";
        var tracks = new List<SearchQuery>();
        CollectPlaylistVideos(root, playlistTitle, tracks);

        if (tracks.Count == 0)
            throw new ImportSourceException("No playable videos found in this YouTube playlist (it may be private or empty).");

        return new ImportBatchResult
        {
            Tracks = tracks,
            SourceTitle = playlistTitle,
            SourceType = "YouTube",
            SourceUrl = canonicalUrl,
            TotalEstimated = tracks.Count,
            Notice = tracks.Count >= 100
                ? "Public YouTube pages return the first 100 videos; configure a YouTube API key for longer playlists."
                : null,
        };
    }

    private static string? TryFindMetadataTitle(JsonElement root)
    {
        if (root.TryGetProperty("metadata", out var meta)
            && meta.TryGetProperty("playlistMetadataRenderer", out var pmr)
            && pmr.TryGetProperty("title", out var t))
        {
            return t.GetString();
        }
        return null;
    }

    private static void CollectPlaylistVideos(JsonElement node, string playlistTitle, List<SearchQuery> tracks)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("playlistVideoRenderer", out var renderer) && renderer.ValueKind == JsonValueKind.Object)
            {
                var rawTitle = ReadTextRuns(renderer, "title");
                if (!string.IsNullOrWhiteSpace(rawTitle)
                    && !rawTitle.Equals("[Deleted video]", StringComparison.OrdinalIgnoreCase)
                    && !rawTitle.Equals("[Private video]", StringComparison.OrdinalIgnoreCase))
                {
                    var channel = ReadTextRuns(renderer, "shortBylineText");
                    int? durationSeconds = null;
                    if (renderer.TryGetProperty("lengthSeconds", out var lenEl)
                        && int.TryParse(lenEl.GetString(), out var secs) && secs > 0)
                    {
                        durationSeconds = secs;
                    }

                    var (artist, title) = NormalizeVideoTitle(rawTitle, channel);
                    tracks.Add(new SearchQuery
                    {
                        Artist = artist,
                        Title = title,
                        Album = playlistTitle,
                        Length = durationSeconds,
                    });
                }
                return;
            }

            foreach (var prop in node.EnumerateObject())
                CollectPlaylistVideos(prop.Value, playlistTitle, tracks);
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in node.EnumerateArray())
                CollectPlaylistVideos(elem, playlistTitle, tracks);
        }
    }

    private static string? ReadTextRuns(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var prop)) return null;
        if (prop.TryGetProperty("simpleText", out var simple)) return simple.GetString();
        if (prop.TryGetProperty("runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
        {
            return string.Concat(runs.EnumerateArray()
                .Where(r => r.TryGetProperty("text", out _))
                .Select(r => r.GetProperty("text").GetString()));
        }
        return null;
    }
}
