using System;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Singularity.Services.Karaoke.Ingest;

/// <summary>A song named by a pasted YouTube link, with the artist and title worked out from the video's details.</summary>
public sealed record YouTubeSong(string Id, string Artist, string Title, int DurationMs)
{
    private static readonly Regex Link = new(
        @"^(?:https?://)?(?:(?:www\.|m\.|music\.)?youtube\.com/(?:watch\?(?:[^\s#]*&)?v=|shorts/|embed/|live/)|youtu\.be/)([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])\S*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>"(Official Video)", "[4K Remaster]", "(Lyrics)": about the video, not the song. "(Remix)" and "(Live)" stay.</summary>
    private static readonly Regex VideoWords = new(
        @"\s*[\(\[][^\(\)\[\]]*\b(?:official|video|videoclip|clip|audio|lyrics?|visuali[sz]er|hd|hq|4k|remaster(?:ed)?)\b[^\(\)\[\]]*[\)\]]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Separator = new(@"\s+[-\u2013\u2014]\s+", RegexOptions.Compiled);

    public string Key => "youtube:" + Id;

    public static string LinkOf(string id) => $"https://www.youtube.com/watch?v={id}";

    /// <summary>The video id when the text is one YouTube link and nothing else; null otherwise.</summary>
    public static string? IdOf(string? text) =>
        text is not null && Link.Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Reads yt-dlp's details; null for a live stream, or when they can't be read.</summary>
    internal static YouTubeSong? Parse(string id, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? Text(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
            if (doc.RootElement.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True) return null;
            if (Text("title") is not { } title) return null;
            int duration = doc.RootElement.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? (int)(d.GetDouble() * 1000) : 0;
            var (artist, song) = NameOf(title, Text("artist"), Text("track"), Text("channel"));
            return new YouTubeSong(id, artist, song, duration);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>YouTube Music's own artist and track when it has them, else "Artist - Title" from the video's title, else the channel.</summary>
    internal static (string Artist, string Title) NameOf(string title, string? artist, string? track, string? channel)
    {
        // Several artists come as one list with commas; the first is the one lyrics and charts are filed under.
        if (artist is not null && track is not null) return (artist.Split(", ")[0], track);
        var clean = VideoWords.Replace(title, "").Trim();
        if (clean.Length == 0) clean = title;
        var parts = Separator.Split(clean, 2);
        if (parts.Length == 2 && parts.All(p => p.Trim().Length > 0)) return (parts[0].Trim(), parts[1].Trim());
        var from = channel ?? "Unknown artist";
        if (from.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) from = from[..^8];
        return (from, clean);
    }
}
