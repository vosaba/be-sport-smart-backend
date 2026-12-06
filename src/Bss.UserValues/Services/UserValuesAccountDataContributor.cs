using Bss.Athletes.Abstractions;
using Bss.UserValues.Data;
using Microsoft.EntityFrameworkCore;

namespace Bss.UserValues.Services;

/// <summary>
/// Section "legacyMeasureValues" of "download my data" and account deletion (G4-C2): the old per-account measure values
/// (<c>UserMeasureValue</c>, from before athletes; today's frontend no longer writes them). Export: measure and value;
/// delete: every row of the user (staged; saved with the other sections).
/// </summary>
internal class UserValuesAccountDataContributor(IUserValuesDbContext dbContext) : IAccountDataContributor
{
    public string Section => "legacyMeasureValues";

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct)
    {
        var rows = await dbContext.UserMeasureValues
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        return rows.Select(x => new { measure = x.Name, value = x.Value }).ToArray();
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        var rows = await dbContext.UserMeasureValues.Where(x => x.UserId == userId).ToListAsync(ct);
        foreach (var row in rows)
        {
            dbContext.Delete(row);
        }
    }
}
