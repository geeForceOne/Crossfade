using Crossfade.Core.Data;
using Crossfade.Core.Localization;
using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Microsoft.EntityFrameworkCore;

namespace Crossfade.Core.Sync;

public sealed record QuotaView(string ProviderKey, string ProviderName, int Used, int Daily, DateTime ResetsAtUtc)
{
    public int Remaining => Math.Max(0, Daily - Used);
}

// The daily API quota of providers that have one (YouTube: 10,000 units per Google Cloud project,
// shared by every user of this instance). Every call books its units; additions stop while less
// than Reserve is left, so the change checks keep working for the rest of the day.
public sealed class QuotaService(IDbContextFactory<AppDbContext> dbFactory, ProviderRegistry providers, TimeProvider time)
{
    // Kept free for change checks and reads.
    public const int Reserve = 1_000;

    private readonly SemaphoreSlim _lock = new(1, 1);

    public DateOnly Today(IMusicProvider provider) =>
        Regions.LocalToday(time.GetUtcNow().UtcDateTime, provider.Capabilities.QuotaTimeZone);

    public async Task<int> UsedAsync(IMusicProvider provider, CancellationToken ct = default)
    {
        var day = Today(provider);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.QuotaUsage.Where(q => q.ProviderKey == provider.Key && q.Day == day).Select(q => q.Units).FirstOrDefaultAsync(ct);
    }

    // Books units if they fit in today's quota; false when they don't (nothing is booked then).
    public async Task<bool> TryUseAsync(IMusicProvider provider, int units, CancellationToken ct = default)
    {
        if (provider.Capabilities.DailyQuota is not { } daily || units <= 0)
            return true;
        await _lock.WaitAsync(ct);
        try
        {
            var day = Today(provider);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var row = await db.QuotaUsage.FirstOrDefaultAsync(q => q.ProviderKey == provider.Key && q.Day == day, ct);
            if (row is null)
            {
                row = new QuotaUsage { ProviderKey = provider.Key, Day = day };
                db.QuotaUsage.Add(row);
            }
            if (row.Units + units > daily)
                return false;
            row.Units += units;
            await db.SaveChangesAsync(ct);
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    // How many calls of `cost` units fit today while keeping the reserve.
    public async Task<int> AffordableAsync(IMusicProvider provider, int cost, CancellationToken ct = default)
    {
        if (provider.Capabilities.DailyQuota is not { } daily || cost <= 0)
            return int.MaxValue;
        var left = daily - Reserve - await UsedAsync(provider, ct);
        return Math.Max(0, left / cost);
    }

    // The provider said the quota is used up (another app on the same project, or a count that
    // drifted): nothing more is sent to it today.
    public async Task MarkExhaustedAsync(IMusicProvider provider, CancellationToken ct = default)
    {
        if (provider.Capabilities.DailyQuota is not { } daily)
            return;
        var day = Today(provider);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.QuotaUsage.FirstOrDefaultAsync(q => q.ProviderKey == provider.Key && q.Day == day, ct);
        if (row is null)
            db.QuotaUsage.Add(new QuotaUsage { ProviderKey = provider.Key, Day = day, Units = daily });
        else
            row.Units = daily;
        await db.SaveChangesAsync(ct);
    }

    // When the provider's quota day ends (midnight in its time zone), in UTC.
    public DateTime ResetsAt(IMusicProvider provider)
    {
        var tz = Regions.TimeZone(provider.Capabilities.QuotaTimeZone);
        var next = Today(provider).AddDays(1).ToDateTime(TimeOnly.MinValue);
        return TimeZoneInfo.ConvertTimeToUtc(next, tz);
    }

    public async Task<IReadOnlyList<QuotaView>> AllAsync(CancellationToken ct = default)
    {
        var result = new List<QuotaView>();
        foreach (var p in providers.All.Where(p => p.Capabilities.DailyQuota is not null))
            result.Add(new QuotaView(p.Key, p.Name, await UsedAsync(p, ct), p.Capabilities.DailyQuota!.Value, ResetsAt(p)));
        return result;
    }

    // Minutes between change checks of a provider so that checking `sides` playlists uses at most
    // 40% of its daily quota; never below the configured interval.
    public static int CheckMinutes(IMusicProvider provider, int sides, int configured)
    {
        var c = provider.Capabilities;
        if (c.DailyQuota is not { } daily || c.CheckCost <= 0 || sides <= 0)
            return configured;
        var perDay = daily * 0.4 / (sides * c.CheckCost);
        return Math.Max(configured, (int)Math.Ceiling(1440 / perDay));
    }
}
