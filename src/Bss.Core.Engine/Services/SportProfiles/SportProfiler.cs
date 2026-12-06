using System.Globalization;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Configuration;
using Bss.Core.Engine.Services.MeasureValues;

namespace Bss.Core.Engine.Services.SportProfiles;

/// <summary>
/// Works out what a sport uses from its formula (G2-C2), by measuring how much the score moves when one measure
/// changes. It works for any formula shape (measures read directly, through metrics or scores, through tables) and
/// needs nothing from the formula but its results.
///
/// For each reference athlete R (<see cref="ReferenceAthletes"/>) and measure M:
/// - number: R[M] − 2σ, − σ, 0, + σ, + 2σ (σ = R's spread for M), clamped to M's min and max when it has them, and to
///   the nearest of its options when it has number options (age: half years from 8 to 18);
/// - text: every option; boolean: true and false;
/// - spread(R, M) = max − min of the finite results (the baseline included).
/// sensitivity(M) = the mean spread over the reference athletes whose baseline evaluates (the others are skipped).
/// Level from ratio = sensitivity / the sport's largest sensitivity (0 everywhere when that is 0): see
/// <see cref="SportProfileConfiguration"/>. A required measure (what evaluation checks) is at least 1.
/// </summary>
public static class SportProfiler
{
    /// <summary>
    /// Profiles one computation. Null when no reference athlete's baseline evaluates (the sport can't be profiled).
    /// </summary>
    /// <param name="measures">The measures to profile, in measure order (facility measures included).</param>
    /// <param name="requires">The computation's required measures (at least level 1).</param>
    /// <param name="evaluate">The computation's result for these values; NaN (or any non-finite number) when it fails.</param>
    public static async Task<SportProfile?> ProfileAsync(
        string computation,
        IReadOnlyList<Measure> measures,
        IReadOnlyCollection<string> requires,
        IReadOnlyList<ReferenceAthlete> athletes,
        Func<MeasureValue[], Task<double>> evaluate,
        SportProfileConfiguration thresholds,
        CancellationToken cancellationToken = default)
    {
        var spreads = measures.ToDictionary(x => x.Name, _ => new List<double>(), StringComparer.Ordinal);
        var profiled = 0;

        foreach (var athlete in athletes)
        {
            var baseline = Baseline(athlete, measures);
            var baselineResult = await evaluate([.. baseline.Values]);
            if (!double.IsFinite(baselineResult))
            {
                continue;
            }

            profiled++;

            foreach (var measure in measures)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var low = baselineResult;
                var high = baselineResult;

                if (baseline.TryGetValue(measure.Name, out var current))
                {
                    foreach (var value in Variations(measure, athlete).Where(x => x != current.Value))
                    {
                        var values = baseline.Values.Select(x => x.Name == measure.Name ? x with { Value = value } : x).ToArray();
                        var result = await evaluate(values);
                        if (double.IsFinite(result))
                        {
                            low = Math.Min(low, result);
                            high = Math.Max(high, result);
                        }
                    }
                }

                spreads[measure.Name].Add(high - low);
            }
        }

        if (profiled == 0)
        {
            return null;
        }

        var sensitivities = measures.Select(x => (Measure: x.Name, Sensitivity: spreads[x.Name].Average())).ToList();
        return Build(computation, sensitivities, requires, thresholds);
    }

    /// <summary>
    /// A group without its own computation: per measure, the largest level and the largest sensitivity over its
    /// positions (the positions' required measures are already at least 1).
    /// </summary>
    public static SportProfile Group(
        string key,
        IReadOnlyCollection<SportProfile> positions,
        IReadOnlyList<string> measureOrder,
        IReadOnlySet<string>? notCounted = null)
    {
        var names = positions
            .SelectMany(x => x.Measures.Select(m => m.Measure))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => OrderOf(measureOrder, x))
            .ThenBy(x => x, StringComparer.Ordinal);

        var measures = names
            .Select(name =>
            {
                var all = positions.SelectMany(x => x.Measures).Where(x => x.Measure == name).ToList();
                return new MeasureProfile(name, all.Max(x => x.Level), all.Max(x => x.Sensitivity));
            })
            .ToList();

        return new SportProfile(key, measures, CountsMost(measures, notCounted));
    }

    /// <summary>The level of a ratio (sensitivity / the sport's largest sensitivity).</summary>
    public static int Level(double ratio, SportProfileConfiguration thresholds)
        => ratio >= thresholds.ALotRatio ? 3
        : ratio >= thresholds.SomeRatio ? 2
        : ratio >= thresholds.ALittleRatio ? 1
        : 0;

    /// <summary>
    /// The top two used measures: by level, then sensitivity, then the given (measure) order. Measures in
    /// <paramref name="notCounted"/> (the profile's age and gender) keep their level but are never named here.
    /// </summary>
    public static IReadOnlyList<string> CountsMost(IReadOnlyList<MeasureProfile> measuresInOrder, IReadOnlySet<string>? notCounted = null)
        => [.. measuresInOrder
            .Select((x, i) => (Measure: x, Order: i))
            .Where(x => x.Measure.Level > 0 && notCounted?.Contains(x.Measure.Measure) != true)
            .OrderByDescending(x => x.Measure.Level)
            .ThenByDescending(x => x.Measure.Sensitivity)
            .ThenBy(x => x.Order)
            .Take(2)
            .Select(x => x.Measure.Measure)];

    /// <summary>
    /// The reference athlete's values, one per measure that can have one (a number measure without a reference value
    /// and without a range, or a text measure without options, is left out).
    /// </summary>
    public static Dictionary<string, MeasureValue> Baseline(ReferenceAthlete athlete, IReadOnlyList<Measure> measures)
    {
        var values = new Dictionary<string, MeasureValue>(StringComparer.Ordinal);
        foreach (var measure in measures)
        {
            var value = measure.Type switch
            {
                MeasureType.Number => Reference(measure, athlete) is { } reference ? Format(Fit(measure, reference.Value)) : null,
                MeasureType.String => measure.Options.FirstOrDefault(x => string.Equals(x, athlete.Gender, StringComparison.OrdinalIgnoreCase))
                    ?? measure.Options.FirstOrDefault(),
                MeasureType.Boolean => "false",
                _ => null,
            };

            if (value is not null)
            {
                values[measure.Name] = new MeasureValue(measure.Name, measure.Type, value);
            }
        }

        return values;
    }

    /// <summary>The values a measure is tried with for this athlete (the baseline among them).</summary>
    public static IReadOnlyList<string> Variations(Measure measure, ReferenceAthlete athlete)
    {
        switch (measure.Type)
        {
            case MeasureType.Number:
                if (Reference(measure, athlete) is not { } reference)
                {
                    return [];
                }

                return [.. new[] { -2, -1, 0, 1, 2 }
                    .Select(k => Format(Fit(measure, reference.Value + k * reference.Spread)))
                    .Distinct()];
            case MeasureType.String:
                return measure.Options;
            case MeasureType.Boolean:
                return ["true", "false"];
            default:
                return [];
        }
    }

    /// <summary>
    /// A number measure's reference value and spread for this athlete: the athlete's own; else the midpoint of the
    /// measure's min and max with an eighth of that range; else none (the measure is left out).
    /// </summary>
    public static ReferenceValue? Reference(Measure measure, ReferenceAthlete athlete)
    {
        if (athlete.Numbers.TryGetValue(measure.Name, out var own))
        {
            return own;
        }

        if (measure is { MinValue: { } min, MaxValue: { } max } && max >= min)
        {
            return new ReferenceValue((min + max) / 2, (max - min) / 8);
        }

        return null;
    }

    private static SportProfile Build(
        string computation,
        IReadOnlyList<(string Measure, double Sensitivity)> sensitivities,
        IReadOnlyCollection<string> requires,
        SportProfileConfiguration thresholds)
    {
        var max = sensitivities.Count > 0 ? sensitivities.Max(x => x.Sensitivity) : 0;

        var measures = sensitivities
            .Select(x =>
            {
                var level = max > 0 ? Level(x.Sensitivity / max, thresholds) : 0;
                if (requires.Contains(x.Measure))
                {
                    level = Math.Max(level, 1);
                }

                return new MeasureProfile(x.Measure, level, x.Sensitivity);
            })
            .ToList();

        return new SportProfile(computation, measures, CountsMost(measures, thresholds.EffectiveProfileMeasures));
    }

    /// <summary>Clamped to the measure's min and max; with number options, the nearest option (ties: the lower).</summary>
    private static double Fit(Measure measure, double value)
    {
        if (measure.MinValue is { } min)
        {
            value = Math.Max(value, min);
        }

        if (measure.MaxValue is { } max)
        {
            value = Math.Min(value, max);
        }

        var options = NumberOptions(measure);
        if (options.Length > 0)
        {
            value = options.MinBy(x => (Math.Abs(x - value), x));
        }

        return value;
    }

    private static double[] NumberOptions(Measure measure)
        => [.. measure.Options
            .Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (double?)v : null)
            .OfType<double>()];

    private static string Format(double value) => Math.Round(value, 6).ToString("R", CultureInfo.InvariantCulture);

    private static int OrderOf(IReadOnlyList<string> order, string name)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == name)
            {
                return i;
            }
        }

        return int.MaxValue;
    }
}
