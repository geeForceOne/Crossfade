using Crossfade.Core.Data;
using Crossfade.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Crossfade.Core.Services;

// Counts only, never playlist or song names: what the admin sees about each person on the Users page.
public sealed record UserUsage(string UserId, DateTime? LastActiveAt, int Services, int Links, int Songs);

public sealed class AdminStatisticsService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<IReadOnlyDictionary<string, UserUsage>> GetUsageAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var users = await db.Users.AsNoTracking().Select(u => new { u.Id, u.LastActiveAt }).ToListAsync(ct);
        var services = await db.Connections.GroupBy(c => c.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var links = await db.Links.GroupBy(l => l.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var songs = await db.Songs.Where(s => s.State == SongState.Active).GroupBy(s => s.Link!.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return users.ToDictionary(u => u.Id, u => new UserUsage(u.Id, u.LastActiveAt,
            services.GetValueOrDefault(u.Id), links.GetValueOrDefault(u.Id), songs.GetValueOrDefault(u.Id)));
    }
}
