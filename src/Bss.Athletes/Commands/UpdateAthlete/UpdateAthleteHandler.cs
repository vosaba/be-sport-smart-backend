using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.UpdateAthlete;

[Authorize(Roles = "User")]
public class UpdateAthleteHandler(
    IAthletesDbContext dbContext,
    AthleteAccess access,
    AthleteProfileRules rules,
    TimeProvider timeProvider)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<AthleteDto> Handle(UpdateAthleteRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        var profile = rules.Check(request.Name, request.BirthYear, request.BirthMonth, request.Gender, request.Colour, request.Plays, athlete);

        athlete.Update(profile, timeProvider.GetUtcNow().UtcDateTime);
        await dbContext.SaveChangesAsync();

        return AthleteDto.From(athlete);
    }
}
