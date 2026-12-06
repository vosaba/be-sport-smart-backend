using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;

namespace Bss.Infrastructure.Jobs.HangfirePlugin;

/// <summary>
/// The filters of the durable storage's server and clients: Hangfire's global filters, except that its default retry
/// rule (10 attempts, kept as Failed) is replaced by 3 retries with configured delays and then Deleted, and finished
/// jobs (Succeeded, Deleted) expire after <see cref="FinishedJobExpiration"/>. Hangfire keeps job arguments until a job
/// expires (24 hours by default), so this keeps even opaque arguments around for as short a time as is useful.
/// A job class or method can still carry its own <c>[AutomaticRetry]</c>, which wins.
/// </summary>
internal static class DurableJobFilters
{
    public const int RetryAttempts = 3;

    public static readonly TimeSpan FinishedJobExpiration = TimeSpan.FromHours(1);

    public static IJobFilterProvider Create(int[] retryDelaysInSeconds)
    {
        var filters = new JobFilterCollection();

        foreach (var filter in GlobalJobFilters.Filters.Where(x => x.Instance is not AutomaticRetryAttribute))
        {
            filters.Add(filter.Instance, filter.Order);
        }

        filters.Add(new AutomaticRetryAttribute
        {
            Attempts = RetryAttempts,
            DelaysInSeconds = retryDelaysInSeconds,
            OnAttemptsExceeded = AttemptsExceededAction.Delete,
        });
        filters.Add(new FinishedJobExpirationFilter(FinishedJobExpiration));

        return new JobFilterProviderCollection(filters, new JobFilterAttributeFilterProvider());
    }

    private sealed class FinishedJobExpirationFilter(TimeSpan expiration) : IApplyStateFilter
    {
        // Hangfire applies the timeout only when the new state is final (Succeeded or Deleted).
        public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
            => context.JobExpirationTimeout = expiration;

        public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
        {
        }
    }
}
