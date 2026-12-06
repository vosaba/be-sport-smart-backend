using Bss.Athletes.Abstractions;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.ComputationEvaluation;
using Bss.Core.Engine.Services.MeasurePoints;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Services;

/// <summary>
/// The evaluation behind EvaluateAthlete (and G5's parity check, G6's shared link). Inputs: the profile (age floored
/// to the half year, gender) and the latest stored row of every measure, home and coach, with no availability filter
/// (a facility measure is not "measurable by a parent", but a coach's value counts). A latest row that is a notation
/// leaves the measure missing. The same evaluation path as the stateless command for a signed-in user.
/// </summary>
internal class AthleteEvaluationService(
    IAthletesDbContext dbContext,
    ILocalCacheCollection<Measure> measureCache,
    IMeasureValueService measureValueService,
    IComputationEvaluationService computationEvaluationService,
    IMeasurePointsService measurePointsService,
    ProfileMeasures profileMeasures,
    IOptions<AthletesConfiguration> options,
    ILogger<AthleteEvaluationService> logger)
    : IAthleteEvaluationService
{
    public async Task<AthleteEvaluation> EvaluateAsync(Athlete athlete, CancellationToken ct)
    {
        var rows = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => x.AthleteId == athlete.Id)
            .ToListAsync(ct);

        var today = profileMeasures.Today;
        var warnings = new List<string>();
        var values = new List<MeasureValue>();

        foreach (var row in LatestValues.Of(rows).Values.Where(x => x.HasValue))
        {
            if (profileMeasures.IsProfileMeasure(row.MeasureName))
            {
                continue;
            }

            var measure = measureCache.Get(x => x.Name == row.MeasureName);
            if (measure is null || measure.Disabled)
            {
                continue;
            }

            try
            {
                measureValueService.EnsureValid(measure, row.Value!);
                values.Add(new MeasureValue(measure.Name, measure.Type, row.Value!));
            }
            catch (OperationException)
            {
                // A stored value that the measure's rules no longer accept (its config changed) counts as missing.
                logger.LogWarning("A stored value of measure {Measure} no longer passes its rules; left out.", measure.Name);
            }
        }

        var age = profileMeasures.AgeForFormulas(athlete, today);
        if (age is not null)
        {
            values.Add(new MeasureValue(profileMeasures.AgeMeasureName, MeasureType.Number, age));
        }
        else
        {
            warnings.Add(ProfileWarnings.AgeOutOfRange);
        }

        var genderMeasure = profileMeasures.GenderMeasure;
        if (genderMeasure is not null && profileMeasures.GenderOptions.Contains(athlete.Gender))
        {
            values.Add(new MeasureValue(genderMeasure.Name, genderMeasure.Type, athlete.Gender));
        }

        var sports = await computationEvaluationService.EvaluateAsync(ComputationType.Sport, isSignedIn: true, values);
        var metrics = await computationEvaluationService.EvaluateAsync(ComputationType.Metric, isSignedIn: true, values, options.Value.Metrics);

        var filled = LatestValues.Of(rows).Values
            .Where(x => x.HasValue)
            .Select(x => x.MeasureName)
            .Concat([profileMeasures.AgeMeasureName, profileMeasures.GenderMeasureName]);

        return new AthleteEvaluation(sports, metrics, measurePointsService.GetSharpness(filled), warnings);
    }
}
