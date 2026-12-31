using System;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Singularity.Karaoke.Party;
using Singularity.Services.Karaoke.Party;
using Singularity.ViewModels.Karaoke;
using Xunit;

namespace Singularity.Tests.Services;

public class PhoneRemoteServerTests
{
    [Theory]
    [InlineData("192.168.1.23", true)]
    [InlineData("10.0.0.7", true)]
    [InlineData("172.20.4.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("169.254.10.10", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::1", true)]
    [InlineData("::ffff:192.168.0.9", true)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("fe80::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("2001:db8::1", false)]
    public void OnlyTheLocalNetwork_IsAnswered(string address, bool local) =>
        Assert.Equal(local, PhoneRemoteServer.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public void Starting_LoadsTheSongs_WithoutTheSingPage()
    {
        int loads = 0;
        using var server = new PhoneRemoteServer(new PartyQueue(), () => Array.Empty<SongCardViewModel>(),
            NullLogger<PhoneRemoteServer>.Instance, () => loads++);
        Assert.Equal(0, loads);

        server.Start(localOnly: true);

        Assert.Equal(1, loads);
    }

    [Fact]
    public void ASongsId_IsStableAndShort()
    {
        var id = PhoneRemoteServer.IdOf(@"D:\KARAOKE\Singularity\The Killers - Mr. Brightside");
        Assert.Equal(12, id.Length);
        Assert.Equal(id, PhoneRemoteServer.IdOf(@"d:\karaoke\singularity\the killers - mr. brightside"));
        Assert.NotEqual(id, PhoneRemoteServer.IdOf(@"D:\KARAOKE\Singularity\Green Day - Holiday"));
    }
}
