using Bss.Core.Engine.Jobs;
using Bss.Infrastructure.Jobs.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Services.SportProfiles;

/// <summary>Runs <see cref="SportProfilesRefreshJob"/> again after a wait (one pending retry at a time).</summary>
public interface ISportProfilesRetryScheduler
{
    /// <summary>Triggers the job after <paramref name="delay"/>, replacing a retry that is still pending.</summary>
    void Schedule(TimeSpan delay);

    /// <summary>Drops a pending retry (a run published).</summary>
    void Cancel();
}

/// <summary>
/// A timer in this process (the job runs in the local, in-memory storage: the profiles it publishes live in this
/// process's memory, so a retry in another process would be no use).
/// </summary>
internal sealed class SportProfilesRetryScheduler(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<SportProfilesRetryScheduler> logger)
    : ISportProfilesRetryScheduler, IDisposable
{
    private readonly object _lock = new();
    private ITimer? _timer;
    private long _generation;

    public void Schedule(TimeSpan delay)
    {
        lock (_lock)
        {
            _timer?.Dispose();
            var generation = ++_generation;
            _timer = timeProvider.CreateTimer(_ => Fire(generation), null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            _generation++;
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Dispose() => Cancel();

    private void Fire(long generation)
    {
        lock (_lock)
        {
            if (generation != _generation)
            {
                return; // replaced or cancelled meanwhile
            }

            _timer?.Dispose();
            _timer = null;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<IJobRunner>().Trigger<SportProfilesRefreshJob>();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sport profiles: the retry could not be queued.");
        }
    }
}
