using System.Collections.Concurrent;
using Bss.Infrastructure.Jobs.Abstractions;
using Hangfire;
using Hangfire.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Runs a triggered job at once, on the caller's thread, instead of queueing it in Hangfire.
/// In the app, jobs triggered by events (e.g. the engine refresh after the computation cache refresh)
/// run later in the background; in tests they must be done before the next line runs.
/// Like Hangfire, a failing job doesn't fail the code that triggered it: the error is recorded.
/// </summary>
public sealed class InlineJobRunner(IServiceProvider rootProvider, ILogger<InlineJobRunner> logger) : IJobRunner
{
    private readonly ConcurrentQueue<JobFailure> _failures = new();

    public IReadOnlyCollection<JobFailure> Failures => _failures;

    public void Trigger<TJob>() where TJob : IJob
        => RunAsync(typeof(TJob)).GetAwaiter().GetResult();

    public async Task RunAsync(Type jobType)
    {
        try
        {
            using var scope = rootProvider.CreateScope();
            var job = (IJob)scope.ServiceProvider.GetRequiredService(jobType);
            await job.ExecuteAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {Job} failed.", jobType.Name);
            _failures.Enqueue(new JobFailure(jobType.Name, ex));
        }
    }
}

public sealed record JobFailure(string Job, Exception Error)
{
    public override string ToString() => $"{Job}: {Error.GetType().Name}: {Error.Message}";
}

/// <summary>
/// Replaces Hangfire's recurring job manager, so the app registers and triggers no background jobs
/// at startup. The test factory runs the startup jobs itself, in order (see <see cref="BssAppFactory"/>).
/// </summary>
public sealed class NoBackgroundJobsRecurringJobManager : IRecurringJobManager
{
    public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
    {
    }

    public void Trigger(string recurringJobId)
    {
    }

    public void RemoveIfExists(string recurringJobId)
    {
    }
}
