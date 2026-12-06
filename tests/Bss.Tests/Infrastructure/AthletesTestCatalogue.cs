using Bss.Core.Admin.Services.ComputationAnalyzers;
using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// A made-up catalogue with the production measure names and option lists (the frontend shows them; the formulas stay
/// out of this public repo). The formulas here are simple and invented. Used by the athlete and dev seed tests.
///
/// Sport entries and the measures they use (inherited: a sport that reads metrics.bmi also uses height and weight):
///   volleyball_setter       height, age, gender
///   swimming                height, wing_span, gender
///   test_sprint             long_jump, shuttle_run
///   test_rugby              metrics.bmi (height, weight), somatotype
///   test_tennis             throw, kick, resting_hr
///   the other 46 production sport entry names (<see cref="SportCatalogueNames"/>): a constant, no measure
/// Uses: height 3, gender 2, age 1, wing_span 1, weight 1, somatotype 1, resting_hr 1, long_jump 1, shuttle_run 1,
/// throw 1, kick 1 (14 in all); jawline, blood_type, bone_age and grip 0.
///
/// The sport catalogue built from it (B4): the 33 production rows plus 3 standalone test sports (test_sprint,
/// test_rugby, test_tennis), so Plays can name real catalogue keys.
/// </summary>
public static class AthletesTestCatalogue
{
    public const string Age = "age";
    public const string Gender = "gender";
    public const string Height = "height";
    public const string WingSpan = "wing_span";
    public const string Weight = "weight";
    public const string Somatotype = "somatotype";
    public const string Jawline = "jawline";
    public const string BloodType = "blood_type";
    public const string RestingHr = "resting_hr";
    public const string LongJump = "long_jump";
    public const string ShuttleRun = "shuttle_run";
    public const string Throw = "throw";
    public const string Kick = "kick";

    /// <summary>UserReadonly: shown to a signed-in parent, never typed by one.</summary>
    public const string BoneAge = "bone_age";

    /// <summary>Availability User: signed-in parents only (hidden from guests).</summary>
    public const string Grip = "grip";

    /// <summary>Disabled: unknown to everyone.</summary>
    public const string TempTest = "temp_test";

    public const string Setter = "volleyball_setter";
    public const string Swimming = "swimming";
    public const string Sprint = "test_sprint";
    public const string Rugby = "test_rugby";
    public const string Tennis = "test_tennis";

    public const string Bmi = "bmi";
    public const string BmiAt18 = "bmi_at_18";
    public const string HeightAt18 = "height_at_18";

    public static readonly string[] AgeOptions =
        Enumerable.Range(16, 21).Select(x => (x / 2.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    /// <summary>The production names without a test formula: each returns a constant and uses no measure.</summary>
    public static readonly string[] ConstantSports = [.. SportCatalogueNames.All.Except([Setter, Swimming])];

    public static readonly string[] Sports = [Setter, Swimming, Sprint, Rugby, Tennis, .. ConstantSports];

    /// <summary>Catalogue rows: the 33 production rows and the 3 standalone test sports.</summary>
    public const int CatalogueTotal = 36;

    /// <param name="facilityAvailability">
    /// Availability of shuttle_run, throw and kick: Facility as after B2's local step, or NoRestriction as in today's
    /// production config (the dev seed tests check that the seed marks them).
    /// </param>
    public static async Task SeedAsync(IServiceProvider services, MeasureAvailability facilityAvailability = MeasureAvailability.Facility)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        var analyzer = scope.ServiceProvider.GetRequiredService<JsComputationAnalyzer>();
        var createdBy = Guid.Empty;
        var open = MeasureAvailability.NoRestriction;

        Measure[] measures =
        [
            new(TempTest, MeasureType.Boolean, 0, 0, MeasureAvailability.UserReadonly, createdBy, true, ["string"], 0),
            new(Age, MeasureType.Number, 5, 18, open, createdBy, false, AgeOptions, 1),
            new(Gender, MeasureType.String, null, null, open, createdBy, false, ["Male", "Female"], 2),
            new(Height, MeasureType.Number, 50, 250, open, createdBy, false, [], 3),
            new(WingSpan, MeasureType.Number, 0, null, open, createdBy, false, [], 4),
            new(Weight, MeasureType.Number, 10, 200, open, createdBy, false, [], 5),
            new(Somatotype, MeasureType.String, null, null, open, createdBy, false, ["Endomorph", "Mesomorph", "Ectomorph"], 6),
            new(Jawline, MeasureType.String, null, null, open, createdBy, false, ["U-shape", "V-shape"], 7),
            new(BloodType, MeasureType.String, null, null, open, createdBy, false, ["A/II", "B/III", "AB/IV", "O/I"], 8),
            new(RestingHr, MeasureType.Number, null, null, open, createdBy, false, [], 9),
            new(LongJump, MeasureType.Number, 0, null, open, createdBy, false, [], 10),
            new(ShuttleRun, MeasureType.Number, 0, null, facilityAvailability, createdBy, false, [], 11),
            new(Throw, MeasureType.Number, 0, null, facilityAvailability, createdBy, false, [], 12),
            new(Kick, MeasureType.Number, 0, null, facilityAvailability, createdBy, false, [], 13),
            new(BoneAge, MeasureType.Number, 0, 25, MeasureAvailability.UserReadonly, createdBy, false, [], 14),
            new(Grip, MeasureType.Number, 0, 100, MeasureAvailability.User, createdBy, false, [], 15),
        ];

        foreach (var measure in measures)
        {
            db.Push(measure);
        }

        await db.SaveChangesAsync();

        (string Name, ComputationType Type, ComputationAvailability Availability, string Formula)[] computations =
        [
            (Bmi, ComputationType.Metric, ComputationAvailability.User,
                "(context) => context.measures.weight / Math.pow(context.measures.height / 100, 2)"),
            (BmiAt18, ComputationType.Metric, ComputationAvailability.User,
                "(context) => context.metrics.bmi(context) + 2"),
            (HeightAt18, ComputationType.Metric, ComputationAvailability.User,
                "(context) => context.measures.height + 30"),
            (Setter, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => 300 - context.measures.height - context.measures.age + (context.measures.gender === 'Male' ? 0 : 5)"),
            (Swimming, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => 400 - context.measures.height - context.measures.wing_span + (context.measures.gender === 'Male' ? 0 : 3)"),
            (Sprint, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => context.measures.shuttle_run * 10 - context.measures.long_jump / 10"),
            (Rugby, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => 50 - context.metrics.bmi(context) + (context.measures.somatotype === 'Mesomorph' ? 0 : 10)"),
            (Tennis, ComputationType.Sport, ComputationAvailability.NoRestriction,
                "(context) => 100 - context.measures.throw - context.measures.kick + context.measures.resting_hr / 10"),
            .. ConstantSports.Select(name => (name, ComputationType.Sport, ComputationAvailability.NoRestriction, "(context) => 50")),
        ];

        foreach (var (name, type, availability, formula) in computations)
        {
            var computation = new Computation(name, type, ComputationEngine.Js, createdBy, false, availability);
            await computation.SetFormula(formula, analyzer.GetComputationRequirements, analyzer.EnsureValid);
            db.Push(computation);
            await db.SaveChangesAsync();
        }
    }
}
