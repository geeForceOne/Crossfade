using Crossfade.Core.Backup;
using Crossfade.Core.Data;
using Crossfade.Core.Email;
using Crossfade.Core.Localization;
using Crossfade.Core.Providers;
using Crossfade.Core.Services;
using Crossfade.Core.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Crossfade.Core;

public static class ServiceCollectionExtensions
{
    // Registers persistence, the music providers and the Core services. The host is responsible
    // for Data Protection (key storage location), Identity, and calling Scheduler.RunOnceAsync
    // every minute and whenever SyncSignal wakes it.
    public static IServiceCollection AddCrossfadeCore(this IServiceCollection services, StoragePaths paths)
    {
        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new Texts());
        services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite($"Data Source={paths.DatabasePath}"));
        services.AddSingleton<EmailSettingsService>();
        services.AddSingleton<EmailSender>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<UserClock>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<Scheduler>();
        services.AddSingleton<AccountRequestService>();
        services.AddSingleton<UserActivityService>();
        services.AddSingleton<WhatsNewService>();
        services.AddSingleton<AdminStatisticsService>();

        // Music services: one HttpClient for all of them, which logs every request. A new service is
        // one more line here.
        services.AddSingleton<ProviderHttpLog>();
        services.AddSingleton(sp => new HttpClient(sp.GetRequiredService<ProviderHttpLog>()) { Timeout = TimeSpan.FromSeconds(30) });
        services.AddSingleton<IMusicProvider, SpotifyProvider>();
        services.AddSingleton<IMusicProvider, YouTubeMusicProvider>();
        services.AddSingleton<ProviderRegistry>();

        services.AddSingleton<QuotaService>();
        services.AddSingleton<AlertService>();
        services.AddSingleton<ConnectionService>();
        services.AddSingleton<SyncSignal>();
        services.AddSingleton<SyncEngine>();
        services.AddSingleton<LinkService>();
        return services;
    }
}
