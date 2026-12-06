using Bss.Athletes.Abstractions;
using Bss.CombineDay.Data;

namespace Bss.CombineDay.Services;

/// <summary>Fills GetAthletes' <c>latest.openCombineDayRequestOn</c>: the request date of the athlete's open ticket.</summary>
internal sealed class OpenCombineDayLookup(ICombineDayDbContext db) : IOpenCombineDayLookup
{
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> GetOpenRequestDatesAsync(IReadOnlyCollection<Guid> athleteIds, CancellationToken ct)
        => await CombineDayQueries.OpenRequestDatesAsync(db, athleteIds, ct);
}
