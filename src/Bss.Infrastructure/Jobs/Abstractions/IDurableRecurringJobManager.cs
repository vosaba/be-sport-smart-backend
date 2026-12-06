using Hangfire;

namespace Bss.Infrastructure.Jobs.Abstractions;

/// <summary>
/// The recurring job manager of the durable storage. The local one is Hangfire's own <see cref="IRecurringJobManager"/>
/// service. Startup registers the configured jobs with the manager of their <see cref="JobStorageKind"/>;
/// <see cref="IJobRunner.Trigger{TJob}"/> picks the right one, so feature code rarely needs this.
/// </summary>
public interface IDurableRecurringJobManager : IRecurringJobManager
{
    /// <summary>Ids of the recurring jobs kept in the durable storage (to remove the ones no longer configured).</summary>
    IReadOnlyCollection<string> GetRecurringJobIds();
}
