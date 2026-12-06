using System.Collections.Concurrent;
using System.Linq.Expressions;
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

    /// <summary>
    /// Jobs whose triggers are ignored (a factory that must stay in a state, e.g. before the first sport profiles run).
    /// <see cref="RunAsync"/> still runs them.
    /// </summary>
    public ConcurrentDictionary<Type, bool> Ignored { get; } = new();

    public void Trigger<TJob>() where TJob : IJob
    {
        if (Ignored.ContainsKey(typeof(TJob)))
        {
            return;
        }

        RunAsync(typeof(TJob)).GetAwaiter().GetResult();
    }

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
/// Runs a durable job at once, on the caller's thread, in its own scope (the test default for <see cref="IDurableJobs"/>).
/// No retries; like Hangfire, a failing job doesn't fail the caller: the error is recorded in <see cref="Failures"/>.
/// <see cref="Enqueued"/> keeps each call's job type and method, so tests can check what was queued.
/// </summary>
public sealed class InlineDurableJobs(IServiceProvider rootProvider, ILogger<InlineDurableJobs> logger) : IDurableJobs
{
    private readonly ConcurrentQueue<JobFailure> _failures = new();
    private readonly ConcurrentQueue<string> _enqueued = new();

    public IReadOnlyCollection<JobFailure> Failures => _failures;

    /// <summary>"JobType.Method" per call, in order.</summary>
    public IReadOnlyCollection<string> Enqueued => _enqueued;

    public string Enqueue<TJob>(Expression<Func<TJob, Task>> methodCall)
    {
        var name = $"{typeof(TJob).Name}.{(methodCall.Body as MethodCallExpression)?.Method.Name}";
        _enqueued.Enqueue(name);

        try
        {
            using var scope = rootProvider.CreateScope();
            var job = ActivatorUtilities.GetServiceOrCreateInstance<TJob>(scope.ServiceProvider);
            methodCall.Compile()(job).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Durable job {Job} failed.", name);
            _failures.Enqueue(new JobFailure(name, ex));
        }

        return Guid.NewGuid().ToString("N");
    }
}

/// <summary>
/// Replaces Hangfire's recurring job manager, so the app registers and triggers no background jobs
/// at startup. The test factory runs the startup jobs itself, in order (see <see cref="BssAppFactory"/>).
/// </summary>
public sealed class NoBackgroundJobsRecurringJobManager : IDurableRecurringJobManager
{
    public IReadOnlyCollection<string> GetRecurringJobIds() => [];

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
