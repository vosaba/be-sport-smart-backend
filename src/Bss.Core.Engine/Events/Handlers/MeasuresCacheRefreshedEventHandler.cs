using Bss.Core.Bl.Events.MeasuresCacheRefreshed;
using Bss.Core.Engine.Jobs;
using Bss.Infrastructure.Jobs.Abstractions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Events.Handlers.MeasuresCacheRefreshed;

/// <summary>Measures changed: sport profiles are worked out again (they profile every measure).</summary>
internal class MeasuresCacheRefreshedEventHandler(
    IJobRunner jobRunner,
    ILogger<MeasuresCacheRefreshedEventHandler> logger)
    : INotificationHandler<MeasuresCacheRefreshedEvent>
{
    public Task Handle(MeasuresCacheRefreshedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogTrace("MeasuresCacheRefreshed event received.");

        // At startup this runs before the computation cache and the engine are loaded: the run finds them empty,
        // publishes nothing and queues a retry; the engine refresh triggers it anyway.
        jobRunner.Trigger<SportProfilesRefreshJob>();

        return Task.CompletedTask;
    }
}
