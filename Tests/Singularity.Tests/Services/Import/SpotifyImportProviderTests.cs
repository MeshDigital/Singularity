using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Singularity.Configuration;
using Singularity.Models;
using Singularity.Services;
using Singularity.Services.ImportProviders;
using Singularity.Services.InputParsers;
using Xunit;

namespace Singularity.Tests.Services.Import;

/// <summary>Spotify links work without a login, and still work when a connected account is refused.</summary>
public class SpotifyImportProviderTests
{
    private const string Playlist = "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M";

    private static SpotifyImportProvider Provider(Func<string, Task<List<SearchQuery>>> page, Func<string, IAsyncEnumerable<List<SearchQuery>>>? api = null)
    {
        var config = new AppConfig();
        var auth = new SpotifyAuthService(NullLogger<SpotifyAuthService>.Instance, config, Mock.Of<ISecureTokenStorage>());
        var provider = new SpotifyImportProvider(NullLogger<SpotifyImportProvider>.Instance,
            new SpotifyInputSource(NullLogger<SpotifyInputSource>.Instance, config, auth),
            new SpotifyScraperInputSource(NullLogger<SpotifyScraperInputSource>.Instance, Mock.Of<IHttpClientFactory>()), config)
        { ScrapeAsync = page };
        Assert.False(provider.IsApiConfigured()); // a fresh install has no account
        if (api is not null)
        {
            provider.IsApiConfigured = () => true;
            provider.ApiParseStream = api;
        }
        return provider;
    }

    private static List<SearchQuery> Songs(int n) =>
        Enumerable.Range(1, n).Select(i => new SearchQuery { Artist = "Artist", Title = $"Song {i}", SourceTitle = "Party" }).ToList();

    private static async IAsyncEnumerable<List<SearchQuery>> Api(int batches, bool fails)
    {
        for (int i = 0; i < batches; i++) { await Task.Yield(); yield return Songs(1); }
        if (fails) throw new InvalidOperationException("the user may not be registered");
    }

    private static async Task<List<ImportBatchResult>> Drain(SpotifyImportProvider p, string link = Playlist)
    {
        var all = new List<ImportBatchResult>();
        await foreach (var b in p.ImportStreamAsync(link)) all.Add(b);
        return all;
    }

    [Fact]
    public async Task WithoutALogin_ThePublicPageIsRead()
    {
        var batch = Assert.Single(await Drain(Provider(_ => Task.FromResult(Songs(3)))));
        Assert.Equal((3, "Party", null), (batch.Tracks.Count, batch.SourceTitle, batch.Notice));
    }

    [Theory]
    [InlineData(Playlist, true)]
    [InlineData("https://open.spotify.com/album/4piJq7R3gjUOxnYs6lDCTg", false)]
    public async Task AFullPlaylistPage_SaysThatTheRestIsMissing(string link, bool notice) =>
        Assert.Equal(notice, Assert.Single(await Drain(Provider(_ => Task.FromResult(Songs(100))), link)).Notice is not null);

    [Fact]
    public async Task ARefusedAccount_FallsBackToThePublicPage() =>
        Assert.Equal(2, Assert.Single(await Drain(Provider(_ => Task.FromResult(Songs(2)), _ => Api(0, fails: true)))).Tracks.Count);

    [Fact]
    public async Task AFailureHalfway_IsNotReadASecondTimeFromThePage() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drain(Provider(_ => throw new Xunit.Sdk.XunitException("page read"), _ => Api(1, fails: true))));

    [Fact]
    public async Task AnUnreadableLink_SaysWhy_AndNeverAsksForALogin()
    {
        var empty = await Assert.ThrowsAsync<ImportSourceException>(() => Drain(Provider(_ => Task.FromResult(new List<SearchQuery>()))));
        Assert.Contains("must be public", empty.Message);
        var offline = await Assert.ThrowsAsync<ImportSourceException>(() => Drain(Provider(_ => throw new HttpRequestException("no network"))));
        Assert.Contains("internet connection", offline.Message);
        Assert.DoesNotContain("log", empty.Message + offline.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Forbidden, true)]
    [InlineData(System.Net.HttpStatusCode.InternalServerError, false)]
    public void OnlyA403_MeansTheAccountIsRefused(System.Net.HttpStatusCode status, bool refused)
    {
        var response = new Mock<SpotifyAPI.Web.Http.IResponse>();
        response.SetupGet(r => r.StatusCode).Returns(status);
        response.SetupGet(r => r.Body).Returns("{}");
        Assert.Equal(refused, SpotifyAuthService.IsAccountRefused(new SpotifyAPI.Web.APIException(response.Object)));
    }
}
