using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.ComputationRequirements;
using Bss.Infrastructure.Shared.Abstractions;

namespace Bss.Core.Engine.Services.MeasurePoints;

/// <summary>
/// Sharpness points: how much each measure sharpens an athlete's card. Every measure a parent's card shows
/// (<see cref="IsPointMeasure"/>: home measures and the facility ones) gets a whole number of points, and the points
/// of all of them add up to exactly 100.
///
/// Default rule (README open question 2): a measure is worth its share of the sport entries that use it. "Use" means
/// the sport's inherited requirements: the measures in its own formula plus those of the metrics it reads
/// (a sport that reads BMI uses height and weight). Shares are rounded with the largest-remainder method; ties go to
/// the measure that comes first (measure order, then name). With no sport using any measure, every measure gets an
/// equal share, rounded the same way.
/// </summary>
public interface IMeasurePointsService
{
    /// <summary>Points per measure name, for every point measure (all of them, whoever asks). Sums to 100.</summary>
    IReadOnlyDictionary<string, int> GetPoints();

    /// <summary>The sum of the points of the given measures (unknown names count 0): 0 to 100.</summary>
    int GetSharpness(IEnumerable<string> measuresWithValue);
}

public class MeasurePointsService(
    ILocalCacheCollection<Measure> measureCache,
    ILocalCacheCollection<Computation> computationCache,
    IComputationRequirementService requirementService)
    : IMeasurePointsService
{
    public const int Total = 100;

    /// <summary>Measures that count for sharpness: shown to a signed-in parent, or measured at a facility.</summary>
    public static bool IsPointMeasure(Measure measure)
        => !measure.Disabled
        && (measure.IsVisibleForUser(isSignedIn: true) || measure.Availability.HasFlag(MeasureAvailability.Facility));

    public IReadOnlyDictionary<string, int> GetPoints()
    {
        var measures = measureCache.GetAll()
            .Where(IsPointMeasure)
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();

        var sports = computationCache.GetAll()
            .Where(x => x.Type == ComputationType.Sport && x.IsExecutableByUser(isSignedIn: true))
            .ToList();

        var uses = measures.ToDictionary(x => x.Name, _ => 0);
        foreach (var sport in sports)
        {
            foreach (var measureName in requirementService.GetMeasureRequirements(sport, inherited: true).Distinct())
            {
                if (uses.ContainsKey(measureName))
                {
                    uses[measureName]++;
                }
            }
        }

        var weights = measures.Select(x => (x.Name, Weight: uses[x.Name])).ToList();
        if (weights.Sum(x => x.Weight) == 0)
        {
            weights = measures.Select(x => (x.Name, Weight: 1)).ToList();
        }

        return LargestRemainder(weights, Total);
    }

    public int GetSharpness(IEnumerable<string> measuresWithValue)
    {
        var points = GetPoints();
        return measuresWithValue
            .Distinct()
            .Sum(x => points.TryGetValue(x, out var p) ? p : 0);
    }

    /// <summary>
    /// Whole-number shares of <paramref name="total"/> in proportion to the weights, adding up to exactly the total:
    /// each share is rounded down, then the points left go one each to the largest remainders; equal remainders go
    /// in the given order. Empty weights give an empty result.
    /// </summary>
    public static IReadOnlyDictionary<string, int> LargestRemainder(IReadOnlyList<(string Name, int Weight)> weights, int total)
    {
        var result = new Dictionary<string, int>();
        var sum = weights.Sum(x => (long)x.Weight);
        if (weights.Count == 0 || sum == 0)
        {
            foreach (var (name, _) in weights)
            {
                result[name] = 0;
            }

            return result;
        }

        // Integer arithmetic: share = weight * total / sum, remainder = (weight * total) mod sum.
        var shares = weights
            .Select((x, index) => (x.Name, Index: index, Floor: (int)(x.Weight * (long)total / sum), Remainder: x.Weight * (long)total % sum))
            .ToList();

        var left = total - shares.Sum(x => x.Floor);
        var bonus = shares
            .OrderByDescending(x => x.Remainder)
            .ThenBy(x => x.Index)
            .Take(left)
            .Select(x => x.Index)
            .ToHashSet();

        foreach (var share in shares)
        {
            result[share.Name] = share.Floor + (bonus.Contains(share.Index) ? 1 : 0);
        }

        return result;
    }
}
