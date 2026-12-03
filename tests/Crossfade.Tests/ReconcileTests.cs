using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Crossfade.Core.Sync;

namespace Crossfade.Tests;

// The core of the sync: applying what a playlist contains now to the songs of a link.
public class ReconcileTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
    private static readonly LinkSide A = new() { Id = 1, LinkId = 7, ProviderKey = "spotify" };
    private static readonly LinkSide B = new() { Id = 2, LinkId = 7, ProviderKey = "ytmusic" };

    private static RemoteTrack T(string id, string title, string artist, string? item = null) => new(id, item, title, artist);

    [Fact]
    public void FirstReadMakesOneSongPerTrack()
    {
        var songs = new List<Song>();
        var created = SyncEngine.Reconcile(songs, A, [T("s1", "Night Drive", "Neon Harbor"), T("s2", "Paper Moons", "Lumen Vale")], Now, true, out var changed);
        Assert.True(changed);
        Assert.Equal(2, created.Count);
        Assert.All(created, s => Assert.Equal(A.Id, s.OriginSideId));
    }

    [Fact]
    public void TheSameSongOnBothSidesBecomesOneSong()
    {
        var songs = new List<Song>();
        SyncEngine.Reconcile(songs, A, [T("s1", "Night Drive", "Neon Harbor")], Now, true, out _);
        var created = SyncEngine.Reconcile(songs, B, [T("y1", "Night Drive", "Neon Harbor", "pi1"), T("y2", "Paper Moons", "Lumen Vale", "pi2")], Now, false, out _);
        Assert.Single(created);
        var song = Assert.Single(songs, s => s.Title == "Night Drive");
        Assert.Equal(2, song.Items.Count(i => i.Present));
        Assert.Equal("pi1", song.Items.Single(i => i.SideId == B.Id).ItemId);
    }

    [Fact]
    public void ReadingTheSamePlaylistAgainChangesNothing()
    {
        var songs = new List<Song>();
        var tracks = new[] { T("s1", "Night Drive", "Neon Harbor") };
        SyncEngine.Reconcile(songs, A, tracks, Now, true, out _);
        var created = SyncEngine.Reconcile(songs, A, tracks, Now, true, out var changed);
        Assert.Empty(created);
        Assert.False(changed);
    }

    [Fact]
    public void ARemovedTrackRemovesTheSongAndComingBackRestoresIt()
    {
        var songs = new List<Song>();
        SyncEngine.Reconcile(songs, A, [T("s1", "Night Drive", "Neon Harbor"), T("s2", "Paper Moons", "Lumen Vale")], Now, true, out _);
        SyncEngine.Reconcile(songs, A, [T("s2", "Paper Moons", "Lumen Vale")], Now, true, out _);
        var gone = songs.Single(s => s.Title == "Night Drive");
        Assert.Equal(SongState.Removed, gone.State);
        Assert.Equal(A.Id, gone.RemovedOnSideId);

        var created = SyncEngine.Reconcile(songs, A, [T("s1", "Night Drive", "Neon Harbor"), T("s2", "Paper Moons", "Lumen Vale")], Now, true, out _);
        Assert.Empty(created);
        Assert.Equal(SongState.Active, gone.State);
    }

    // Spotify sometimes swaps a track's id for the same recording; that's not a removal.
    [Fact]
    public void ARelinkedTrackKeepsItsSong()
    {
        var songs = new List<Song>();
        SyncEngine.Reconcile(songs, A, [T("s1", "Night Drive", "Neon Harbor")], Now, true, out _);
        var created = SyncEngine.Reconcile(songs, A, [T("s1-new", "Night Drive", "Neon Harbor")], Now, true, out _);
        Assert.Empty(created);
        var song = Assert.Single(songs);
        Assert.Equal(SongState.Active, song.State);
        Assert.Equal("s1-new", song.Items.Single().TrackId);
    }
}
