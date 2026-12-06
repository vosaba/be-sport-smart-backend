using Bss.Core.Bl.Events.ComputationsCacheRefreshed;
using Bss.Core.Engine.Jobs;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Infrastructure.Jobs.Abstractions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Events.Handlers.ComputationsCacheRefreshed;

internal class ComputationsCacheRefreshedEventHandler(
    IJobRunner jobRunner,
    ISportCatalogService sportCatalogService,
    ILogger<ComputationsCacheRefreshedEventHandler> logger) 
    : INotificationHandler<ComputationsCacheRefreshedEvent>
{
    public async Task Handle(ComputationsCacheRefreshedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogTrace("ComputationsCacheRefreshed event received.");

        // The catalogue is built again from the new cache on its next use (and once more after the requirements job).
        sportCatalogService.Invalidate();

        jobRunner.Trigger<ComputationEnginesRefreshJob>();
        jobRunner.Trigger<ComputationMeasureRequirementsRefreshJob>();

        logger.LogTrace("ComputationsCacheRefreshed event handled.");
    }
}
