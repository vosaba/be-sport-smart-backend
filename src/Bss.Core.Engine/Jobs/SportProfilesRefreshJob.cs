using Bss.Core.Engine.Services.SportProfiles;
using Bss.Infrastructure.Jobs.Abstractions;

namespace Bss.Core.Engine.Jobs;

/// <summary>
/// Works out what each sport uses (G2-C2, <see cref="ISportProfileService"/>). Triggered at the end of
/// <see cref="ComputationEnginesRefreshJob"/> and after the measure cache is refreshed (MeasuresCacheRefreshedEvent);
/// it queues its own retries while it can't publish. Runs in the local storage: the profiles live in this process.
/// </summary>
[Job(nameof(SportProfilesRefreshJob))]
public class SportProfilesRefreshJob(ISportProfileService sportProfileService) : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
        => await sportProfileService.RefreshAsync(cancellationToken);
}
