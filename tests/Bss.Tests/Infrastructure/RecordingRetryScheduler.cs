using System.Collections.Concurrent;
using Bss.Core.Engine.Services.SportProfiles;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Stands in for the sport profiles retry timer: records each call and never fires, so a test runs the retry itself
/// (<c>factory.Jobs.RunAsync(typeof(SportProfilesRefreshJob))</c>) and no retry runs in the background of other tests.
/// </summary>
public sealed class RecordingRetryScheduler : ISportProfilesRetryScheduler
{
    private readonly ConcurrentQueue<string> _calls = new();

    /// <summary>"schedule 30s", "cancel", in call order.</summary>
    public IReadOnlyCollection<string> Calls => _calls;

    /// <summary>The wait of the retry still pending; null when none is.</summary>
    public TimeSpan? Pending { get; private set; }

    public void Schedule(TimeSpan delay)
    {
        _calls.Enqueue($"schedule {delay.TotalSeconds}s");
        Pending = delay;
    }

    public void Cancel()
    {
        _calls.Enqueue("cancel");
        Pending = null;
    }
}
