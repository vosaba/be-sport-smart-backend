using System.Linq.Expressions;

namespace Bss.Infrastructure.Jobs.Abstractions;

/// <summary>
/// Fire-and-forget work on the durable job storage (G5-C1). The job runs once, in its own DI scope, on the durable
/// server; it is retried 3 times (after <c>Jobs:Durable:RetryDelaysInSeconds</c>, default 60, 300 and 1800 seconds)
/// and then deleted. A finished job is kept for 1 hour, then removed.
/// <para>
/// <b>No personal data in arguments.</b> Hangfire stores the arguments and shows them on the dashboard. Pass ids or
/// opaque values only (e.g. a Data Protection-protected value with a short lifetime), never an email address, a name,
/// a phone number or a token.
/// </para>
/// </summary>
public interface IDurableJobs
{
    /// <summary>Queues <paramref name="methodCall"/> (e.g. <c>x =&gt; x.SendAsync(id, CancellationToken.None)</c>); returns the job id.</summary>
    string Enqueue<TJob>(Expression<Func<TJob, Task>> methodCall);
}
