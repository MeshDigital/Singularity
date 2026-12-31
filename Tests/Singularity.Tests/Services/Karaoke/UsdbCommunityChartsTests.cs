using Singularity.Services.Karaoke.Usdb;
using Xunit;

namespace Singularity.Tests.Services.Karaoke;

public class UsdbCommunityChartsTests
{
    [Fact]
    public void AnApostropheIsAlsoSearchedTypographic_ThenTheArtistAlone() =>
        // USDB has "The Weather Girls - It’s Raining Men"; its search doesn't find it with a plain apostrophe.
        Assert.Equal(new[]
        {
            ("The Weather Girls", "It's Raining Men"),
            ("The Weather Girls", "It’s Raining Men"),
            ("The Weather Girls", ""),
        }, UsdbCommunityCharts.SearchQueries("The Weather Girls", "It's Raining Men"));

    [Fact]
    public void FeaturedArtistsAreLeftOut_AndATitleWithoutApostropheHasNoSecondSpelling() =>
        Assert.Equal(new[] { ("Mark Ronson", "Uptown Funk"), ("Mark Ronson", "") },
            UsdbCommunityCharts.SearchQueries("Mark Ronson feat. Bruno Mars", "Uptown Funk"));
}
