using System.Text.Json;
using Singularity.Services;
using Xunit;

namespace Singularity.Tests.Services;

public class UpdateCheckTests
{
    private static string? Newer(string current, params (string Tag, bool Pre, bool Draft)[] releases)
    {
        var list = JsonSerializer.SerializeToElement(releases.Select(r =>
            new { tag_name = r.Tag, prerelease = r.Pre, draft = r.Draft, html_url = "https://example.test/" + r.Tag }));
        return UpdateCheckService.FindNewer(list, current)?.Tag;
    }

    [Theory]
    [InlineData("0.2.5-alpha", "2.0.0-alpha.1")]
    [InlineData("2.0.0-alpha.1", "2.0.0-alpha.2")]
    [InlineData("2.0.0-alpha.9", "2.0.0-alpha.10")]
    [InlineData("2.0.0-alpha", "2.0.0-alpha.1")]
    [InlineData("2.0.0-alpha.10", "2.0.0-beta.1")]
    [InlineData("2.0.0-beta.1", "2.0.0")]
    [InlineData("2.0.0", "2.0.1-alpha.1")]
    public void Versions_AreOrdered(string older, string newer)
    {
        var (a, b) = (ReleaseVersion.Parse(older)!, ReleaseVersion.Parse("v" + newer + "+abc123")!);
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(b.CompareTo(a) > 0);
        Assert.Equal(0, a.CompareTo(ReleaseVersion.Parse(older)));
    }

    [Fact]
    public void AnAlpha_HearsAboutTheNewestRelease_WhateverTheOrder()
    {
        Assert.Equal("v2.0.0-alpha.2", Newer("2.0.0-alpha.1",
            ("v0.2.2-alpha", true, false), ("v2.0.0-alpha.2", true, false), ("v2.0.0-alpha.1", true, false), ("v2.0.0-alpha.3", true, true)));
        Assert.Null(Newer("2.0.0-alpha.2", ("v2.0.0-alpha.2", true, false), ("v0.2.2-alpha", true, false)));
    }

    [Fact]
    public void AFinishedVersion_IsNotOfferedAnAlpha()
    {
        Assert.Null(Newer("2.0.0", ("v2.1.0-alpha.1", true, false)));
        Assert.Equal("v2.1.0", Newer("2.0.0", ("v2.2.0-alpha.1", true, false), ("v2.1.0", false, false)));
    }
}
