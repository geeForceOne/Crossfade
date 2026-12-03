using Crossfade.Core.Providers;
using Crossfade.Core.Sync;

namespace Crossfade.Tests;

public class MatchingTests
{
    [Theory]
    [InlineData("Get Lucky (feat. Pharrell Williams and Nile Rodgers)", "Daft Punk - Topic", "Get Lucky (feat. Pharrell Williams and Nile Rodgers)", "Daft Punk")]
    [InlineData("Daft Punk - Get Lucky (Official Video)", "DaftPunkVEVO", "Get Lucky", "Daft Punk")]
    [InlineData("Adele – Hello [Official Music Video] HD", "AdeleVEVO", "Hello HD", "Adele")]
    [InlineData("Some Song", "Some Band", "Some Song", "Some Band")]
    public void YouTubeTitlesSplitIntoTitleAndArtist(string video, string channel, string title, string artist)
    {
        var (t, a) = TrackText.FromYouTube(video, channel);
        Assert.Equal(title, t);
        Assert.Equal(artist, a);
    }

    [Theory]
    [InlineData("Get Lucky (feat. Pharrell Williams)", "get lucky")]
    [InlineData("Stay With Me", "stay with me")]
    [InlineData("Here Comes the Sun - Remastered 2009", "here comes the sun")]
    [InlineData("Déjà Vu", "deja vu")]
    [InlineData("Song (with Someone)", "song")]
    public void TitlesAreNormalized(string title, string expected) =>
        Assert.Equal(expected, TrackText.NormalizeTitle(title));

    [Fact]
    public void SameIsrcIsCertain()
    {
        var wanted = new TrackQuery("Anything", "Anyone", Isrc: "USQX91300108");
        Assert.Equal(100, TrackMatcher.Score(wanted, new RemoteTrack("x", null, "Other", "Other", Isrc: "usqx91300108")));
    }

    [Fact]
    public void TheSameSongMatchesAcrossServices()
    {
        var spotify = new TrackQuery("Get Lucky (feat. Pharrell Williams and Nile Rodgers)", "Daft Punk, Pharrell Williams, Nile Rodgers", "Random Access Memories", 369_000);
        var yt = new RemoteTrack("4D7u5KF7SP8", null, "Get Lucky (feat. Pharrell Williams and Nile Rodgers)", "Daft Punk, Pharrell Williams, Nile Rodgers", "Random Access Memories", 370_000);
        Assert.True(TrackMatcher.Score(spotify, yt) >= TrackMatcher.SameSong);
    }

    [Fact]
    public void LiveVersionsAndOtherSongsScoreLower()
    {
        var wanted = new TrackQuery("Hello", "Adele", DurationMs: 295_000);
        var studio = new RemoteTrack("a", null, "Hello", "Adele", DurationMs: 295_500);
        var live = new RemoteTrack("b", null, "Hello (Live at the BBC)", "Adele", DurationMs: 330_000);
        var other = new RemoteTrack("c", null, "Hello", "Lionel Richie", DurationMs: 250_000);
        var s = TrackMatcher.Score(wanted, studio);
        Assert.True(s >= TrackMatcher.Confident);
        Assert.True(TrackMatcher.Score(wanted, live) < s);
        Assert.True(TrackMatcher.Score(wanted, other) < TrackMatcher.Confident);
        Assert.Equal("a", TrackMatcher.Best(wanted, [other, live, studio])!.Value.Track.TrackId);
    }

    [Theory]
    [InlineData("https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC?si=abc", "4uLU6hMCjMI75M1A2tKUQC")]
    [InlineData("https://open.spotify.com/intl-de/track/4uLU6hMCjMI75M1A2tKUQC", "4uLU6hMCjMI75M1A2tKUQC")]
    [InlineData("spotify:track:4uLU6hMCjMI75M1A2tKUQC", "4uLU6hMCjMI75M1A2tKUQC")]
    [InlineData("4uLU6hMCjMI75M1A2tKUQC", "4uLU6hMCjMI75M1A2tKUQC")]
    [InlineData("https://example.com/track/4uLU6hMCjMI75M1A2tKUQC", null)]
    public void SpotifyLinksGiveTheTrackId(string input, string? id) => Assert.Equal(id, SpotifyProvider.ParseTrackId(input));

    [Theory]
    [InlineData("https://music.youtube.com/watch?v=4D7u5KF7SP8&list=RDAMVM", "4D7u5KF7SP8")]
    [InlineData("https://www.youtube.com/watch?v=4D7u5KF7SP8", "4D7u5KF7SP8")]
    [InlineData("https://youtu.be/4D7u5KF7SP8", "4D7u5KF7SP8")]
    [InlineData("4D7u5KF7SP8", "4D7u5KF7SP8")]
    [InlineData("not a link", null)]
    public void YouTubeLinksGiveTheVideoId(string input, string? id) => Assert.Equal(id, YouTubeMusicProvider.ParseVideoId(input));

    // The shape of a YouTube Music search answer, cut down to what the parser reads.
    [Fact]
    public void YouTubeMusicSearchAnswersAreParsed()
    {
        const string json = """
        {"contents":{"tabbedSearchResultsRenderer":{"tabs":[{"tabRenderer":{"content":{"sectionListRenderer":{"contents":[{"musicShelfRenderer":{"contents":[
          {"musicResponsiveListItemRenderer":{"flexColumns":[
            {"musicResponsiveListItemFlexColumnRenderer":{"text":{"runs":[{"text":"Night Drive","navigationEndpoint":{"watchEndpoint":{"videoId":"abcdefghijk"}}}]}}},
            {"musicResponsiveListItemFlexColumnRenderer":{"text":{"runs":[
              {"text":"Neon Harbor","navigationEndpoint":{"browseEndpoint":{"browseEndpointContextSupportedConfigs":{"browseEndpointContextMusicConfig":{"pageType":"MUSIC_PAGE_TYPE_ARTIST"}}}}},
              {"text":" & "},
              {"text":"Lumen Vale","navigationEndpoint":{"browseEndpoint":{"browseEndpointContextSupportedConfigs":{"browseEndpointContextMusicConfig":{"pageType":"MUSIC_PAGE_TYPE_ARTIST"}}}}},
              {"text":" • "},
              {"text":"Coastal Lights","navigationEndpoint":{"browseEndpoint":{"browseEndpointContextSupportedConfigs":{"browseEndpointContextMusicConfig":{"pageType":"MUSIC_PAGE_TYPE_ALBUM"}}}}},
              {"text":" • "},
              {"text":"3:45"}]}}}]}}]}}]}}}}]}}}
        """;
        var tracks = YouTubeMusicProvider.ParseSearch(System.Text.Json.Nodes.JsonNode.Parse(json));
        var t = Assert.Single(tracks);
        Assert.Equal("abcdefghijk", t.TrackId);
        Assert.Equal("Night Drive", t.Title);
        Assert.Equal("Neon Harbor, Lumen Vale", t.Artist);
        Assert.Equal("Coastal Lights", t.Album);
        Assert.Equal(225_000, t.DurationMs);
    }
}
