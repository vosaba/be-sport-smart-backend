using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Notifications.Services;
using Hangfire;

namespace Bss.Notifications.Jobs;

/// <summary>
/// Durable, every minute (<c>Jobs:CronJobs</c>): sends due outbox emails. Hangfire doesn't retry it: each email has
/// its own retries in the outbox (1, 5, 30 minutes, then Failed), and the next run comes a minute later anyway.
/// </summary>
[Job(nameof(EmailDispatchJob))]
[AutomaticRetry(Attempts = 0)]
public sealed class EmailDispatchJob(EmailDispatcher dispatcher) : IJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken) => dispatcher.DispatchDueAsync(cancellationToken);
}
