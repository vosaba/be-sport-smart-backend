using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Commands.SaveAthleteValues;

/// <summary>
/// Saves the parent's own entries (source Home) and answers the latest values. Refuses facility measures (coach
/// results only), UserReadonly measures and the profile's age and gender, each with its own error code.
/// </summary>
[Authorize(Roles = "User")]
public class SaveAthleteValuesHandler(
    IAthletesDbContext dbContext,
    AthleteAccess access,
    IAthleteValueWriter writer,
    AthleteValuesReader reader)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<AthleteValuesResponse> Handle(SaveAthleteValuesRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);

        await writer.WriteAsync(
            athlete,
            (request.Values ?? []).Select(x => new AthleteValueInput(x.Measure ?? string.Empty, x.Value, x.Notation, x.MeasuredOn)),
            ValueSource.Home,
            CancellationToken.None);

        var rows = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => x.AthleteId == athlete.Id)
            .ToListAsync();

        return new AthleteValuesResponse
        {
            AthleteId = athlete.Id,
            Latest = reader.Latest(athlete, rows),
        };
    }
}
