using Bss.Core.Bl.Data;
using Bss.Core.Bl.Models;
using Bss.Identity.Data;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bss.DevSeed.Services;

/// <summary>
/// Runs the seed (find-or-create) once at start, after the start-up jobs have applied the migrations and filled the
/// measure cache. Registered in Development only; does nothing unless DevSeed:Enabled. A failure is logged and the
/// app keeps running.
/// </summary>
internal sealed class DevSeedHostedService(IServiceProvider services, ILogger<DevSeedHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using (var scope = services.CreateScope())
            {
                if (!scope.ServiceProvider.GetRequiredService<DevSeedGate>().IsOpen)
                {
                    return;
                }
            }

            var started = DateTime.UtcNow;
            while (!await IsReadyAsync(stoppingToken))
            {
                if (DateTime.UtcNow - started > GiveUpAfter)
                {
                    logger.LogWarning("Dev seed skipped: the migrations or the measure cache were not ready after {Minutes} minutes.", GiveUpAfter.TotalMinutes);
                    return;
                }

                await Task.Delay(Poll, stoppingToken);
            }

            using (var scope = services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<DevSeedRunner>().RunAsync(reseed: false, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Dev seed failed.");
        }
    }

    private async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            using var scope = services.CreateScope();
            var provider = scope.ServiceProvider;
            var core = (DbContext)provider.GetRequiredService<ICoreDbContext>();
            var identity = (DbContext)provider.GetRequiredService<IIdentityDbContext>();

            return !(await core.Database.GetPendingMigrationsAsync(ct)).Any()
                && !(await identity.Database.GetPendingMigrationsAsync(ct)).Any()
                && !provider.GetRequiredService<ILocalCacheCollection<Measure>>().IsEmpty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The database may still be starting.
            return false;
        }
    }
}
