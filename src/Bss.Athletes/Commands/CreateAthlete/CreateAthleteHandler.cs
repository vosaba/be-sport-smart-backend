using System.Globalization;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Commands.CreateAthlete;

[Authorize(Roles = "User")]
public class CreateAthleteHandler(
    IAthletesDbContext dbContext,
    IUserContext userContext,
    AthleteProfileRules rules,
    IOptions<AthletesConfiguration> options,
    TimeProvider timeProvider)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    public async Task<AthleteDto> Handle(CreateAthleteRequest request)
    {
        var parentUserId = userContext.UserId;
        var profile = rules.Check(request.Name, request.BirthYear, request.BirthMonth, request.Gender, request.Colour, request.Plays, existing: null);
        var consentVersion = AthleteProfileRules.CheckConsentVersion(request.ConsentVersion);

        var limit = options.Value.MaxAthletesPerParent;
        if (await dbContext.Athletes.CountAsync(x => x.ParentUserId == parentUserId) >= limit)
        {
            throw new OperationException($"A family can have at most {limit} athletes.", AthleteErrorCodes.AthleteLimitReached,
                new Dictionary<string, string> { ["limit"] = limit.ToString(CultureInfo.InvariantCulture) });
        }

        var athlete = new Athlete(parentUserId, profile, consentVersion, timeProvider.GetUtcNow().UtcDateTime);
        dbContext.Push(athlete);
        await dbContext.SaveChangesAsync();

        return AthleteDto.From(athlete);
    }
}
