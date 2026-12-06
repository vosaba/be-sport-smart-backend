using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.DeleteAthlete;

/// <summary>
/// Deletes an athlete and every value (cascade). Every registered <see cref="IAthleteDeletionGuard"/> runs first, in the
/// same unit of work: a refusal answers 400 with its code and errorData and deletes nothing; changes the guards stage
/// are saved in the same SaveChanges as the delete. Answers 204.
/// </summary>
[Authorize(Roles = "User")]
public class DeleteAthleteHandler(
    IAthletesDbContext dbContext,
    AthleteAccess access,
    IEnumerable<IAthleteDeletionGuard> guards)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Handle(DeleteAthleteRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);

        foreach (var guard in guards)
        {
            var refusal = await guard.BeforeDeleteAsync(athlete, request.CancelOpenCombineDay, CancellationToken.None);
            if (refusal is not null)
            {
                throw new OperationException("The athlete can't be deleted yet.", refusal.Code, refusal.Data);
            }
        }

        dbContext.Delete(athlete);
        await dbContext.SaveChangesAsync();

        return new NoContentResult();
    }
}
