using Bss.Athletes.Abstractions;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Bss.Athletes.Dto;
using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.Core.Engine.Services.AvailableMeasures;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Commands.GetSharedAthlete;

/// <summary>
/// The read-only link (G6-C5), without signing in: the card and standings data of the one athlete the code points to,
/// evaluated and listed exactly as for the owner (sports, sharpness and warnings from <see cref="IAthleteEvaluationService"/>;
/// the measure list built as for a signed-in parent, facility measures included). Weight (SharedLink:HiddenMeasures)
/// comes back as { measure, hidden: true }.
/// A malformed code (checked before any query), an unknown code and a turned-off link all answer the same 404 with the
/// same body; so does a link whose athlete was deleted (the link went with it). 30 requests a minute per client address
/// (<c>shared-link</c>), then 429. Every answer of the handler carries <c>Cache-Control: no-store</c> and
/// <c>X-Robots-Tag: noindex, nofollow</c>. Nothing about the code or the athlete is logged.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.SharedLink)]
public class GetSharedAthleteHandler(
    AthleteShareLinks links,
    IAthletesDbContext dbContext,
    AthleteValuesReader reader,
    IAthleteEvaluationService evaluationService,
    IAvailableMeasuresService availableMeasures,
    ProfileMeasures profileMeasures,
    IOptions<SharedLinkConfiguration> options,
    SharedLinkHeaders headers)
{
    /// <summary>The key in the 404's message and the logs: fixed, never the code.</summary>
    public const string NotFoundKey = "shared link";

    [ProducesResponseType(typeof(SharedAthleteResponse), 200)]
    [ProducesResponseType(404)]
    [ProducesResponseType(typeof(OperationErrorResult), 429)]
    public async Task<SharedAthleteResponse> Handle(GetSharedAthleteRequest request)
    {
        headers.NoStore();
        headers.NoIndex();

        var athlete = await links.FindAthleteAsync(request.Code, CancellationToken.None)
            ?? throw new NotFoundException(NotFoundKey, "SharedLink");

        var rows = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => x.AthleteId == athlete.Id)
            .ToListAsync();
        var evaluation = await evaluationService.EvaluateAsync(athlete, CancellationToken.None);

        return new SharedAthleteResponse
        {
            Athlete = new SharedAthleteProfileDto
            {
                Name = athlete.Name,
                Age = AgeRule.AgeYears(athlete.BirthYear, athlete.BirthMonth, profileMeasures.Today),
                Gender = athlete.Gender,
                Colour = athlete.Colour,
                Plays = athlete.Plays.Select(x => new AthletePlayDto { Sport = x.Sport, Position = x.Position }).ToArray(),
            },
            Measures = availableMeasures.Get(isSignedIn: true, includeFacility: true),
            Values = Values(athlete, rows),
            Sports = [.. evaluation.Sports],
            Sharpness = evaluation.Sharpness,
            ProfileWarnings = [.. evaluation.ProfileWarnings],
        };
    }

    private SharedValueDto[] Values(Athlete athlete, IReadOnlyCollection<AthleteMeasureValue> rows)
    {
        var hidden = options.Value.HiddenMeasureNames;

        return reader.Latest(athlete, rows)
            .Select(x => hidden.Contains(x.Measure) && x.Source != LatestValueSource.Profile
                ? new SharedValueDto { Measure = x.Measure, Hidden = true }
                : new SharedValueDto
                {
                    Measure = x.Measure,
                    Value = x.Value,
                    Notation = x.Notation,
                    Source = x.Source,
                    MeasuredOn = x.MeasuredOn,
                })
            .ToArray();
    }
}
