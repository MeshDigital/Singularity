using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Singularity.Services.InputParsers;
using Xunit;

namespace Singularity.Tests.Services.Import;

public class SpotifyScraperInputSourceTests
{
    private static SpotifyScraperInputSource CreateScraper(ILogger<SpotifyScraperInputSource>? logger = null)
    {
        var factory = new Mock<IHttpClientFactory>();
        return new SpotifyScraperInputSource(logger ?? NullLogger<SpotifyScraperInputSource>.Instance, factory.Object);
    }

    [Fact]
    public void ExtractTracksFromHtml_Parses2026EmbedStateEntityTrackList_100Tracks()
    {
        var trackList = Enumerable.Range(1, 100).Select(i => new
        {
            uri = $"spotify:track:4cOdK2wGLETKBW3PvgPW{i:00}",
            title = i == 1 ? "Ok Without You 2026" : $"Track {i}",
            subtitle = i == 1 ? "Klaas,\u00A0Bodybangers" : $"Artist {i}, Featured {i}",
            duration = 170888 + i * 1000,
            entityType = "track"
        }).ToArray();

        var nextData = JsonSerializer.Serialize(new
        {
            props = new
            {
                pageProps = new
                {
                    state = new
                    {
                        data = new
                        {
                            entity = new
                            {
                                name = "Club Anthems 2026",
                                trackList
                            }
                        }
                    }
                }
            }
        });

        var html = $"<!doctype html><html><body><script id=\"__NEXT_DATA__\" type=\"application/json\">{nextData}</script></body></html>";
        var scraper = CreateScraper();

        var results = scraper.ExtractTracksFromHtml(html, "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M");

        Assert.Equal(100, results.Count);
        var first = results[0];
        Assert.Equal("Ok Without You 2026", first.Title);
        Assert.Equal("Klaas", first.Artist);
        Assert.Equal("Club Anthems 2026", first.SourceTitle);
        Assert.Equal(171888, first.CanonicalDuration);
        Assert.Equal(171, first.Length);
        Assert.Equal("spotify:track:4cOdK2wGLETKBW3PvgPW01", first.SpotifyUri);
        Assert.Equal("4cOdK2wGLETKBW3PvgPW01", first.SpotifyTrackId);
        Assert.False(string.IsNullOrWhiteSpace(first.TrackHash));
    }

    [Fact]
    public void ExtractTracksFromHtml_StillParsesLegacyInitialStateEntitiesShape()
    {
        var nextData = JsonSerializer.Serialize(new
        {
            props = new
            {
                pageProps = new
                {
                    initialState = new
                    {
                        headerData = new { title = "Legacy Playlist" },
                        entities = new
                        {
                            tracks = new
                            {
                                items = new[]
                                {
                                    new
                                    {
                                        track = new
                                        {
                                            name = "Legacy Track",
                                            artists = new[] { new { name = "Legacy Artist" } },
                                            album = new { name = "Legacy Album" },
                                            id = "1234567890123456789012"
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        });

        var html = $"<html><body><script id=\"__NEXT_DATA__\" type=\"application/json\">{nextData}</script></body></html>";
        var scraper = CreateScraper();

        var results = scraper.ExtractTracksFromHtml(html, "https://open.spotify.com/playlist/legacy");

        Assert.Single(results);
        Assert.Equal("Legacy Track", results[0].Title);
        Assert.Equal("Legacy Artist", results[0].Artist);
        Assert.Equal("Legacy Album", results[0].Album);
        Assert.Equal("Legacy Playlist", results[0].SourceTitle);
    }

    [Fact]
    public void ExtractTracksFromHtml_UnknownShape_ReturnsEmptyAndLogsWarningWithKeys()
    {
        var loggerMock = new Mock<ILogger<SpotifyScraperInputSource>>();
        var scraper = CreateScraper(loggerMock.Object);
        var html = "<html><body><script id=\"__NEXT_DATA__\" type=\"application/json\">{\"props\":{\"pageProps\":{\"brandNewKey\":{}}}}</script></body></html>";

        var results = scraper.ExtractTracksFromHtml(html, "https://open.spotify.com/playlist/unknown");

        Assert.Empty(results);
        loggerMock.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("brandNewKey")),
                It.IsAny<System.Exception?>(),
                It.IsAny<System.Func<It.IsAnyType, System.Exception?, string>>()),
            Times.Once);
    }

    private static string Page(object entity) =>
        "<html><body><script id=\"__NEXT_DATA__\" type=\"application/json\">"
        + JsonSerializer.Serialize(new { props = new { pageProps = new { state = new { data = new { entity } } } } })
        + "</script></body></html>";

    [Fact]
    public void ASongsPage_GivesThatSong()
    {
        var html = Page(new
        {
            type = "track", name = "Mr. Brightside", title = "Mr. Brightside", uri = "spotify:track:003vvx7Niy0yvhvHt4a68B",
            artists = new[] { new { name = "The Killers", uri = "spotify:artist:0C0XlULifJtAgn6ZNCW2eu" } },
            duration = 222973,
            visualIdentity = new { image = new[] { new { url = "https://i.scdn.co/small", maxWidth = 64 }, new { url = "https://i.scdn.co/large", maxWidth = 640 } } }
        });

        var song = Assert.Single(CreateScraper().ExtractTracksFromHtml(html, ""));

        Assert.Equal(("The Killers", "Mr. Brightside", "003vvx7Niy0yvhvHt4a68B"), (song.Artist, song.Title, song.SpotifyTrackId));
        Assert.Equal(222973, song.CanonicalDuration);
        Assert.Equal("https://i.scdn.co/large", song.AlbumArtUrl);
        Assert.Equal(Singularity.Utils.TrackHashUtil.Compute("The Killers", "Mr. Brightside"), song.TrackHash);
    }

    [Theory]
    [InlineData("album", "Hot Fuss", "https://i.scdn.co/cover")]
    [InlineData("playlist", null, null)]
    public void AnAlbumsNameAndCover_BelongToItsSongs_APlaylistsDont(string kind, string? album, string? cover)
    {
        var html = Page(new
        {
            name = "Hot Fuss", uri = $"spotify:{kind}:4piJq7R3gjUOxnYs6lDCTg",
            visualIdentity = new { image = new[] { new { url = "https://i.scdn.co/cover", maxWidth = 640 } } },
            trackList = new[] { new { uri = "spotify:track:003vvx7Niy0yvhvHt4a68B", title = "Mr. Brightside", subtitle = "The Killers", duration = 222973 } }
        });

        var song = Assert.Single(CreateScraper().ExtractTracksFromHtml(html, ""));

        Assert.Equal(album, song.Album);
        Assert.Equal(cover, song.AlbumArtUrl);
    }

    [Theory]
    [InlineData("https://open.spotify.com/track/003vvx7Niy0yvhvHt4a68B?si=abc", "https://open.spotify.com/track/003vvx7Niy0yvhvHt4a68B")]
    [InlineData("https://open.spotify.com/intl-de/album/4piJq7R3gjUOxnYs6lDCTg", "https://open.spotify.com/album/4piJq7R3gjUOxnYs6lDCTg")]
    [InlineData("https://open.spotify.com/embed/playlist/37i9dQZF1DXcBWIGoYBM5M/", "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M")]
    [InlineData("spotify:playlist:37i9dQZF1DXcBWIGoYBM5M", "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M")]
    [InlineData("https://open.spotify.com/artist/0C0XlULifJtAgn6ZNCW2eu", null)]
    public void LinksAreTidied(string link, string? expected) => Assert.Equal(expected, SpotifyScraperInputSource.CanonicalUrl(link));

    /// <summary>Against Spotify itself: set SINGULARITY_SPOTIFY_LIVE=1 (Spotify changes these pages now and then).</summary>
    [Theory]
    [InlineData("https://open.spotify.com/track/003vvx7Niy0yvhvHt4a68B")]
    [InlineData("https://open.spotify.com/album/4piJq7R3gjUOxnYs6lDCTg")]
    [InlineData("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M")]
    public async System.Threading.Tasks.Task Live_PublicPagesAreReadWithoutALogin(string link)
    {
        if (System.Environment.GetEnvironmentVariable("SINGULARITY_SPOTIFY_LIVE") != "1") return;
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient());

        var songs = await new SpotifyScraperInputSource(NullLogger<SpotifyScraperInputSource>.Instance, factory.Object).ParseAsync(link);

        Assert.NotEmpty(songs);
        Assert.All(songs, s => Assert.False(string.IsNullOrWhiteSpace(s.Artist) || s.Artist == "Unknown" || string.IsNullOrWhiteSpace(s.Title) || s.SpotifyTrackId is null));
        System.Console.WriteLine($"{link}: {songs.Count} songs from \"{songs[0].SourceTitle}\", first {songs[0].Artist} - {songs[0].Title}, album {songs[0].Album ?? "-"}, cover {songs[0].AlbumArtUrl ?? "-"}");
    }
}
