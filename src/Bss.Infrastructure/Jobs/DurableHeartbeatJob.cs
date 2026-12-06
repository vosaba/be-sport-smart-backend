using Bss.Infrastructure.Jobs.Abstractions;
using Microsoft.Extensions.Logging;

namespace Bss.Infrastructure.Jobs;

/// <summary>
/// A durable cron job that only logs one line: it shows on <c>/JobsDashboardDurable</c> that the durable server runs
/// and keeps its schedule and history across restarts (and, on a plan that sleeps, when it didn't run).
/// </summary>
[Job(nameof(DurableHeartbeatJob))]
public class DurableHeartbeatJob(ILogger<DurableHeartbeatJob> logger, TimeProvider timeProvider) : IJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Durable jobs heartbeat at {UtcNow:O}.", timeProvider.GetUtcNow());
        return Task.CompletedTask;
    }
}
