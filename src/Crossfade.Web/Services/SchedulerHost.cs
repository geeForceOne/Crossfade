using Crossfade.Core.Services;
using Crossfade.Core.Sync;

namespace Crossfade.Web.Services;

// Drives Core's Scheduler: once shortly after start (which catches up whatever was missed while
// the app was down), then at the start of every minute, and right away when a page wakes it
// ("Sync now", starting or resuming a link, a restored song).
public sealed class SchedulerHost(Scheduler scheduler, SyncSignal signal, ILogger<SchedulerHost> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            logger.LogInformation("Scheduler started");
            while (!stoppingToken.IsCancellationRequested)
            {
                await scheduler.RunOnceAsync(stoppingToken);
                var now = DateTime.UtcNow;
                var next = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc).AddMinutes(1).AddSeconds(2);
                await WaitAsync(next - now, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    // Whichever comes first. The loser is cancelled, so a wait that lost doesn't swallow a later wake.
    private async Task WaitAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var timer = Task.Delay(delay, cts.Token);
        var woken = signal.WaitAsync(cts.Token);
        await Task.WhenAny(timer, woken);
        await cts.CancelAsync();
        try { await Task.WhenAll(timer, woken); }
        catch (OperationCanceledException) { stoppingToken.ThrowIfCancellationRequested(); }
    }
}
