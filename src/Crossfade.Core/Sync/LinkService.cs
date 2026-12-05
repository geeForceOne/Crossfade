using Crossfade.Core.Data;
using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Sync;

// Account is the account's name; AccountName the same, but only when the user has more than one
// account at that service (where a label needs it to tell them apart).
public sealed record SideView(int Id, string ProviderKey, string PlaylistId, string PlaylistName, string? PlaylistUrl, int Songs, DateTime? LastReadAt,
    string? AccountName, string? Account);

public sealed record LinkSummary(
    int Id, string Name, LinkState State, bool Paused, IReadOnlyList<SideView> Sides, int Songs, int Pending, int Guesses,
    DateTime? LastCheckedAt, DateTime? LastSyncedAt, DateTime? NextCheckAt, string? LastError, int FailureCount, DateTime CreatedAt);

public sealed record SongSideView(int SideId, string? TrackId, string? Title, string? Artist, bool Present, MatchKind? Match, int Confidence, string? Url);

public sealed record SongView(
    int Id, string Title, string Artist, string? Album, int? DurationMs, SongState State, DateTime CreatedAt, DateTime? RemovedAt,
    int OriginSideId, int? RemovedOnSideId, IReadOnlyList<SongSideView> Sides)
{
    public bool IsGuess => Sides.Any(s => s.Present && s.Match == MatchKind.Search && s.Confidence < TrackMatcher.LowConfidence);
    public bool IsMissing => State == SongState.Active && Sides.Any(s => !s.Present);
}

public sealed record EventView(
    long Id, DateTime At, SyncEventKind Kind, int? SideId, int? SongId, string? SongTitle, string? SongArtist, int? Confidence, int Count, string? Detail);

// Where a new link's playlist comes from: an existing one, or a new one created with that name.
public sealed record NewSide(int ConnectionId, string? PlaylistId, string? NewPlaylistName);

public sealed record HomepageStats(int Links, int Active, int Problems, int Songs, int AddedToday, int RemovedToday, DateTime? LastSyncedAt);

// The user's links: create, list, details and history, and the actions on them.
public sealed class LinkService(
    IDbContextFactory<AppDbContext> dbFactory, ProviderRegistry providers, ConnectionService connections, SyncEngine engine, TimeProvider time,
    ILogger<LinkService> logger)
{
    public async Task<IReadOnlyList<LinkSummary>> ListAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var links = await db.Links.AsNoTracking().Include(l => l.Sides).Where(l => l.UserId == userId)
            .OrderBy(l => l.SortOrder).ThenBy(l => l.Name).ToListAsync(ct);
        var ids = links.Select(l => l.Id).ToList();
        var stats = await StatsAsync(db, ids, ct);
        var accounts = await AccountNamesAsync(db, userId, ct);
        return links.Select(l => Summary(l, stats, accounts)).ToList();
    }

    public async Task<LinkSummary> GetAsync(string userId, int linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var link = await db.Links.AsNoTracking().Include(l => l.Sides).FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct)
            ?? throw new NotFoundException();
        return Summary(link, await StatsAsync(db, [link.Id], ct), await AccountNamesAsync(db, userId, ct));
    }

    // Account names by connection, and whether the user has several accounts at that service.
    private static async Task<Dictionary<int, (string? Name, bool Several)>> AccountNamesAsync(AppDbContext db, string userId, CancellationToken ct)
    {
        var all = await db.Connections.AsNoTracking().Where(c => c.UserId == userId).Select(c => new { c.Id, c.ProviderKey, c.AccountName }).ToListAsync(ct);
        return all.GroupBy(c => c.ProviderKey).SelectMany(g => g.Select(c => (c.Id, c.AccountName, Several: g.Count() > 1)))
            .ToDictionary(c => c.Id, c => (c.AccountName, c.Several));
    }

    private sealed record Stats(int LinkId, int SideId, int Present);

    private sealed record SongStats(Dictionary<int, int> SidePresent, Dictionary<int, int> Songs, Dictionary<int, int> Pending, Dictionary<int, int> Guesses);

    private static async Task<SongStats> StatsAsync(AppDbContext db, List<int> linkIds, CancellationToken ct)
    {
        var items = await db.SongItems.AsNoTracking().Where(i => linkIds.Contains(i.Song!.LinkId) && i.Song.State == SongState.Active)
            .Select(i => new { i.Song!.LinkId, i.SongId, i.SideId, i.Present, i.Match, i.Confidence }).ToListAsync(ct);
        var sides = await db.LinkSides.AsNoTracking().Where(s => linkIds.Contains(s.LinkId)).Select(s => new { s.Id, s.LinkId }).ToListAsync(ct);
        var sideCount = sides.GroupBy(s => s.LinkId).ToDictionary(g => g.Key, g => g.Count());
        var songs = items.GroupBy(i => (i.LinkId, i.SongId)).ToList();
        return new SongStats(
            items.Where(i => i.Present).GroupBy(i => i.SideId).ToDictionary(g => g.Key, g => g.Count()),
            songs.GroupBy(g => g.Key.LinkId).ToDictionary(g => g.Key, g => g.Count()),
            songs.Where(g => g.Count(i => i.Present) < sideCount.GetValueOrDefault(g.Key.LinkId)).GroupBy(g => g.Key.LinkId).ToDictionary(g => g.Key, g => g.Count()),
            items.Where(i => i.Present && i.Match == MatchKind.Search && i.Confidence < TrackMatcher.LowConfidence)
                .GroupBy(i => i.LinkId).ToDictionary(g => g.Key, g => g.Select(i => i.SongId).Distinct().Count()));
    }

    private static LinkSummary Summary(PlaylistLink l, SongStats s, Dictionary<int, (string? Name, bool Several)> accounts) => new(
        l.Id, l.Name, l.State, l.Paused,
        l.Sides.OrderBy(x => x.Position).Select(x => new SideView(x.Id, x.ProviderKey, x.PlaylistId, x.PlaylistName, x.PlaylistUrl, s.SidePresent.GetValueOrDefault(x.Id), x.LastReadAt,
            accounts.TryGetValue(x.ConnectionId, out var a) && a.Several ? a.Name : null,
            accounts.TryGetValue(x.ConnectionId, out var b) ? b.Name : null)).ToList(),
        s.Songs.GetValueOrDefault(l.Id), s.Pending.GetValueOrDefault(l.Id), s.Guesses.GetValueOrDefault(l.Id),
        l.LastCheckedAt, l.LastSyncedAt, l.NextCheckAt, l.LastError, l.FailureCount, l.CreatedAt);

    public async Task<IReadOnlyList<SongView>> SongsAsync(string userId, int linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var link = await db.Links.AsNoTracking().Include(l => l.Sides).FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct) ?? throw new NotFoundException();
        var songs = await db.Songs.AsNoTracking().Include(s => s.Items).Where(s => s.LinkId == linkId)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        var sides = link.Sides.OrderBy(s => s.Position).ToList();
        return songs.Select(s => new SongView(s.Id, s.Title, s.Artist, s.Album, s.DurationMs, s.State, s.CreatedAt, s.RemovedAt, s.OriginSideId, s.RemovedOnSideId,
                sides.Select(side => s.Items.FirstOrDefault(i => i.SideId == side.Id) is { } i
                    ? new SongSideView(side.Id, i.TrackId, i.Title, i.Artist, i.Present, i.Match, i.Confidence, i.TrackId is null ? null : providers.Get(side.ProviderKey).TrackUrl(i.TrackId))
                    : new SongSideView(side.Id, null, null, null, false, null, 0, null)).ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<EventView>> HistoryAsync(string userId, int linkId, int take = 200, long? before = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.Links.AnyAsync(l => l.Id == linkId && l.UserId == userId, ct))
            throw new NotFoundException();
        var q = db.SyncEvents.AsNoTracking().Where(e => e.LinkId == linkId);
        if (before is { } b) q = q.Where(e => e.Id < b);
        return await q.OrderByDescending(e => e.Id).Take(take)
            .Select(e => new EventView(e.Id, e.At, e.Kind, e.SideId, e.SongId, e.SongTitle, e.SongArtist, e.Confidence, e.Count, e.Detail))
            .ToListAsync(ct);
    }

    // The playlists of one of the user's accounts, for the picker. Playlists already in a link are
    // left out: a playlist can be in one link only.
    public async Task<IReadOnlyList<RemotePlaylist>> PlaylistsAsync(string userId, int connectionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var providerKey = await db.Connections.Where(c => c.Id == connectionId && c.UserId == userId).Select(c => c.ProviderKey).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        var provider = providers.Get(providerKey);
        var session = await connections.SessionAsync(userId, connectionId, ct);
        var all = await provider.GetPlaylistsAsync(session, ct);
        logger.LogInformation("Loaded {Count} playlists of {Provider} connection {ConnectionId} for the playlist picker", all.Count, provider.Name, connectionId);
        var used = await db.LinkSides.Where(s => s.Link!.UserId == userId && s.ProviderKey == providerKey).Select(s => s.PlaylistId).ToListAsync(ct);
        return all.Where(p => p.Editable && !used.Contains(p.Id)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<int> CreateAsync(string userId, string? name, IReadOnlyList<NewSide> sides, CancellationToken ct = default)
    {
        if (sides.Count < 2)
            throw new InputException("Pick two playlists.");
        if (sides.Select(s => s.ConnectionId).Distinct().Count() != sides.Count)
            throw new InputException("Pick the playlists from two different accounts.");

        // Look everything up first, so nothing is created when one side is wrong.
        var resolved = new List<(NewSide Side, IMusicProvider Provider, IProviderSession Session, RemotePlaylist? Playlist, int ConnectionId)>();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        foreach (var side in sides)
        {
            var providerKey = await db.Connections.Where(c => c.Id == side.ConnectionId && c.UserId == userId).Select(c => c.ProviderKey).FirstOrDefaultAsync(ct)
                ?? throw new InputException("Connect the account first.");
            var provider = providers.Get(providerKey);
            var session = await connections.SessionAsync(userId, side.ConnectionId, ct);
            RemotePlaylist? playlist = null;
            if (!string.IsNullOrEmpty(side.PlaylistId))
            {
                playlist = (await PlaylistsAsync(userId, side.ConnectionId, ct)).FirstOrDefault(p => p.Id == side.PlaylistId)
                    ?? throw new InputException("Pick a {0} playlist from the list.", provider.Name);
            }
            else if (string.IsNullOrWhiteSpace(side.NewPlaylistName))
                throw new InputException("Pick a {0} playlist from the list.", provider.Name);
            resolved.Add((side, provider, session, playlist, side.ConnectionId));
        }
        if (resolved.Where(r => r.Playlist is not null).GroupBy(r => (r.Provider.Key, r.Playlist!.Id)).Any(g => g.Count() > 1))
            throw new InputException("Pick two different playlists.");

        var link = new PlaylistLink
        {
            UserId = userId,
            SortOrder = await db.Links.Where(l => l.UserId == userId).Select(l => (int?)l.SortOrder).MaxAsync(ct) + 1 ?? 0,
        };
        var position = 0;
        foreach (var r in resolved)
        {
            var playlist = r.Playlist ?? await r.Provider.CreatePlaylistAsync(r.Session, r.Side.NewPlaylistName!.Trim(), ct);
            link.Sides.Add(new LinkSide
            {
                Position = position++, ConnectionId = r.ConnectionId, ProviderKey = r.Provider.Key,
                PlaylistId = playlist.Id, PlaylistName = playlist.Name, PlaylistUrl = playlist.Url,
            });
        }
        link.Name = Name(name, link.Sides[0].PlaylistName);
        db.Links.Add(link);
        await db.SaveChangesAsync(ct);
        db.SyncEvents.Add(new SyncEvent { LinkId = link.Id, Kind = SyncEventKind.Linked });
        await db.SaveChangesAsync(ct);
        return link.Id;
    }

    public async Task<SyncEngine.Preview> PreviewAsync(string userId, int linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var link = await db.Links.AsNoTracking().Include(l => l.Sides).FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct) ?? throw new NotFoundException();
        return await engine.PreviewAsync(link, ct);
    }

    // After the preview, with the user's choice for each pair: the first sync runs right away.
    public async Task StartAsync(string userId, int linkId, IReadOnlyList<SyncEngine.PairChoice> choices, CancellationToken ct = default)
    {
        await engine.StartAsync(userId, linkId, choices, ct);
    }

    public Task RenameAsync(string userId, int linkId, string? name, CancellationToken ct = default) =>
        UpdateAsync(userId, linkId, l =>
        {
            if (string.IsNullOrWhiteSpace(name)) throw new InputException("Enter a name.");
            l.Name = Name(name, l.Name);
        }, ct);

    public async Task SetPausedAsync(string userId, int linkId, bool paused, CancellationToken ct = default)
    {
        await UpdateAsync(userId, linkId, l =>
        {
            l.Paused = paused;
            if (!paused)
            {
                // Resuming reads every side in full again.
                l.ForceSync = true;
                l.NextCheckAt = null;
                l.LastError = null;
                l.FailureCount = 0;
            }
        }, ct);
        if (!paused) engine.Wake();
    }

    // The user opened the overview (linkId null) or a link: quiet links are checked every minute again.
    public Task ResetQuietAsync(string userId, int? linkId, CancellationToken ct = default) =>
        engine.ResetQuietAsync(userId, linkId, ct);

    public async Task SyncNowAsync(string userId, int linkId, CancellationToken ct = default)
    {
        await UpdateAsync(userId, linkId, l =>
        {
            if (l.State != LinkState.Active) throw new InputException("Start the first sync first.");
            l.ForceSync = true;
            l.NextCheckAt = null;
        }, ct);
        engine.Wake();
    }

    // Unlinks the playlists; both stay as they are at their services.
    public async Task DeleteAsync(string userId, int linkId, CancellationToken ct = default)
    {
        await engine.WithLinkAsync(linkId, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var link = await db.Links.FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct) ?? throw new NotFoundException();
            await db.Notices.Where(n => n.LinkId == linkId).ExecuteDeleteAsync(ct);
            db.Links.Remove(link);
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    // Puts a removed song back on every side at the next sync.
    public async Task RestoreAsync(string userId, int songId, CancellationToken ct = default)
    {
        await using var db0 = await dbFactory.CreateDbContextAsync(ct);
        var linkId = await db0.Songs.Where(s => s.Id == songId && s.Link!.UserId == userId).Select(s => (int?)s.LinkId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        await engine.WithLinkAsync(linkId, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var song = await db.Songs.Include(s => s.Link).FirstAsync(s => s.Id == songId, ct);
            if (song.State != SongState.Removed) return 0;
            song.State = SongState.Active;
            song.RemovedAt = null;
            song.RemovedOnSideId = null;
            song.Link!.NextCheckAt = null;
            db.SyncEvents.Add(new SyncEvent { LinkId = linkId, Kind = SyncEventKind.Restored, SongId = song.Id, SongTitle = song.Title, SongArtist = song.Artist });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        engine.Wake();
    }

    public async Task<HomepageStats> HomepageAsync(string userId, string timeZone, CancellationToken ct = default)
    {
        var links = await ListAsync(userId, ct);
        var midnight = Localization.Regions.LocalToday(time.GetUtcNow().UtcDateTime, timeZone).ToDateTime(TimeOnly.MinValue);
        var since = TimeZoneInfo.ConvertTimeToUtc(midnight, Localization.Regions.TimeZone(timeZone));
        var ids = links.Select(l => l.Id).ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var today = await db.SyncEvents.Where(e => ids.Contains(e.LinkId) && e.At >= since && (e.Kind == SyncEventKind.Added || e.Kind == SyncEventKind.Removed))
            .GroupBy(e => e.Kind).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new HomepageStats(
            links.Count, links.Count(l => l.State == LinkState.Active && !l.Paused), links.Count(l => l.LastError is not null || l.Paused),
            links.Sum(l => l.Songs),
            today.FirstOrDefault(x => x.Key == SyncEventKind.Added)?.Count ?? 0,
            today.FirstOrDefault(x => x.Key == SyncEventKind.Removed)?.Count ?? 0,
            links.Max(l => l.LastSyncedAt));
    }

    private async Task UpdateAsync(string userId, int linkId, Action<PlaylistLink> change, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var link = await db.Links.FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct) ?? throw new NotFoundException();
        change(link);
        await db.SaveChangesAsync(ct);
    }

    private static string Name(string? name, string fallback)
    {
        var n = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        return n.Length > PlaylistLink.MaxNameLength ? n[..PlaylistLink.MaxNameLength] : n;
    }
}
