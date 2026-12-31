using Singularity.Services.Inference;
using Singularity.Services.Karaoke.Ingest;
using Xunit;

namespace Singularity.Tests.Services.Karaoke;

public class YouTubeSongTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=xPU8OAjjS4k", "xPU8OAjjS4k")]
    [InlineData(" https://youtu.be/xPU8OAjjS4k?si=abc ", "xPU8OAjjS4k")]
    [InlineData("https://music.youtube.com/watch?v=xPU8OAjjS4k&list=RDAMVM", "xPU8OAjjS4k")]
    [InlineData("https://www.youtube.com/watch?list=PL123&v=xPU8OAjjS4k", "xPU8OAjjS4k")]
    [InlineData("youtube.com/shorts/xPU8OAjjS4k", "xPU8OAjjS4k")]
    [InlineData("https://www.youtube.com/playlist?list=PL123", null)]
    [InlineData("https://open.spotify.com/track/003vvx7Niy0yvhvHt4a68B", null)]
    [InlineData("https://notyoutube.com/watch?v=xPU8OAjjS4k", null)]
    [InlineData("Toploader - Dancing in the Moonlight", null)]
    [InlineData("", null)]
    public void OnlyASingleVideoLink_IsRecognised(string text, string? id) => Assert.Equal(id, YouTubeSong.IdOf(text));

    [Theory]
    [InlineData("3 Doors Down - Kryptonite (Official Video)", null, null, "3doorsdown", "3 Doors Down", "Kryptonite")]
    [InlineData("Toploader \u2013 Dancing in the Moonlight [Official HD Video]", null, null, "x", "Toploader", "Dancing in the Moonlight")]
    [InlineData("Kryptonite", null, null, "3 Doors Down - Topic", "3 Doors Down", "Kryptonite")]
    [InlineData("anything", "Mark Ronson, Bruno Mars", "Uptown Funk", "x", "Mark Ronson", "Uptown Funk")]
    [InlineData("Artist - Song (Someone Remix)", null, null, "x", "Artist", "Song (Someone Remix)")]
    [InlineData("a-ha - Take On Me (Official Video) [Remastered in 4K]", null, null, "a-ha", "a-ha", "Take On Me")]
    public void ArtistAndTitle_ComeFromTheVideo(string title, string? artist, string? track, string channel, string wantArtist, string wantTitle) =>
        Assert.Equal((wantArtist, wantTitle), YouTubeSong.NameOf(title, artist, track, channel));

    [Fact]
    public void Details_AreRead_AndALiveStreamIsNotASong()
    {
        Assert.Equal(new YouTubeSong("xPU8OAjjS4k", "A", "B", 234_000), YouTubeSong.Parse("xPU8OAjjS4k", "{\"title\":\"A - B\",\"duration\":234,\"is_live\":false}"));
        Assert.Null(YouTubeSong.Parse("xPU8OAjjS4k", "{\"title\":\"A - B\",\"is_live\":true}"));
        Assert.Null(YouTubeSong.Parse("xPU8OAjjS4k", "not json"));
    }

    [Theory]
    [InlineData("torch-2.8.0+cpu.dist-info", true)]
    [InlineData("torch-2.8.0+cu128.dist-info", false)]
    public void AProcessorOnlyWorker_IsNoticed(string package, bool processorOnly)
    {
        var folder = Directory.CreateTempSubdirectory("singularity-worker-");
        try
        {
            folder.CreateSubdirectory(Path.Combine(".venv", "Lib", "site-packages", package));
            Assert.Equal(processorOnly, InferenceWorkerOptions.IsProcessorOnly(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
