using Bss.Core.Admin.Services.ComputationAnalyzers;
using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// A small made-up catalogue for the default test database: a few measures of each kind and simple
/// formulas. Not the production formulas (those stay out of this public repo; see the golden tests).
/// </summary>
public static class TestCatalogue
{
    public const string Age = "age";
    public const string Gender = "gender";
    public const string Height = "height";
    public const string Weight = "weight";
    public const string Somatotype = "somatotype";
    public const string Coached = "coached";

    /// <summary>A text measure without an option list: any text is accepted (B1 injection tests).</summary>
    public const string Nickname = "nickname";

    public const string SprintSport = "test_sprint";
    public const string ReachSport = "test_reach";
    public const string BmiMetric = "test_bmi";

    /// <summary>
    /// Metric that reads <see cref="Nickname"/> as data: a hash of its characters (see <see cref="TextHash"/>),
    /// so a test can tell that the exact text reached the formula as a string.
    /// </summary>
    public const string NicknameHashMetric = "test_nickname_hash";

    /// <summary>Metric that reports the JS types of a number, a boolean and a text measure as bits (1, 2, 4).</summary>
    public const string MeasureTypesMetric = "test_measure_types";

    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        var analyzer = scope.ServiceProvider.GetRequiredService<JsComputationAnalyzer>();
        var createdBy = Guid.Empty;

        Measure[] measures =
        [
            new(Age, MeasureType.Number, 5, 18, MeasureAvailability.NoRestriction, createdBy, false, [], 1),
            new(Gender, MeasureType.String, null, null, MeasureAvailability.NoRestriction, createdBy, false, ["Male", "Female"], 2),
            new(Height, MeasureType.Number, 50, 250, MeasureAvailability.NoRestriction, createdBy, false, [], 3),
            new(Weight, MeasureType.Number, 10, 200, MeasureAvailability.NoRestriction, createdBy, false, [], 4),
            new(Somatotype, MeasureType.String, null, null, MeasureAvailability.NoRestriction, createdBy, false, ["Lean", "Strong"], 5),
            new(Coached, MeasureType.Boolean, null, null, MeasureAvailability.NoRestriction, createdBy, false, [], 6),
            new(Nickname, MeasureType.String, null, null, MeasureAvailability.NoRestriction, createdBy, false, [], 7),
        ];

        foreach (var measure in measures)
        {
            db.Push(measure);
        }

        await db.SaveChangesAsync();

        (string Name, ComputationType Type, ComputationAvailability Availability, string Formula)[] computations =
        [
            (BmiMetric, ComputationType.Metric, ComputationAvailability.User,
                "(context) => context.measures.weight / Math.pow(context.measures.height / 100, 2)"),
            (SprintSport, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => context.measures.height / 10 + (context.measures.gender === 'Male' ? 1 : 0)"),
            (ReachSport, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => context.measures.height + context.measures.age"),
            (NicknameHashMetric, ComputationType.Metric, ComputationAvailability.User,
                """
                (context) => {
                  const text = context.measures.nickname;
                  if (typeof text !== 'string') {
                    return -1;
                  }
                  let hash = text.length;
                  for (let i = 0; i < text.length; i++) {
                    hash = (hash * 31 + text.charCodeAt(i)) % 1000000007;
                  }
                  return hash;
                }
                """),
            (MeasureTypesMetric, ComputationType.Metric, ComputationAvailability.User,
                "(context) => (typeof context.measures.age === 'number' ? 1 : 0)"
                + " + (typeof context.measures.coached === 'boolean' ? 2 : 0)"
                + " + (typeof context.measures.nickname === 'string' ? 4 : 0)"),
        ];

        foreach (var (name, type, availability, formula) in computations)
        {
            var computation = new Computation(name, type, ComputationEngine.Js, createdBy, false, availability);
            await computation.SetFormula(formula, analyzer.GetComputationRequirements, analyzer.EnsureValid);
            db.Push(computation);
            await db.SaveChangesAsync();
        }
    }

    /// <summary>The same hash as <see cref="NicknameHashMetric"/>, computed in C# (UTF-16 code units, like JS).</summary>
    public static double TextHash(string text)
    {
        double hash = text.Length;
        foreach (var c in text)
        {
            hash = (hash * 31 + c) % 1000000007;
        }

        return hash;
    }
}
