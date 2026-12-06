using Bss.Athletes.Dto;
using Bss.Athletes.Models;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.MeasurePoints;
using Bss.Infrastructure.Shared.Abstractions;

namespace Bss.Athletes.Services;

/// <summary>
/// Latest values and history as pages read them. Age and gender are added from the profile with source Profile
/// (computed, never stored) and count as filled for sharpness. Rows of measures that are unknown or disabled now are
/// left out.
/// </summary>
public class AthleteValuesReader(
    ILocalCacheCollection<Measure> measureCache,
    IMeasurePointsService measurePointsService,
    ProfileMeasures profileMeasures)
{
    public LatestValueDto[] Latest(Athlete athlete, IReadOnlyCollection<AthleteMeasureValue> rows)
    {
        var order = MeasureOrder();
        var today = profileMeasures.Today;

        var profile = new List<LatestValueDto>
        {
            new()
            {
                Measure = profileMeasures.AgeMeasureName,
                Value = profileMeasures.DisplayAge(athlete, today),
                Source = LatestValueSource.Profile,
            },
            new()
            {
                Measure = profileMeasures.GenderMeasureName,
                Value = athlete.Gender,
                Source = LatestValueSource.Profile,
            },
        };

        var stored = LatestValues.Of(rows).Values
            .Where(x => order.ContainsKey(x.MeasureName) && !profileMeasures.IsProfileMeasure(x.MeasureName))
            .Select(x => new LatestValueDto
            {
                Measure = x.MeasureName,
                Value = x.Value,
                Notation = x.Notation,
                MeasuredOn = x.MeasuredOn,
                Source = x.Source == ValueSource.Coach ? LatestValueSource.Coach : LatestValueSource.Home,
            });

        return profile
            .Concat(stored)
            .OrderBy(x => order.TryGetValue(x.Measure, out var o) ? o : int.MaxValue)
            .ThenBy(x => x.Measure, StringComparer.Ordinal)
            .ToArray();
    }

    public HistoryValueDto[] History(IReadOnlyCollection<AthleteMeasureValue> rows)
    {
        var order = MeasureOrder();

        return rows
            .Where(x => order.ContainsKey(x.MeasureName))
            .OrderBy(x => order[x.MeasureName])
            .ThenBy(x => x.MeasureName, StringComparer.Ordinal)
            .ThenBy(x => x.MeasuredOn)
            .ThenBy(x => x.CreatedAt)
            .Select(x => new HistoryValueDto
            {
                Measure = x.MeasureName,
                Value = x.Value,
                Notation = x.Notation,
                MeasuredOn = x.MeasuredOn,
                Source = x.Source,
                CreatedAt = x.CreatedAt,
            })
            .ToArray();
    }

    /// <summary>Sharpness from stored rows plus the profile's age and gender (always filled).</summary>
    public int Sharpness(IReadOnlyCollection<AthleteMeasureValue> rows)
        => measurePointsService.GetSharpness(LatestValues.Of(rows).Values
            .Where(x => x.HasValue)
            .Select(x => x.MeasureName)
            .Concat([profileMeasures.AgeMeasureName, profileMeasures.GenderMeasureName]));

    private Dictionary<string, int> MeasureOrder()
        => measureCache.GetAll()
            .Where(x => !x.Disabled)
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select((x, index) => (x.Name, Index: index))
            .ToDictionary(x => x.Name, x => x.Index);
}
