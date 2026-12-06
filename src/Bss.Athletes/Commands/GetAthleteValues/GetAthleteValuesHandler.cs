using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Commands.GetAthleteValues;

[Authorize(Roles = "User")]
public class GetAthleteValuesHandler(
    IAthletesDbContext dbContext,
    AthleteAccess access,
    AthleteValuesReader reader)
{
    [ProducesResponseType(404)]
    public async Task<AthleteValuesResponse> Handle(GetAthleteValuesRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        var rows = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => x.AthleteId == athlete.Id)
            .ToListAsync();

        return new AthleteValuesResponse
        {
            AthleteId = athlete.Id,
            Latest = reader.Latest(athlete, rows),
            History = request.IncludeHistory ? reader.History(rows) : null,
        };
    }
}
