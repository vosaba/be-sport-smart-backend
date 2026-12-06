using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Services;

/// <summary>
/// Section "shareLinks" of "download my data" and account deletion (G6-C5). Export: every link of the parent's
/// athletes, on or turned off, with the athlete's id and its dates; never the code or its hash. Delete: removes them
/// (they would also go with the athletes, by cascade). Runs before the athletes section (Order 0). Idempotent.
/// </summary>
internal sealed class ShareLinksAccountDataContributor(IAthletesDbContext dbContext) : IAccountDataContributor
{
    public string Section => "shareLinks";

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct)
    {
        var links = await dbContext.AthleteShareLinks
            .AsNoTracking()
            .Where(x => dbContext.Athletes.Any(a => a.Id == x.AthleteId && a.ParentUserId == userId))
            .OrderBy(x => x.CreatedAt)
            .Select(x => new { x.AthleteId, x.CreatedAt, x.RevokedAt })
            .ToListAsync(ct);

        return links.Select(x => new
        {
            athleteId = x.AthleteId,
            active = x.RevokedAt == null,
            createdAt = x.CreatedAt,
            revokedAt = x.RevokedAt,
        }).ToArray();
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        var links = await dbContext.AthleteShareLinks
            .Where(x => dbContext.Athletes.Any(a => a.Id == x.AthleteId && a.ParentUserId == userId))
            .ToListAsync(ct);

        foreach (var link in links)
        {
            dbContext.Delete(link);
        }

        await dbContext.SaveChangesAsync(ct);
    }
}
