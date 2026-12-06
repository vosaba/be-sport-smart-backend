using Bss.Athletes.Abstractions;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Services;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Commands.GetAthletes;

/// <summary>The signed-in parent's athletes in family order (oldest card first), each with a summary of the latest values.</summary>
[Authorize(Roles = "User")]
public class GetAthletesHandler(
    IAthletesDbContext dbContext,
    IUserContext userContext,
    IOpenCombineDayLookup openCombineDayLookup,
    AthleteValuesReader valuesReader,
    IOptions<AthletesConfiguration> options)
{
    public async Task<GetAthletesResponse> Handle(GetAthletesRequest _)
    {
        var parentUserId = userContext.UserId;
        var config = options.Value;

        var athletes = await dbContext.Athletes
            .AsNoTracking()
            .Where(x => x.ParentUserId == parentUserId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        var ids = athletes.Select(x => x.Id).ToList();
        var rows = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => ids.Contains(x.AthleteId))
            .ToListAsync();
        var openRequests = await openCombineDayLookup.GetOpenRequestDatesAsync(ids, CancellationToken.None);

        return new GetAthletesResponse
        {
            RemeasureAfterDays = config.RemeasureAfterDays,
            Athletes = athletes.Select(athlete =>
            {
                var own = rows.Where(x => x.AthleteId == athlete.Id).ToList();
                var latest = LatestValues.Of(own).Values.Where(x => !string.Equals(x.MeasureName, config.AgeMeasure) && !string.Equals(x.MeasureName, config.GenderMeasure)).ToList();

                return new AthleteSummaryDto
                {
                    Athlete = AthleteDto.From(athlete),
                    Latest = new AthleteLatestSummaryDto
                    {
                        ValuesCount = latest.Count(x => x.HasValue),
                        NotationsCount = latest.Count(x => !x.HasValue),
                        Sharpness = valuesReader.Sharpness(own),
                        LastHeightOn = LatestValues.LastValueOn(own, config.HeightMeasure),
                        OpenCombineDayRequestOn = openRequests.TryGetValue(athlete.Id, out var on) ? on : null,
                    },
                };
            }).ToArray(),
        };
    }
}
