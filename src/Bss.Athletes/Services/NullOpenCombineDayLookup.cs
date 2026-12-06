using Bss.Athletes.Abstractions;

namespace Bss.Athletes.Services;

/// <summary>The default until Combine Day (G5) replaces it: no athlete has an open request.</summary>
internal sealed class NullOpenCombineDayLookup : IOpenCombineDayLookup
{
    public Task<IReadOnlyDictionary<Guid, DateOnly>> GetOpenRequestDatesAsync(IReadOnlyCollection<Guid> athleteIds, CancellationToken ct)
        => Task.FromResult<IReadOnlyDictionary<Guid, DateOnly>>(new Dictionary<Guid, DateOnly>());
}
