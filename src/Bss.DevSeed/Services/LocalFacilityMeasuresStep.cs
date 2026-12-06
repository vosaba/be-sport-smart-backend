using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.DevSeed.Configuration;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.DevSeed.Services;

/// <summary>
/// LOCAL ONLY: marks the coach-measured tests (<see cref="DevSeedConfiguration.FacilityMeasures"/>: shuttle_run,
/// throw, kick) as <see cref="MeasureAvailability.Facility"/> in the local database and reloads the measure cache.
///
/// Why not a migration: migrations run at every start, production included (RunMigrationsJob), and production must
/// keep these measures as they are until the release. This step runs only inside the dev seed (DevSeed:Enabled and
/// the Development environment), which production never has. At the release the same change is made in production
/// with the admin UpdateMeasure command (availability 8), with Leonid's yes.
/// </summary>
public sealed class LocalFacilityMeasuresStep(
    ICoreDbContext dbContext,
    ILocalCacheCollection<Measure> measureCache,
    IOptions<DevSeedConfiguration> options,
    ILogger<LocalFacilityMeasuresStep> logger)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var names = options.Value.FacilityMeasures;
        var measures = await dbContext.Measures.Where(x => names.Contains(x.Name)).ToListAsync(ct);

        var changed = 0;
        foreach (var measure in measures.Where(x => x.Availability != MeasureAvailability.Facility))
        {
            measure.Update(measure.Name, measure.Type, measure.MinValue, measure.MaxValue, MeasureAvailability.Facility,
                measure.Options, measure.Disabled, measure.Order);
            changed++;
        }

        if (changed > 0)
        {
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Dev seed: marked {Count} measures as Facility in the local database.", changed);
        }

        // Same as MeasuresCacheRefreshJob, at once: the seed's own value checks read the cache next.
        measureCache.Overwrite(await dbContext.Measures.AsNoTracking().Where(x => !x.Disabled).ToListAsync(ct));
        return changed;
    }
}
