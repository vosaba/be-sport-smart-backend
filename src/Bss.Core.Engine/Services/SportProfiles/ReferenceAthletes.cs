namespace Bss.Core.Engine.Services.SportProfiles;

/// <summary>A typical value of a number measure for a reference athlete, and its typical spread (one standard deviation).</summary>
public sealed record ReferenceValue(double Value, double Spread);

/// <param name="Name">For logs only.</param>
/// <param name="Gender">The gender option this athlete takes (a text measure that offers it gets it; see <see cref="SportProfiler"/>).</param>
/// <param name="Numbers">Number measures by name: a typical value and the spread between children of that age.</param>
public sealed record ReferenceAthlete(string Name, string Gender, IReadOnlyDictionary<string, ReferenceValue> Numbers);

/// <summary>
/// Three made-up reference athletes (G2-C2): a girl of 9, a girl of 11 and a boy of 14. Not user data: typical values
/// for children of those ages, rounded, from general growth and fitness norms; spreads are one standard deviation
/// between children of the same age and gender. Sport profiles vary each measure around these values by its spread,
/// so a measure's weight in a formula is judged by how much children really differ in it, not by its size or unit.
///
/// Age varies by an explicit 1 year (its spread within one age is zero), on the half-year values evaluation uses.
/// Text measures take their first option, except the gender option; a number measure missing here takes the midpoint
/// of its min and max with a spread of an eighth of that range, or is left out when it has no range.
/// </summary>
public static class ReferenceAthletes
{
    public static readonly ReferenceAthlete GirlOf9 = new("girl 9", "Female", new Dictionary<string, ReferenceValue>
    {
        ["age"] = new(9, 1),
        ["height"] = new(133, 6),
        ["weight"] = new(29, 5),
        ["wing_span"] = new(132, 7),
        ["resting_hr"] = new(86, 10),
        ["long_jump"] = new(118, 20),
        ["shuttle_run"] = new(13.8, 1.0),
        ["throw"] = new(10.2, 1.6),
        ["kick"] = new(11, 1.8),
    });

    public static readonly ReferenceAthlete GirlOf11 = new("girl 11", "Female", new Dictionary<string, ReferenceValue>
    {
        ["age"] = new(11, 1),
        ["height"] = new(145, 7),
        ["weight"] = new(38, 7),
        ["wing_span"] = new(144, 8),
        ["resting_hr"] = new(82, 10),
        ["long_jump"] = new(130, 20),
        ["shuttle_run"] = new(13, 1.0),
        ["throw"] = new(11.5, 1.7),
        ["kick"] = new(12.6, 1.9),
    });

    public static readonly ReferenceAthlete BoyOf14 = new("boy 14", "Male", new Dictionary<string, ReferenceValue>
    {
        ["age"] = new(14, 1),
        ["height"] = new(164, 8),
        ["weight"] = new(54, 9),
        ["wing_span"] = new(166, 9),
        ["resting_hr"] = new(74, 10),
        ["long_jump"] = new(172, 25),
        ["shuttle_run"] = new(11.1, 0.8),
        ["throw"] = new(17, 2.6),
        ["kick"] = new(19.5, 2.6),
    });

    public static readonly IReadOnlyList<ReferenceAthlete> All = [GirlOf9, GirlOf11, BoyOf14];
}
