using Bss.Athletes.Models;

namespace Bss.Athletes.Services;

public static class LatestValues
{
    /// <summary>The latest row per measure: newest <c>MeasuredOn</c>, then newest <c>CreatedAt</c>.</summary>
    public static Dictionary<string, AthleteMeasureValue> Of(IEnumerable<AthleteMeasureValue> rows)
        => rows
            .GroupBy(x => x.MeasureName)
            .ToDictionary(
                x => x.Key,
                x => x.OrderByDescending(y => y.MeasuredOn).ThenByDescending(y => y.CreatedAt).First());

    /// <summary>The date of the newest row of a measure that has a value (Not sure and Didn't test rows don't count).</summary>
    public static DateOnly? LastValueOn(IEnumerable<AthleteMeasureValue> rows, string measureName)
        => rows
            .Where(x => x.MeasureName == measureName && x.HasValue)
            .Select(x => (DateOnly?)x.MeasuredOn)
            .Max();
}
