using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Services;

/// <summary>
/// Ownership for every athlete command: an athlete is loaded only together with the signed-in parent's id. Someone
/// else's athlete (or a made-up id) answers 404, never 403, so other people's ids are not confirmed.
/// </summary>
public class AthleteAccess(IAthletesDbContext dbContext, IUserContext userContext)
{
    public async Task<Athlete> GetOwnedAsync(Guid athleteId, CancellationToken ct = default)
    {
        var parentUserId = userContext.UserId;

        return await dbContext.Athletes
            .Where(x => x.Id == athleteId && x.ParentUserId == parentUserId)
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException<Athlete>(athleteId);
    }
}
