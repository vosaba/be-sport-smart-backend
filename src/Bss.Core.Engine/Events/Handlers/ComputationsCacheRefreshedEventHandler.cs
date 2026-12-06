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

        // Requirements first: the engine refresh triggers the sport profiles job, which reads them (local jobs run
        // one at a time, in the order they are queued).
        jobRunner.Trigger<ComputationMeasureRequirementsRefreshJob>();
        jobRunner.Trigger<ComputationEnginesRefreshJob>();

        logger.LogTrace("ComputationsCacheRefreshed event handled.");
    }
}
