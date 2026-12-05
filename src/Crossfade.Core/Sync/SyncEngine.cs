using System.Collections.Concurrent;
using System.Diagnostics;
using Crossfade.Core.Data;
using Crossfade.Core.Logging;
using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Sync;

// Keeps the playlists of each link in step. Every tick, for each link that is due:
//   1. ask each side for its cheap change token and read the sides that changed in full;
//   2. reconcile what was read with what's stored: songs that appeared become new songs (or join
//      the same song from another side), songs that disappeared are marked removed;
//   3. add every active song to the sides that lack it (searching for a match the first time);
//   4. remove every removed song from the sides that still have it.
// What Crossfade adds itself is stored with its track id, so the next read finds nothing new and
// nothing loops. A read that suddenly misses many songs pauses the link instead of removing them.
public sealed class SyncEngine(
    IDbContextFactory<AppDbContext> dbFactory, ProviderRegistry providers, ConnectionService connections, QuotaService quota,
    AlertService alerts, SyncSignal signal, TimeProvider time, ILogger<SyncEngine> logger)
{
    // Songs searched and added per batch; progress is saved after each one.
    private const int BatchSize = 25;

    // A single link gets at most this long per tick, so one big first sync doesn't hold up the others.
    private static readonly TimeSpan TimePerLink = TimeSpan.FromMinutes(3);

    // Minutes between checks of a link while they find nothing to do (PlaylistLink.QuietChecks).
    private static readonly int[] QuietMinutes = [1, 2, 5, 10, 15];

    // Even a link that isn't due is checked when the account check of its playlists is read anyway,
    // as long as it is due within this time.
    private static readonly TimeSpan JoinWithin = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<int, SemaphoreSlim> _locks = new();

    // Per connection: how many pages its last account check took.
    private readonly ConcurrentDictionary<int, int> _accountPages = new();

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public async Task<int> RunDueAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var configured = Math.Max(1, await db.SiteSettings.Select(s => (int?)s.SyncMinutes).FirstOrDefaultAsync(ct) ?? 1);
        var now = UtcNow;
        var active = await db.Links.AsNoTracking().Where(l => l.State == LinkState.Active && !l.Paused)
            .Select(l => new { l.Id, l.NextCheckAt, l.ForceSync, Connections = l.Sides.Select(s => s.ConnectionId).ToList() })
            .ToListAsync(ct);
        var due = active.Where(l => l.ForceSync || l.NextCheckAt == null || l.NextCheckAt <= now).OrderBy(l => l.NextCheckAt).ToList();
        if (due.Count == 0)
            return 0;
        var minutes = await CheckMinutesAsync(db, configured, ct);

        // One check per account instead of one per playlist, where the account has more playlists
        // to check than its check takes pages. Links due soon on such accounts come along.
        var dueConnections = due.SelectMany(l => l.Connections).ToHashSet();
        var soon = active.Except(due).Where(l => l.NextCheckAt <= now + JoinWithin && l.Connections.All(dueConnections.Contains)).ToList();
        var sides = due.Concat(soon).SelectMany(l => l.Connections).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        var shared = dueConnections.Where(c => sides[c] > _accountPages.GetValueOrDefault(c, 1)).ToHashSet();
        var along = soon.Where(l => l.Connections.All(shared.Contains)).ToList();
        var tokens = shared.Count > 0 ? new AccountTokens(shared, _accountPages) : null;

        if (shared.Count > 0)
            logger.LogInformation("One check per account for connection {Connections}; due: links {Due}{Along}",
                string.Join(", ", shared), string.Join(", ", due.Select(l => l.Id)),
                along.Count > 0 ? "; along: links " + string.Join(", ", along.Select(l => l.Id)) : "");
        foreach (var link in due)
            await SyncLinkAsync(link.Id, minutes, tokens, ct);
        foreach (var link in along)
            await SyncLinkAsync(link.Id, minutes, tokens, ct);
        return due.Count + along.Count;
    }

    // The account checks of one tick, read once per connection on first use.
    private sealed class AccountTokens(IReadOnlySet<int> connections, ConcurrentDictionary<int, int> pages)
    {
        private readonly Dictionary<int, IReadOnlyDictionary<string, string?>?> _read = [];

        public async Task<(bool Found, string? Token)> TryGetAsync(LinkSide side, IMusicProvider provider, IProviderSession session, CancellationToken ct)
        {
            if (!connections.Contains(side.ConnectionId))
                return (false, null);
            if (!_read.TryGetValue(side.ConnectionId, out var tokens))
            {
                tokens = await provider.GetChangeTokensAsync(session, ct);
                _read[side.ConnectionId] = tokens;
                var size = Math.Max(1, provider.Capabilities.ReadPageSize);
                pages[side.ConnectionId] = tokens is null ? int.MaxValue : Math.Max(1, (tokens.Count + size - 1) / size);
            }
            return tokens is not null && tokens.TryGetValue(side.PlaylistId, out var token) ? (true, token) : (false, null);
        }
    }

    // Opening the overview (linkId null) or a link page: the user is looking, so checks go back
    // to every minute (or the provider's quota interval). Links waiting out a problem keep waiting.
    public async Task ResetQuietAsync(string userId, int? linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var links = await db.Links.Include(l => l.Sides)
            .Where(l => l.UserId == userId && (linkId == null || l.Id == linkId) && l.State == LinkState.Active && !l.Paused
                && l.QuietChecks > 0 && l.FailureCount == 0 && l.LastError == null)
            .ToListAsync(ct);
        if (links.Count == 0)
            return;
        var minutes = await CheckMinutesAsync(db, await GetSyncMinutesAsync(ct), ct);
        var now = UtcNow;
        foreach (var link in links)
        {
            if (link.Sides.Any(s => connections.WaitingUntil(s.ProviderKey) is not null))
                continue;
            link.QuietChecks = 0;
            var next = (link.LastCheckedAt ?? now) + BaseInterval(link, minutes);
            if (next < now) next = now;
            if (link.NextCheckAt > next)
                link.NextCheckAt = next;
        }
        await db.SaveChangesAsync(ct);
    }

    // The wait after a check: the quiet step, or the provider's interval where that is longer.
    internal static TimeSpan NextWait(TimeSpan interval, int quietChecks)
    {
        var quiet = TimeSpan.FromMinutes(QuietMinutes[Math.Clamp(quietChecks, 0, QuietMinutes.Length - 1)]);
        return interval > quiet ? interval : quiet;
    }

    private static TimeSpan BaseInterval(PlaylistLink link, IReadOnlyDictionary<string, int> minutes) =>
        TimeSpan.FromMinutes(link.Sides.Select(s => minutes.GetValueOrDefault(s.ProviderKey, 1)).DefaultIfEmpty(1).Max());

    // Minutes between checks per provider: the configured interval, or longer where a daily quota
    // couldn't pay for checking every playlist that often.
    public async Task<IReadOnlyDictionary<string, int>> CheckMinutesAsync(AppDbContext db, int configured, CancellationToken ct)
    {
        var sides = await db.LinkSides.Where(s => s.Link!.State == LinkState.Active && !s.Link.Paused)
            .GroupBy(s => s.ProviderKey).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return providers.All.ToDictionary(p => p.Key,
            p => QuotaService.CheckMinutes(p, sides.FirstOrDefault(s => s.Key == p.Key)?.Count ?? 0, configured));
    }

    public async Task<int> GetSyncMinutesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return Math.Max(1, await db.SiteSettings.Select(s => (int?)s.SyncMinutes).FirstOrDefaultAsync(ct) ?? 1);
    }

    public async Task SetSyncMinutesAsync(int minutes, CancellationToken ct = default)
    {
        if (minutes is < 1 or > 60)
            throw new InputException("Enter a number of minutes from 1 to 60.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (s is null)
            db.SiteSettings.Add(s = new SiteSettings());
        s.SyncMinutes = minutes;
        await db.SaveChangesAsync(ct);
    }

    // The check interval per provider as it is now (for Admin settings and the link page).
    public async Task<IReadOnlyDictionary<string, int>> CurrentCheckMinutesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await CheckMinutesAsync(db, await GetSyncMinutesAsync(ct), ct);
    }

    private SemaphoreSlim Lock(int linkId) => _locks.GetOrAdd(linkId, _ => new SemaphoreSlim(1, 1));

    // Runs work on a link while no sync of it is running (for changes from the UI).
    public async Task<T> WithLinkAsync<T>(int linkId, Func<Task<T>> work, CancellationToken ct)
    {
        var gate = Lock(linkId);
        await gate.WaitAsync(ct);
        try
        {
            return await work();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task SyncLinkAsync(int linkId, IReadOnlyDictionary<string, int> minutes, AccountTokens? tokens, CancellationToken ct)
    {
        var gate = Lock(linkId);
        using var scope = logger.BeginScope("link {LinkId}", linkId);
        // The UI is changing this link right now; it's synced next tick.
        if (!await gate.WaitAsync(0, ct))
        {
            logger.LogInformation("Skipped: the link is being changed on a page; next minute");
            return;
        }
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var link = await db.Links.Include(l => l.Sides).FirstOrDefaultAsync(l => l.Id == linkId, ct);
            if (link is null || link.Paused || link.State != LinkState.Active)
                return;
            var now = UtcNow;
            var interval = BaseInterval(link, minutes);
            var wasFailing = link.FailureCount > 0 || link.LastError is not null;
            try
            {
                var pass = new Pass(db, link, now) { Tokens = tokens };
                await RunPassAsync(pass, ct);
                var quiet = !link.ForceSync && !pass.Changed && pass.Added == 0 && pass.Removed == 0 && !pass.Unfinished;
                link.QuietChecks = quiet ? Math.Min(link.QuietChecks + 1, QuietMinutes.Length - 1) : 0;
                var wait = NextWait(interval, link.QuietChecks);
                logger.LogInformation("Checked in {Ms} ms: read {Read}, added {Added}, removed {Removed}{Next}",
                    pass.Clock.ElapsedMilliseconds, pass.Read.Count == 0 ? "nothing (no changes)" : string.Join(" and ", pass.Read),
                    pass.Added, pass.Removed, pass.Unfinished ? "; not finished, continues right away" : $"; next check in {LogText.Duration(wait)}");
                link.LastCheckedAt = now;
                if (pass.Changed)
                    link.LastSyncedAt = UtcNow;
                link.FailureCount = 0;
                link.LastError = null;
                link.AlertSent = false;
                link.ForceSync = false;
                link.NextCheckAt = pass.Unfinished ? UtcNow : now + wait;
                await db.SaveChangesAsync(ct);
                if (wasFailing)
                    await alerts.LinkFixedAsync(link.Id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await HandleFailureAsync(db, link, ex, now, interval, ct);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task HandleFailureAsync(AppDbContext db, PlaylistLink link, Exception ex, DateTime now, TimeSpan interval, CancellationToken ct)
    {
        // Whatever the pass stored before the problem stays; it's consistent at every save.
        db.ChangeTracker.Clear();
        link = await db.Links.FirstAsync(l => l.Id == link.Id, ct);
        link.LastCheckedAt = now;
        link.ForceSync = false;
        switch (ex)
        {
            case ProviderAuthException:
                // The connection's own notice and email cover this.
                logger.LogWarning("Sync stopped: {Reason}", ex.Message);
                link.LastError = ex.Message;
                link.NextCheckAt = now + interval;
                break;
            case ProviderRateLimitException rate:
                logger.LogWarning("Sync waits {Wait}: {Reason}", LogText.Duration(rate.RetryAfter), rate.Message);
                link.NextCheckAt = now + rate.RetryAfter;
                break;
            case ProviderQuotaException:
                logger.LogWarning("Sync waits 30 minutes: {Reason}", ex.Message);
                link.LastError = ex.Message;
                link.NextCheckAt = now + TimeSpan.FromMinutes(30);
                await AddQuotaWaitOnceAsync(db, link, ex.Message, ct);
                break;
            case MassRemovalException mass:
                logger.LogWarning("Link paused: {Reason}", mass.Message);
                link.Paused = true;
                link.LastError = mass.Message;
                db.SyncEvents.Add(new SyncEvent { LinkId = link.Id, Kind = SyncEventKind.Error, SideId = mass.SideId, Count = mass.Count, Detail = Trim(mass.Message) });
                await db.SaveChangesAsync(ct);
                await alerts.LinkFailingAsync(link.Id, mass.Message, ct);
                return;
            default:
                logger.LogWarning(ex, "Sync of link {LinkId} failed", link.Id);
                var message = ex is ProviderException or InputException ? ex.Message : "Unexpected problem: " + ex.Message;
                if (message != link.LastError)
                    db.SyncEvents.Add(new SyncEvent { LinkId = link.Id, Kind = SyncEventKind.Error, Detail = Trim(message) });
                link.FailureCount++;
                link.LastError = Trim(message);
                // 2, 4, 8 ... minutes, at most an hour.
                link.NextCheckAt = now + TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, link.FailureCount)));
                break;
        }
        await db.SaveChangesAsync(ct);
        if (link.FailureCount >= AlertService.FailuresBeforeAlert)
            await alerts.LinkFailingAsync(link.Id, link.LastError ?? "", ct);
    }

    private async Task AddQuotaWaitOnceAsync(AppDbContext db, PlaylistLink link, string message, CancellationToken ct)
    {
        var since = UtcNow.AddHours(-12);
        if (!await db.SyncEvents.AnyAsync(e => e.LinkId == link.Id && e.Kind == SyncEventKind.QuotaWait && e.At > since, ct))
            db.SyncEvents.Add(new SyncEvent { LinkId = link.Id, Kind = SyncEventKind.QuotaWait, Detail = Trim(message) });
    }

    // --- One pass over a link ---

    private sealed class Pass(AppDbContext db, PlaylistLink link, DateTime now)
    {
        public AppDbContext Db { get; } = db;
        public PlaylistLink Link { get; } = link;
        public DateTime Now { get; } = now;
        public List<LinkSide> Sides { get; } = link.Sides.OrderBy(s => s.Position).ToList();
        public Dictionary<int, IProviderSession> Sessions { get; } = [];
        public AccountTokens? Tokens { get; init; }
        public List<Song> Songs { get; set; } = [];
        public bool Changed { get; set; }
        public bool Unfinished { get; set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public List<string> Read { get; } = [];
        public Stopwatch Clock { get; } = Stopwatch.StartNew();

        public void Event(SyncEventKind kind, Song? song = null, int? sideId = null, int? confidence = null, string? detail = null, int count = 0) =>
            Db.SyncEvents.Add(new SyncEvent
            {
                LinkId = Link.Id, Kind = kind, SideId = sideId, SongId = song?.Id is > 0 ? song.Id : null,
                SongTitle = song?.Title, SongArtist = song?.Artist, Confidence = confidence, Count = count, Detail = detail is null ? null : Trim(detail),
            });
    }

    private async Task RunPassAsync(Pass pass, CancellationToken ct)
    {
        foreach (var side in pass.Sides)
            pass.Sessions[side.Id] = await connections.SessionAsync(pass.Link.UserId, side.ConnectionId, ct);
        pass.Songs = await pass.Db.Songs.Include(s => s.Items).Where(s => s.LinkId == pass.Link.Id).ToListAsync(ct);
        var firstSync = pass.Link.LastCheckedAt is null;

        // 1. What changed.
        var reads = new Dictionary<LinkSide, (IReadOnlyList<RemoteTrack> Tracks, string? Token)>();
        foreach (var side in pass.Sides)
        {
            var provider = providers.Get(side.ProviderKey);
            var (found, token) = pass.Tokens is null ? (false, null) : await pass.Tokens.TryGetAsync(side, provider, pass.Sessions[side.Id], ct);
            if (!found)
                token = await provider.GetChangeTokenAsync(pass.Sessions[side.Id], side.PlaylistId, ct);
            var stale = provider.Capabilities.WeakChangeToken && side.LastReadAt is { } read && pass.Now - read >= TimeSpan.FromMinutes(provider.Capabilities.FullReadMinutes);
            if (pass.Link.ForceSync || side.LastReadAt is null || token is null || token != side.ChangeToken || stale)
            {
                reads[side] = (await provider.GetTracksAsync(pass.Sessions[side.Id], side.PlaylistId, ct), token);
                pass.Read.Add($"{provider.Name} ({reads[side].Tracks.Count} songs)");
            }
        }

        // 2. Reconcile, after checking no read lost many songs at once.
        foreach (var (side, read) in reads)
            GuardMassRemoval(pass, side, read.Tracks);
        foreach (var (side, read) in reads.OrderBy(r => r.Key.Position))
        {
            var newSongs = Reconcile(pass.Songs, side, read.Tracks, pass.Now, providers.Get(side.ProviderKey).Capabilities.HasIsrc, out var changed);
            foreach (var song in newSongs)
                pass.Db.Songs.Add(song);
            pass.Changed |= changed;
            side.ChangeToken = read.Token;
            side.LastReadAt = pass.Now;
        }
        await pass.Db.SaveChangesAsync(ct);

        // 3 and 4, after swapping in the versions the user chose.
        foreach (var side in pass.Sides)
            await ReplaceVersionsAsync(pass, side, ct);
        foreach (var side in pass.Sides)
            await PushAsync(pass, side, ct);
        foreach (var side in pass.Sides)
            await RemoveAsync(pass, side, ct);

        if (firstSync)
            pass.Event(SyncEventKind.FirstSync, count: pass.Added);
        await pass.Db.SaveChangesAsync(ct);
    }

    private void GuardMassRemoval(Pass pass, LinkSide side, IReadOnlyList<RemoteTrack> tracks)
    {
        var ids = tracks.Select(t => t.TrackId).ToHashSet();
        var present = pass.Songs.SelectMany(s => s.Items).Where(i => i.SideId == side.Id && i.Present && i.TrackId is not null).ToList();
        var missing = present.Count(i => !ids.Contains(i.TrackId!));
        if (missing >= 10 && missing * 2 > present.Count)
            throw new MassRemovalException(side.Id, missing,
                $"{missing} of {present.Count} songs disappeared from “{side.PlaylistName}” on {providers.NameOf(side.ProviderKey)} at once. " +
                "The link is paused so they aren't removed from the other side. Check the playlist, then resume the link.");
    }

    // Applies one side's current tracks to the songs. Returns the songs that are new to the link.
    // Pure on the given objects, so the preview can use it too.
    internal static List<Song> Reconcile(List<Song> songs, LinkSide side, IReadOnlyList<RemoteTrack> tracks, DateTime now, bool hasIsrc, out bool changed)
    {
        changed = false;
        var created = new List<Song>();
        var current = tracks.GroupBy(t => t.TrackId).ToDictionary(g => g.Key, g => g.First());
        var sideItems = songs.SelectMany(s => s.Items).Where(i => i.SideId == side.Id).ToList();
        var presentIds = sideItems.Where(i => i.Present && i.TrackId is not null).Select(i => i.TrackId!).ToHashSet();

        foreach (var item in sideItems.Where(i => i.Present && i.TrackId is not null && current.ContainsKey(i.TrackId)))
            item.ItemId = current[item.TrackId!].ItemId ?? item.ItemId;

        var missing = sideItems.Where(i => i.Present && i.TrackId is not null && !current.ContainsKey(i.TrackId)).ToList();
        var fresh = current.Values.Where(t => !presentIds.Contains(t.TrackId)).ToList();

        // A track whose id changed under the same song (Spotify relinks tracks between releases):
        // keep it as the same entry instead of removing and adding.
        foreach (var item in missing.ToList())
        {
            var song = songs.First(s => s.Items.Contains(item));
            var query = new TrackQuery(item.Title ?? song.Title, item.Artist ?? song.Artist, song.Album, song.DurationMs, song.Isrc);
            if (TrackMatcher.Best(query, fresh) is { Score: >= TrackMatcher.SameSong } best)
            {
                item.TrackId = best.Track.TrackId;
                item.ItemId = best.Track.ItemId;
                fresh.Remove(best.Track);
                missing.Remove(item);
            }
        }

        foreach (var item in missing)
        {
            item.Present = false;
            item.ItemId = null;
            var song = songs.First(s => s.Items.Contains(item));
            if (song.State == SongState.Active)
            {
                song.State = SongState.Removed;
                song.RemovedAt = now;
                song.RemovedOnSideId = side.Id;
            }
            changed = true;
        }

        foreach (var track in fresh)
        {
            changed = true;
            // Back in the playlist (the user added it again).
            var known = sideItems.FirstOrDefault(i => i.TrackId == track.TrackId && !i.Present);
            if (known is not null)
            {
                known.Present = true;
                known.ItemId = track.ItemId;
                var song = songs.First(s => s.Items.Contains(known));
                if (song.State == SongState.Removed)
                {
                    song.State = SongState.Active;
                    song.RemovedAt = null;
                    song.RemovedOnSideId = null;
                }
                continue;
            }

            // The same song is already in the link but not yet on this side (added on both sides,
            // or the first sync of two playlists that share songs).
            var waiting = songs.Where(s => s.State == SongState.Active && !s.Items.Any(i => i.SideId == side.Id && i.Present));
            var match = waiting.Select(s => (Song: s, Score: TrackMatcher.Score(Query(s), track)))
                .Where(x => x.Score >= TrackMatcher.SameSong).OrderByDescending(x => x.Score).FirstOrDefault();
            if (match.Song is not null)
            {
                Attach(match.Song, side.Id, track, match.Score >= 100 ? MatchKind.Isrc : MatchKind.Search, match.Score);
                if (hasIsrc) Enrich(match.Song, track);
                continue;
            }

            var created1 = new Song
            {
                LinkId = side.LinkId, Title = Limit(track.Title), Artist = Limit(track.Artist), Album = track.Album is null ? null : Limit(track.Album),
                DurationMs = track.DurationMs, Isrc = track.Isrc, OriginSideId = side.Id, CreatedAt = now,
            };
            created1.Items.Add(new SongItem
            {
                SideId = side.Id, TrackId = track.TrackId, ItemId = track.ItemId, Title = Limit(track.Title), Artist = Limit(track.Artist),
                Present = true, Match = MatchKind.Origin, Confidence = 100, CreatedAt = now,
            });
            songs.Add(created1);
            created.Add(created1);
        }
        return created;
    }

    private static void Attach(Song song, int sideId, RemoteTrack track, MatchKind kind, int confidence)
    {
        var item = song.Items.FirstOrDefault(i => i.SideId == sideId);
        if (item is null)
        {
            item = new SongItem { SideId = sideId };
            song.Items.Add(item);
        }
        item.TrackId = track.TrackId;
        item.ItemId = track.ItemId;
        if (track.Title.Length > 0) item.Title = Limit(track.Title);
        if (track.Artist.Length > 0) item.Artist = Limit(track.Artist);
        item.Present = true;
        item.Match = kind;
        item.Confidence = confidence;
        item.RetryAfter = null;
    }

    // Better details from a service that has them (ISRC, album, length).
    private static void Enrich(Song song, RemoteTrack track)
    {
        song.Isrc ??= track.Isrc;
        song.Album ??= track.Album is null ? null : Limit(track.Album);
        song.DurationMs ??= track.DurationMs;
    }

    internal static TrackQuery Query(Song s) => new(s.Title, s.Artist, s.Album, s.DurationMs, s.Isrc);

    private async Task PushAsync(Pass pass, LinkSide side, CancellationToken ct)
    {
        var provider = providers.Get(side.ProviderKey);
        var session = pass.Sessions[side.Id];
        while (true)
        {
            var pending = pass.Songs
                .Where(s => s.State == SongState.Active && !s.Items.Any(i => i.SideId == side.Id && i.Present))
                .Where(s => s.Items.FirstOrDefault(i => i.SideId == side.Id) is not { Match: MatchKind.NotFound } nf || nf.RetryAfter <= pass.Now)
                .OrderBy(s => s.CreatedAt).ThenBy(s => s.Id)
                .ToList();
            if (pending.Count == 0)
                return;
            if (pass.Clock.Elapsed > TimePerLink)
            {
                pass.Unfinished = true;
                return;
            }

            var affordable = await quota.AffordableAsync(provider, provider.Capabilities.AddCost, ct);
            if (affordable == 0)
            {
                await AddQuotaWaitOnceAsync(pass.Db, pass.Link,
                    $"{pending.Count} songs wait for {provider.Name}'s daily quota, which resets at midnight Pacific time.", ct);
                return;
            }

            var batch = pending.Take(Math.Min(BatchSize, affordable)).ToList();
            var toAdd = new List<(Song Song, RemoteTrack Track, MatchKind Kind, int Score)>();
            foreach (var song in batch)
            {
                var existing = song.Items.FirstOrDefault(i => i.SideId == side.Id);
                // Known from before (restored, or added back): no new search.
                if (existing is { TrackId: not null } && existing.Match != MatchKind.NotFound)
                {
                    toAdd.Add((song, new RemoteTrack(existing.TrackId, null, existing.Title ?? "", existing.Artist ?? ""), existing.Match, existing.Confidence));
                    continue;
                }
                var query = Query(song);
                var results = await provider.SearchAsync(session, query, ct);
                if (TrackMatcher.Best(query, results) is not { } best)
                {
                    var item = existing ?? new SongItem { SideId = side.Id };
                    if (existing is null) song.Items.Add(item);
                    item.Match = MatchKind.NotFound;
                    item.TrackId = null;
                    item.Present = false;
                    item.Confidence = 0;
                    item.RetryAfter = pass.Now.AddDays(1);
                    pass.Event(SyncEventKind.NotFound, song, side.Id);
                    continue;
                }
                // Already in that playlist under another song (a duplicate on the other side).
                var shared = pass.Songs.SelectMany(s => s.Items).FirstOrDefault(i => i.SideId == side.Id && i.Present && i.TrackId == best.Track.TrackId);
                if (shared is not null)
                {
                    Attach(song, side.Id, best.Track with { ItemId = shared.ItemId }, MatchKind.Search, best.Score);
                    continue;
                }
                toAdd.Add((song, best.Track, best.Score >= 100 ? MatchKind.Isrc : MatchKind.Search, best.Score));
            }

            // Quota providers one at a time, so a failure loses nothing already added.
            var chunk = provider.Capabilities.AddCost > 0 ? 1 : 100;
            foreach (var group in toAdd.Chunk(chunk))
            {
                var added = await provider.AddTracksAsync(session, side.PlaylistId, group.Select(x => x.Track.TrackId).ToList(), ct);
                for (var i = 0; i < group.Length; i++)
                {
                    var (song, track, kind, score) = group[i];
                    Attach(song, side.Id, track with { ItemId = added.ElementAtOrDefault(i)?.ItemId }, kind, score);
                    pass.Event(SyncEventKind.Added, song, side.Id, score);
                    pass.Added++;
                }
                pass.Changed = true;
                await pass.Db.SaveChangesAsync(ct);
            }
            await pass.Db.SaveChangesAsync(ct);
        }
    }

    // Entries the user wants in the other side's version: the best match of the song's version
    // (never the entry itself) is added, then the old entry removed.
    private async Task ReplaceVersionsAsync(Pass pass, LinkSide side, CancellationToken ct)
    {
        var provider = providers.Get(side.ProviderKey);
        var session = pass.Sessions[side.Id];
        var entries = pass.Songs.Where(s => s.State == SongState.Active)
            .SelectMany(s => s.Items.Where(i => i.SideId == side.Id && i.Replace).Select(i => (Song: s, Item: i)))
            .ToList();
        foreach (var (song, item) in entries)
        {
            if (pass.Clock.Elapsed > TimePerLink)
            {
                pass.Unfinished = true;
                return;
            }
            item.Replace = false;
            if (!item.Present || item.TrackId is null)
            {
                // Gone meanwhile: the push searches the chosen version.
                item.TrackId = null;
                item.Present = false;
                item.Match = MatchKind.NotFound;
                item.RetryAfter = pass.Now;
                continue;
            }
            if (await quota.AffordableAsync(provider, provider.Capabilities.AddCost + provider.Capabilities.RemoveCost, ct) == 0)
            {
                item.Replace = true;
                await AddQuotaWaitOnceAsync(pass.Db, pass.Link, $"Songs wait for {provider.Name}'s daily quota, which resets at midnight Pacific time.", ct);
                return;
            }
            var query = Query(song);
            var results = await provider.SearchAsync(session, query, ct);
            if (TrackMatcher.Best(query, results.Where(r => r.TrackId != item.TrackId)) is not { } best)
            {
                pass.Event(SyncEventKind.NotFound, song, side.Id);
                await pass.Db.SaveChangesAsync(ct);
                continue;
            }
            var old = new RemoteTrack(item.TrackId, item.ItemId, "", "");
            var added = await provider.AddTracksAsync(session, side.PlaylistId, [best.Track.TrackId], ct);
            Attach(song, side.Id, best.Track with { ItemId = added.FirstOrDefault()?.ItemId }, best.Score >= 100 ? MatchKind.Isrc : MatchKind.Search, best.Score);
            await pass.Db.SaveChangesAsync(ct);
            await provider.RemoveTracksAsync(session, side.PlaylistId, [old], ct);
            pass.Event(SyncEventKind.Replaced, song, side.Id, best.Score, Trim($"{best.Track.Artist} – {best.Track.Title}"));
            pass.Changed = true;
            await pass.Db.SaveChangesAsync(ct);
        }
    }

    private async Task RemoveAsync(Pass pass, LinkSide side, CancellationToken ct)
    {
        var provider = providers.Get(side.ProviderKey);
        var entries = pass.Songs.Where(s => s.State == SongState.Removed)
            .SelectMany(s => s.Items.Where(i => i.SideId == side.Id && i.Present && i.TrackId is not null).Select(i => (Song: s, Item: i)))
            .ToList();
        if (entries.Count == 0)
            return;
        var affordable = await quota.AffordableAsync(provider, provider.Capabilities.RemoveCost, ct);
        if (affordable == 0)
        {
            await AddQuotaWaitOnceAsync(pass.Db, pass.Link, $"{entries.Count} removals wait for {provider.Name}'s daily quota.", ct);
            return;
        }
        var chunk = provider.Capabilities.RemoveCost > 0 ? 1 : 100;
        foreach (var group in entries.Take(affordable).Chunk(chunk))
        {
            await provider.RemoveTracksAsync(pass.Sessions[side.Id], side.PlaylistId,
                group.Select(x => new RemoteTrack(x.Item.TrackId!, x.Item.ItemId, "", "")).ToList(), ct);
            foreach (var (song, item) in group)
            {
                item.Present = false;
                item.ItemId = null;
                pass.Removed++;
                pass.Event(SyncEventKind.Removed, song, side.Id, detail: song.RemovedOnSideId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            pass.Changed = true;
            await pass.Db.SaveChangesAsync(ct);
        }
    }

    // --- Preview and manual fixes ---

    public sealed record PreviewSide(int SideId, string ProviderKey, string PlaylistName, int TrackCount, IReadOnlyList<RemoteTrack> ToAdd);

    // Two entries, one per side, that may be the same song written differently, or two versions
    // of it. The user picks which version both sides keep; by default each keeps its own.
    public sealed record PreviewPair(RemoteTrack First, RemoteTrack Second, int Score);

    public sealed record Preview(IReadOnlyList<PreviewSide> Sides, int InAll, IReadOnlyList<PreviewPair> Pairs);

    public enum KeepVersion { Both, First, Second }

    public sealed record PairChoice(string FirstTrackId, string SecondTrackId, KeepVersion Keep);

    // What the first sync will do, worked out on copies: nothing is stored or changed.
    public async Task<Preview> PreviewAsync(PlaylistLink link, CancellationToken ct)
    {
        var (sides, songs, tracks, _) = await ReadForStartAsync(link, ct);
        var pairs = sides.Count == 2 ? FindPairs(songs, sides[0], sides[1], tracks[sides[0].Id], tracks[sides[1].Id]) : [];
        var paired = pairs.SelectMany(p => new[] { p.First, p.Second }).ToHashSet();
        var result = sides.Select(side => new PreviewSide(side.Id, side.ProviderKey, side.PlaylistName, tracks[side.Id].Count,
                songs.Where(s => !paired.Contains(s) && !s.Items.Any(i => i.SideId == side.Id && i.Present))
                    .Select(s => new RemoteTrack("", null, s.Title, s.Artist, s.Album, s.DurationMs)).ToList()))
            .ToList();
        return new Preview(result,
            songs.Count(s => !paired.Contains(s) && sides.All(side => s.Items.Any(i => i.SideId == side.Id && i.Present))),
            pairs.Select(p => new PreviewPair(p.FirstTrack, p.SecondTrack, p.Score)).ToList());
    }

    // Starts a link: reads both playlists, puts their songs together with the user's choices for
    // the pairs, and stores them; the first sync then copies what's missing right away.
    public async Task StartAsync(string userId, int linkId, IReadOnlyList<PairChoice> choices, CancellationToken ct)
    {
        await WithLinkAsync(linkId, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var link = await db.Links.Include(l => l.Sides).FirstOrDefaultAsync(l => l.Id == linkId && l.UserId == userId, ct) ?? throw new NotFoundException();
            if (link.State != LinkState.Preview)
                return 0;
            var (sides, songs, tracks, tokens) = await ReadForStartAsync(link, ct);
            if (sides.Count == 2)
                ApplyPairs(songs, FindPairs(songs, sides[0], sides[1], tracks[sides[0].Id], tracks[sides[1].Id]), sides[0], sides[1], choices);
            var now = UtcNow;
            foreach (var side in sides)
            {
                side.ChangeToken = tokens[side.Id];
                side.LastReadAt = now;
            }
            db.Songs.AddRange(songs);
            link.State = LinkState.Active;
            link.ForceSync = false;
            link.NextCheckAt = null;
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        Wake();
    }

    private async Task<(List<LinkSide> Sides, List<Song> Songs, Dictionary<int, Dictionary<string, RemoteTrack>> Tracks, Dictionary<int, string?> Tokens)>
        ReadForStartAsync(PlaylistLink link, CancellationToken ct)
    {
        var sides = link.Sides.OrderBy(s => s.Position).ToList();
        var songs = new List<Song>();
        var tracks = new Dictionary<int, Dictionary<string, RemoteTrack>>();
        var tokens = new Dictionary<int, string?>();
        foreach (var side in sides)
        {
            var provider = providers.Get(side.ProviderKey);
            var session = await connections.SessionAsync(link.UserId, side.ConnectionId, ct);
            tokens[side.Id] = await provider.GetChangeTokenAsync(session, side.PlaylistId, ct);
            var read = await provider.GetTracksAsync(session, side.PlaylistId, ct);
            tracks[side.Id] = read.GroupBy(t => t.TrackId).ToDictionary(g => g.Key, g => g.First());
            Reconcile(songs, side, read, UtcNow, provider.Capabilities.HasIsrc, out _);
        }
        return (sides, songs, tracks, tokens);
    }

    // First is the song on the first side, Second on the second; the same object when the
    // songs were already put together as one.
    internal sealed record Pair(Song First, Song Second, RemoteTrack FirstTrack, RemoteTrack SecondTrack, int Score);

    // Pairs worth a look before the first sync: songs taken as the same but written differently
    // ("(1995 Version)" and "- 1995 The Master Version"), and songs on one side only that come
    // close to one on the other side only, or share its name and artists (a remix and the album
    // version).
    internal static List<Pair> FindPairs(List<Song> songs, LinkSide first, LinkSide second,
        IReadOnlyDictionary<string, RemoteTrack> firstTracks, IReadOnlyDictionary<string, RemoteTrack> secondTracks)
    {
        var pairs = new List<Pair>();
        RemoteTrack? On(Song s, LinkSide side, IReadOnlyDictionary<string, RemoteTrack> tracks) =>
            s.Items.FirstOrDefault(i => i.SideId == side.Id && i.Present) is { TrackId: { } id } && tracks.TryGetValue(id, out var t) ? t : null;

        foreach (var song in songs)
        {
            if (On(song, first, firstTracks) is not { } a || On(song, second, secondTracks) is not { } b)
                continue;
            if (song.Items.Any(i => i.Match == MatchKind.Isrc) || TrackText.TitleKey(a.Title) == TrackText.TitleKey(b.Title))
                continue;
            pairs.Add(new Pair(song, song, a, b, song.Items.Min(i => i.Confidence)));
        }

        var onlyFirst = songs.Where(s => On(s, first, firstTracks) is not null && On(s, second, secondTracks) is null).ToList();
        var onlySecond = songs.Where(s => On(s, second, secondTracks) is not null && On(s, first, firstTracks) is null).ToList();
        var close = (from a in onlyFirst
                     from b in onlySecond
                     let track = On(b, second, secondTracks)!
                     let score = TrackMatcher.Score(Query(a), track)
                     where score >= TrackMatcher.LowConfidence || TrackMatcher.NameScore(Query(a), track) >= TrackMatcher.Confident
                     orderby score descending
                     select (a, b, score)).ToList();
        var used = new HashSet<Song>();
        foreach (var (a, b, score) in close)
        {
            if (!used.Add(a)) continue;
            if (!used.Add(b)) { used.Remove(a); continue; }
            pairs.Add(new Pair(a, b, On(a, first, firstTracks)!, On(b, second, secondTracks)!, score));
        }
        return pairs;
    }

    // One song per pair; with a version chosen, the other side's entry is marked to be swapped.
    internal static void ApplyPairs(List<Song> songs, IEnumerable<Pair> pairs, LinkSide first, LinkSide second, IReadOnlyList<PairChoice> choices)
    {
        foreach (var pair in pairs)
        {
            var keep = choices.FirstOrDefault(c => c.FirstTrackId == pair.FirstTrack.TrackId && c.SecondTrackId == pair.SecondTrack.TrackId)?.Keep ?? KeepVersion.Both;
            var song = pair.First;
            var secondItem = pair.Second.Items.First(i => i.SideId == second.Id && i.Present);
            if (pair.Second != song)
            {
                pair.Second.Items.Remove(secondItem);
                song.Items.Add(secondItem);
                songs.Remove(pair.Second);
            }
            var firstItem = song.Items.First(i => i.SideId == first.Id && i.Present);
            // Confirmed by the user: both entries count as theirs.
            foreach (var item in new[] { firstItem, secondItem })
            {
                item.Match = MatchKind.Manual;
                item.Confidence = 100;
            }
            if (keep == KeepVersion.First)
            {
                SetVersion(song, pair.FirstTrack, first.Id);
                secondItem.Replace = true;
            }
            else if (keep == KeepVersion.Second)
            {
                SetVersion(song, pair.SecondTrack, second.Id);
                firstItem.Replace = true;
            }
        }
    }

    // The song is now this track's version: searches on the other sides look for it.
    private static void SetVersion(Song song, RemoteTrack track, int sideId)
    {
        song.Title = Limit(track.Title);
        song.Artist = Limit(track.Artist);
        song.Album = track.Album is null ? null : Limit(track.Album);
        song.DurationMs = track.DurationMs;
        song.Isrc = track.Isrc;
        song.OriginSideId = sideId;
    }

    // After the first sync: keep the version on this side, and swap the other sides' entries
    // for it at the next sync.
    public async Task UseVersionAsync(string userId, int songId, int sideId, CancellationToken ct)
    {
        await using var db0 = await dbFactory.CreateDbContextAsync(ct);
        var linkId = await db0.Songs.Where(s => s.Id == songId && s.Link!.UserId == userId).Select(s => (int?)s.LinkId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        await WithLinkAsync(linkId, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var (song, side) = await LoadSongAsync(db, userId, songId, sideId, ct);
            var item = song.Items.FirstOrDefault(i => i.SideId == side.Id && i.Present && i.TrackId is not null)
                ?? throw new InputException("That version isn't in the playlist any more.");
            var provider = providers.Get(side.ProviderKey);
            var session = await connections.SessionAsync(userId, side.ConnectionId, ct);
            var track = await provider.GetTrackAsync(session, item.TrackId!, ct)
                ?? new RemoteTrack(item.TrackId!, item.ItemId, item.Title ?? song.Title, item.Artist ?? song.Artist);
            SetVersion(song, track, side.Id);
            item.Replace = false;
            foreach (var other in song.Items.Where(i => i.SideId != side.Id && i.Present))
                other.Replace = true;
            var link = await db.Links.FirstAsync(l => l.Id == song.LinkId, ct);
            link.NextCheckAt = null;
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        Wake();
    }

    public sealed record Candidate(RemoteTrack Track, int Score, string Url);

    // Search results for a song on a side, best first, to pick a better match from.
    public async Task<IReadOnlyList<Candidate>> CandidatesAsync(string userId, int songId, int sideId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (song, side) = await LoadSongAsync(db, userId, songId, sideId, ct);
        var provider = providers.Get(side.ProviderKey);
        var session = await connections.SessionAsync(userId, side.ConnectionId, ct);
        var query = Query(song);
        var results = await provider.SearchAsync(session, query, ct);
        return results.Select(r => new Candidate(r, TrackMatcher.Score(query, r), provider.TrackUrl(r.TrackId)))
            .OrderByDescending(c => c.Score).Take(8).ToList();
    }

    // Puts another track in place of a song's match on a side: from a candidate's id or a link
    // the user pasted. Removes the old entry from the playlist and adds the new one.
    public async Task ReplaceAsync(string userId, int songId, int sideId, string trackIdOrLink, CancellationToken ct)
    {
        await using var db0 = await dbFactory.CreateDbContextAsync(ct);
        var linkId = await db0.Songs.Where(s => s.Id == songId && s.Link!.UserId == userId).Select(s => (int?)s.LinkId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        await WithLinkAsync(linkId, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var (song, side) = await LoadSongAsync(db, userId, songId, sideId, ct);
            var provider = providers.Get(side.ProviderKey);
            var session = await connections.SessionAsync(userId, side.ConnectionId, ct);
            var track = await provider.GetTrackAsync(session, trackIdOrLink, ct)
                ?? throw new InputException("That isn't a {0} song link.", provider.Name);
            var item = song.Items.FirstOrDefault(i => i.SideId == side.Id);
            if (item?.TrackId == track.TrackId && item.Present)
                return 0;
            if (song.State == SongState.Active)
            {
                if (item is { Present: true, TrackId: not null })
                    await provider.RemoveTracksAsync(session, side.PlaylistId, [new RemoteTrack(item.TrackId, item.ItemId, "", "")], ct);
                var added = await provider.AddTracksAsync(session, side.PlaylistId, [track.TrackId], ct);
                track = track with { ItemId = added.FirstOrDefault()?.ItemId };
                Attach(song, side.Id, track, MatchKind.Manual, 100);
            }
            else
            {
                // A removed song keeps the new choice for when it's restored.
                Attach(song, side.Id, track, MatchKind.Manual, 100);
                song.Items.First(i => i.SideId == side.Id).Present = false;
            }
            db.SyncEvents.Add(new SyncEvent { LinkId = song.LinkId, Kind = SyncEventKind.Replaced, SideId = side.Id, SongId = song.Id, SongTitle = song.Title, SongArtist = song.Artist, Detail = Trim($"{track.Artist} – {track.Title}") });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    private static async Task<(Song Song, LinkSide Side)> LoadSongAsync(AppDbContext db, string userId, int songId, int sideId, CancellationToken ct)
    {
        var song = await db.Songs.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == songId && s.Link!.UserId == userId, ct) ?? throw new NotFoundException();
        var side = await db.LinkSides.FirstOrDefaultAsync(s => s.Id == sideId && s.LinkId == song.LinkId, ct) ?? throw new NotFoundException();
        return (song, side);
    }

    public void Wake() => signal.Wake();

    private static string Limit(string s) => s.Length > Song.MaxTextLength ? s[..Song.MaxTextLength] : s;

    private static string Trim(string s) => s.Length > SyncEvent.MaxDetailLength ? s[..SyncEvent.MaxDetailLength] : s;
}

// Many songs vanished from one side in a single read: most likely a problem at the provider or a
// mistake, so the link pauses instead of removing them everywhere.
public sealed class MassRemovalException(int sideId, int count, string message) : Exception(message)
{
    public int SideId { get; } = sideId;
    public int Count { get; } = count;
}

// Lets "Sync now" and new links run right away instead of at the next minute.
public sealed class SyncSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        if (_signal.CurrentCount == 0)
            try { _signal.Release(); } catch (SemaphoreFullException) { }
    }

    public Task WaitAsync(CancellationToken ct) => _signal.WaitAsync(ct);
}
