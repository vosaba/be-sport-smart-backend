using Bss.Core.Bl.Data;
using Bss.Core.Bl.Events.MeasuresCacheRefreshed;
using Bss.Core.Bl.Models;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Admin.Jobs;

[Job(nameof(MeasuresCacheRefreshJob))]
public class MeasuresCacheRefreshJob(
    IMediator mediator,
    ICoreDbContext dbContext,
    ILogger<MeasuresCacheRefreshJob> logger,
    ILocalCacheCollection<Measure> measureCacheCollection)
    : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        logger.LogTrace("Going to refresh measures cache collections.");

        var measures = await dbContext
            .Measures
            .AsNoTracking()
            .Where(x => x.Disabled == false)
            .ToListAsync(cancellationToken);

        measureCacheCollection.Overwrite(measures);

        await mediator.Publish(new MeasuresCacheRefreshedEvent(), cancellationToken);

        logger.LogTrace("Cache collections refreshed.");
    }
}
