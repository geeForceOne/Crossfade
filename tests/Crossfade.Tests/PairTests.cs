using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Crossfade.Core.Sync;

namespace Crossfade.Tests;

// Titles written differently on each service, and pairs the user decides on before the first sync.
public class PairTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
    private static readonly LinkSide Spotify = new() { Id = 1, LinkId = 7, Position = 0, ProviderKey = "spotify" };
    private static readonly LinkSide YouTube = new() { Id = 2, LinkId = 7, Position = 1, ProviderKey = "ytmusic" };

    [Theory]
    [InlineData("I'm Going Home - 1995 The Master Version", "I'm Going Home", "1995 The Master Version")]
    [InlineData("I'm Going Home (1995 Version)", "I'm Going Home", "1995 Version")]
    [InlineData("The Pressure - Frankie Knuckles Classic Mix (With Intro)", "The Pressure", "Frankie Knuckles Classic Mix")]
    [InlineData("(Don't Worry) If There's a Hell Below - Single Version", "(Don't Worry) If There's a Hell Below", "Single Version")]
    [InlineData("Song - Part 2", "Song - Part 2", "")]
    [InlineData("Song (Pt. 2)", "Song (Pt. 2)", "")]
    public void TitlesSplitIntoNameAndVersion(string title, string name, string version) =>
        Assert.Equal((name, version), TrackText.SplitTitle(title));

    [Fact]
    public void LabelDeliveredVideosNameTheRealArtist()
    {
        const string description = "Provided to YouTube by Sample Records\n\nNight Drive (1995 Version) · Neon Harbor · Lumen Vale\n\nCoastal Lights\n\n℗ 1995 Sample Records\n\nReleased on: 1995-05-01";
        Assert.Equal(("Night Drive (1995 Version)", "Neon Harbor, Lumen Vale", "Coastal Lights"), TrackText.FromYouTubeDescription(description));
        Assert.Null(TrackText.FromYouTubeDescription("Our new video! Subscribe for more."));
    }

    [Theory]
    [InlineData("PT3M45S", 225_000)]
    [InlineData("PT1H2M3S", 3_723_000)]
    [InlineData("nonsense", null)]
    public void VideoLengthsAreRead(string iso, int? ms) => Assert.Equal(ms, YouTubeMusicProvider.ParseDuration(iso));

    [Fact]
    public void TheSameSongWrittenDifferentlyIsOneSong()
    {
        var a = new TrackQuery("(Don't Worry) If There's a Hell Below - Single Version", "Neon Harbor", DurationMs: 214_000);
        var b = new RemoteTrack("y", null, "[Don't Worry] If There's a Hell Below", "Neon Harbor", DurationMs: 215_000);
        Assert.True(TrackMatcher.Score(a, b) >= TrackMatcher.SameSong);
    }

    private static (List<Song> Songs, Dictionary<string, RemoteTrack> S, Dictionary<string, RemoteTrack> Y) Read(RemoteTrack[] spotify, RemoteTrack[] youtube)
    {
        var songs = new List<Song>();
        SyncEngine.Reconcile(songs, Spotify, spotify, Now, true, out _);
        SyncEngine.Reconcile(songs, YouTube, youtube, Now, false, out _);
        return (songs, spotify.ToDictionary(t => t.TrackId), youtube.ToDictionary(t => t.TrackId));
    }

    [Fact]
    public void PairsShowSameSongsWrittenDifferentlyAndCloseVersions()
    {
        var (songs, s, y) = Read(
            [
                new("s1", null, "Night Drive - 1995 The Master Version", "Neon Harbor", DurationMs: 240_000),
                new("s2", null, "Paper Moons - Classic Mix", "Lumen Vale", DurationMs: 420_000),
                new("s3", null, "Same Title", "Same Artist", DurationMs: 200_000),
            ],
            [
                new("y1", "p1", "Night Drive (1995 Version)", "Neon Harbor", DurationMs: 241_000),
                new("y2", "p2", "Paper Moons (Album Version)", "Lumen Vale", DurationMs: 300_000),
                new("y3", "p3", "Same Title", "Same Artist", DurationMs: 200_000),
            ]);
        var pairs = SyncEngine.FindPairs(songs, Spotify, YouTube, s, y);
        Assert.Equal(["s1", "s2"], pairs.Select(p => p.FirstTrack.TrackId).Order());
        Assert.Contains(pairs, p => p.FirstTrack.TrackId == "s1" && p.First == p.Second);
        Assert.Contains(pairs, p => p.FirstTrack.TrackId == "s2" && p.First != p.Second && p.SecondTrack.TrackId == "y2");
    }

    [Fact]
    public void AVeryDifferentMixOfTheSameSongIsStillAPair()
    {
        var (songs, s, y) = Read([new("s4", null, "The Pressure - Frankie Knuckles Classic Mix (With Intro)", "Sounds Of Blackness", DurationMs: 560_000)],
            [new("y4", "p4", "The Pressure Pt. 1 (Album Version)", "Sounds Of Blackness", DurationMs: 300_000)]);
        Assert.Single(SyncEngine.FindPairs(songs, Spotify, YouTube, s, y));
    }

    [Fact]
    public void KeepBothMakesOneSongAndCopiesNothing()
    {
        var (songs, s, y) = Read([new("s2", null, "Paper Moons - Classic Mix", "Lumen Vale", DurationMs: 420_000)],
            [new("y2", "p2", "Paper Moons (Album Version)", "Lumen Vale", DurationMs: 300_000)]);
        SyncEngine.ApplyPairs(songs, SyncEngine.FindPairs(songs, Spotify, YouTube, s, y), Spotify, YouTube, []);
        var song = Assert.Single(songs);
        Assert.Equal(2, song.Items.Count(i => i.Present));
        Assert.DoesNotContain(song.Items, i => i.Replace);
    }

    [Fact]
    public void ChoosingAVersionMarksTheOtherSideForReplacing()
    {
        var (songs, s, y) = Read([new("s2", null, "Paper Moons - Classic Mix", "Lumen Vale", DurationMs: 420_000)],
            [new("y2", "p2", "Paper Moons (Album Version)", "Lumen Vale", DurationMs: 300_000)]);
        SyncEngine.ApplyPairs(songs, SyncEngine.FindPairs(songs, Spotify, YouTube, s, y), Spotify, YouTube,
            [new SyncEngine.PairChoice("s2", "y2", SyncEngine.KeepVersion.Second)]);
        var song = Assert.Single(songs);
        Assert.Equal("Paper Moons (Album Version)", song.Title);
        Assert.Equal(YouTube.Id, song.OriginSideId);
        Assert.True(song.Items.Single(i => i.SideId == Spotify.Id).Replace);
        Assert.False(song.Items.Single(i => i.SideId == YouTube.Id).Replace);
    }
}
