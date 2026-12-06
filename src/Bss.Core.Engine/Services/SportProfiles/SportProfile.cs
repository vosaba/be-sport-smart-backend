namespace Bss.Core.Engine.Services.SportProfiles;

/// <summary>
/// How much one measure moves a sport's score.
/// </summary>
/// <param name="Level">0 not used, 1 a little, 2 some, 3 a lot.</param>
/// <param name="Sensitivity">
/// The mean spread of the score when the measure varies over its typical range (score units). Internal: never
/// returned by the API.
/// </param>
public sealed record MeasureProfile(string Measure, int Level, double Sensitivity);

/// <summary>
/// What a sport (or position) uses (G2-C2): every measure with its level, derived from the formula by
/// <see cref="SportProfiler"/>, never hand-written.
/// </summary>
/// <param name="Computation">The computation profiled; for a group without its own computation, the group key.</param>
/// <param name="Measures">Every profiled measure, in measure order (level 0 included).</param>
/// <param name="CountsMost">"What counts most": the top two used measures (level, then sensitivity, then measure order).</param>
public sealed record SportProfile(string Computation, IReadOnlyList<MeasureProfile> Measures, IReadOnlyList<string> CountsMost)
{
    /// <summary>The used measures (level 1 to 3): by level, highest first, then measure order.</summary>
    public IReadOnlyList<MeasureProfile> Uses { get; } = [.. Measures
        .Select((x, i) => (Measure: x, Order: i))
        .Where(x => x.Measure.Level > 0)
        .OrderByDescending(x => x.Measure.Level)
        .ThenBy(x => x.Order)
        .Select(x => x.Measure)];

    public int LevelOf(string measure) => Measures.FirstOrDefault(x => x.Measure == measure)?.Level ?? 0;
}
