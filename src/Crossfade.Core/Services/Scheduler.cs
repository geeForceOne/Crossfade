using Crossfade.Core.Backup;
using Crossfade.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Services;

// Everything Crossfade does on its own, run once per tick by the host (every minute, and right
// away after "Sync now"): syncing the links that are due and the automatic backup. Each job works
// out what's due from what's stored, so a tick after downtime catches up, and a job that fails
// doesn't stop the others.
public sealed class Scheduler(SyncEngine sync, BackupService backups, ILogger<Scheduler> logger)
{
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        await RunAsync("playlist sync", () => sync.RunDueAsync(ct));
        await RunAsync("automatic backup", async () => await backups.RunDueAsync(ct) ? 1 : 0);
    }

    private async Task RunAsync(string job, Func<Task<int>> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduled job '{Job}' failed", job);
        }
    }
}
