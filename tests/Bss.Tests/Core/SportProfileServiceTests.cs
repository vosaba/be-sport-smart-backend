using Bss.Core.Engine.Configuration;
using Bss.Core.Engine.Services.SportProfiles;
using Bss.Tests.Infrastructure;
using static Bss.Tests.Infrastructure.SportProfileTestKit;

namespace Bss.Tests.Core;

/// <summary>
/// What each sport uses (G2-C2), worked out from made-up formulas on a fresh engine of the app's type: levels follow
/// how far the score moves over a measure's typical spread, never the measure's size or a hand-written list.
/// </summary>
[Collection(AppCollection.Name)]
public class SportProfileServiceTests(BssAppFactory factory)
{
    [Fact]
    public async Task A_sport_that_leans_on_height_and_a_little_on_weight_gets_height_3_weight_1_or_2_and_pulse_0()
    {
        var profile = (await ProfileAsync(factory.Services, "(context) => context.measures.height + 0.15 * context.measures.weight"))!;

        profile.LevelOf("height").ShouldBe(3);
        profile.LevelOf("weight").ShouldBeInRange(1, 2);
        profile.LevelOf("resting_hr").ShouldBe(0);
        profile.LevelOf("age").ShouldBe(0);
        profile.Uses.Select(x => x.Measure).ShouldBe(["height", "weight"]);
        profile.CountsMost.ShouldBe(["height", "weight"]);
    }

    [Fact]
    public async Task A_sport_that_only_uses_resting_pulse_gets_it_at_3_and_nothing_else()
    {
        var profile = (await ProfileAsync(factory.Services, "(context) => context.measures.resting_hr / 10"))!;

        profile.Uses.Select(x => (x.Measure, x.Level)).ShouldBe([("resting_hr", 3)]);
        profile.Measures.Where(x => x.Measure != "resting_hr").ShouldAllBe(x => x.Level == 0);
        profile.CountsMost.ShouldBe(["resting_hr"]);
    }

    [Fact]
    public async Task Measures_rank_by_their_effect_over_a_typical_spread_not_by_their_size()
    {
        // Height is the larger number and long jump the smaller, but the formula scales height by 1/1000 and long jump
        // by 1/10: over the spread between children long jump moves the score far more.
        var profile = (await ProfileAsync(factory.Services,
            "(context) => context.measures.height / 1000 + context.measures.long_jump / 10"))!;

        profile.LevelOf("long_jump").ShouldBe(3);
        profile.LevelOf("height").ShouldBe(0);
        Sensitivity(profile, "long_jump").ShouldBeGreaterThan(Sensitivity(profile, "height") * 50);

        // Expected spreads: long jump 4σ/10 for each athlete (20, 20, 25 cm), height 4σ/1000 (6, 7, 8 cm).
        Sensitivity(profile, "long_jump").ShouldBe(4 * (20 + 20 + 25) / 3.0 / 10, 1e-9);
        Sensitivity(profile, "height").ShouldBe(4 * (6 + 7 + 8) / 3.0 / 1000, 1e-9);
    }

    [Fact]
    public async Task A_required_but_flat_measure_gets_level_1()
    {
        var profile = (await ProfileAsync(factory.Services,
            "(context) => context.measures.height + 0 * context.measures.weight", requires: ["weight"]))!;

        profile.LevelOf("height").ShouldBe(3);
        Sensitivity(profile, "weight").ShouldBe(0);
        profile.LevelOf("weight").ShouldBe(1);
        profile.Uses.Select(x => (x.Measure, x.Level)).ShouldBe([("height", 3), ("weight", 1)]);
    }

    [Fact]
    public async Task A_flat_formula_uses_nothing_but_its_requirements()
    {
        var profile = (await ProfileAsync(factory.Services, "(context) => 7", requires: ["age", "gender"]))!;

        profile.Measures.ShouldAllBe(x => x.Sensitivity == 0);
        profile.Uses.Select(x => (x.Measure, x.Level)).ShouldBe([("age", 1), ("gender", 1)]);
        profile.Measures.Where(x => x.Measure is not "age" and not "gender").ShouldAllBe(x => x.Level == 0);

        var none = (await ProfileAsync(factory.Services, "(context) => 7"))!;
        none.Uses.ShouldBeEmpty();
        none.CountsMost.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_measure_without_min_or_max_is_varied_without_clamping()
    {
        // Resting pulse has no range: 86 ± 10 and ± 20 for the girl of 9, as they are.
        SportProfiler.Variations(RestingHr, ReferenceAthletes.GirlOf9).ShouldBe(["66", "76", "86", "96", "106"]);

        // Long jump has a min only; height both. A range clamps (a made-up max of 140 cm for height).
        var shortHeight = new Bss.Core.Bl.Models.Measure("height", Bss.Core.Bl.Enums.MeasureType.Number, 130, 140,
            Bss.Core.Bl.Enums.MeasureAvailability.NoRestriction, Guid.Empty, false, [], 3);
        SportProfiler.Variations(shortHeight, ReferenceAthletes.GirlOf9).ShouldBe(["130", "133", "139", "140"]);

        // Only a pulse above 100 moves this formula: reached only without clamping (106 for the girl of 9).
        var profile = (await ProfileAsync(factory.Services, "(context) => Math.max(0, context.measures.resting_hr - 100)"))!;
        profile.LevelOf("resting_hr").ShouldBe(3);
        Sensitivity(profile, "resting_hr").ShouldBe((6 + 2 + 0) / 3.0, 1e-9);
    }

    [Fact]
    public async Task A_number_measure_missing_from_the_reference_takes_its_range_midpoint_or_is_left_out()
    {
        var grip = new Bss.Core.Bl.Models.Measure("grip", Bss.Core.Bl.Enums.MeasureType.Number, 0, 80,
            Bss.Core.Bl.Enums.MeasureAvailability.NoRestriction, Guid.Empty, false, [], 30);
        var reach = new Bss.Core.Bl.Models.Measure("reach", Bss.Core.Bl.Enums.MeasureType.Number, 0, null,
            Bss.Core.Bl.Enums.MeasureAvailability.NoRestriction, Guid.Empty, false, [], 31);

        // Midpoint 40, spread (80 − 0) / 8 = 10.
        SportProfiler.Variations(grip, ReferenceAthletes.BoyOf14).ShouldBe(["20", "30", "40", "50", "60"]);
        SportProfiler.Variations(reach, ReferenceAthletes.BoyOf14).ShouldBeEmpty();
        SportProfiler.Baseline(ReferenceAthletes.BoyOf14, [grip, reach]).Keys.ShouldBe(["grip"]);

        var profile = (await ProfileAsync(factory.Services,
            "(context) => (context.measures.grip || 0) + (context.measures.reach || 0)", measures: [.. Measures, grip, reach]))!;
        profile.LevelOf("grip").ShouldBe(3);
        profile.LevelOf("reach").ShouldBe(0);
    }

    [Fact]
    public async Task A_boolean_measure_is_tried_with_true_and_false()
    {
        SportProfiler.Variations(Coached, ReferenceAthletes.GirlOf11).ShouldBe(["true", "false"]);

        var profile = (await ProfileAsync(factory.Services, "(context) => context.measures.coached === true ? 10 : 0"))!;

        profile.LevelOf("coached").ShouldBe(3);
        Sensitivity(profile, "coached").ShouldBe(10);
    }

    [Fact]
    public async Task A_text_measure_is_tried_with_every_option_and_gender_takes_the_athletes_own()
    {
        SportProfiler.Variations(Somatotype, ReferenceAthletes.GirlOf9).ShouldBe(["Endomorph", "Mesomorph", "Ectomorph"]);
        var girl = SportProfiler.Baseline(ReferenceAthletes.GirlOf9, Measures);
        girl["gender"].Value.ShouldBe("Female");
        girl["somatotype"].Value.ShouldBe("Endomorph");
        SportProfiler.Baseline(ReferenceAthletes.BoyOf14, Measures)["gender"].Value.ShouldBe("Male");

        var profile = (await ProfileAsync(factory.Services,
            "(context) => ({ Endomorph: 0, Mesomorph: 4, Ectomorph: 1 })[context.measures.somatotype] + (context.measures.gender === 'Male' ? 1 : 0)"))!;
        Sensitivity(profile, "somatotype").ShouldBe(4);
        Sensitivity(profile, "gender").ShouldBe(1);
        profile.LevelOf("somatotype").ShouldBe(3);
        profile.LevelOf("gender").ShouldBe(2);
    }

    [Fact]
    public async Task A_formula_that_fails_for_one_reference_athlete_still_profiles_from_the_others()
    {
        // NaN for boys: the girl of 9 and the girl of 11 still profile it.
        var profile = await ProfileAsync(factory.Services,
            "(context) => context.measures.gender === 'Male' ? NaN : context.measures.height");

        profile.ShouldNotBeNull();
        profile.LevelOf("height").ShouldBe(3);
        Sensitivity(profile, "height").ShouldBe(4 * (6 + 7) / 2.0, 1e-9);

        // Throwing for one athlete is the same as NaN.
        var throwing = await ProfileAsync(factory.Services,
            "(context) => { if (context.measures.age === 14) { throw new Error('no'); } return context.measures.weight; }");
        throwing.ShouldNotBeNull();
        Sensitivity(throwing, "weight").ShouldBe(4 * (5 + 7) / 2.0, 1e-9);
    }

    [Fact]
    public async Task A_formula_that_fails_for_every_reference_athlete_is_not_profiled()
    {
        (await ProfileAsync(factory.Services, "(context) => NaN")).ShouldBeNull();
        (await ProfileAsync(factory.Services, "(context) => { throw new Error('broken'); }")).ShouldBeNull();
    }

    [Fact]
    public void A_groups_levels_are_the_max_over_its_positions()
    {
        var setter = new SportProfile("setter", [M("age", 1, 0.5), M("height", 3, 10), M("weight", 0, 0), M("long_jump", 2, 3)], []);
        var libero = new SportProfile("libero", [M("age", 2, 0.4), M("height", 1, 1), M("weight", 0, 0), M("long_jump", 3, 4)], []);

        var group = SportProfiler.Group("volleyball", [setter, libero], ["age", "height", "weight", "long_jump"]);

        group.Computation.ShouldBe("volleyball");
        group.Measures.Select(x => (x.Measure, x.Level, x.Sensitivity))
            .ShouldBe([("age", 2, 0.5), ("height", 3, 10.0), ("weight", 0, 0.0), ("long_jump", 3, 4.0)]);
        group.Uses.Select(x => x.Measure).ShouldBe(["height", "long_jump", "age"]);
        group.CountsMost.ShouldBe(["height", "long_jump"]);
    }

    [Fact]
    public void Counts_most_is_the_top_two_by_level_then_sensitivity_then_measure_order()
    {
        // In measure order: a, b, c, d, e.
        MeasureProfile[] measures = [M("a", 3, 1.0), M("b", 3, 2.0), M("c", 2, 9.0), M("d", 3, 2.0), M("e", 0, 0)];

        // b and d tie on level and sensitivity: b comes first in measure order. a (level 3) loses on sensitivity,
        // c on level although it is the most sensitive.
        SportProfiler.CountsMost(measures).ShouldBe(["b", "d"]);
        SportProfiler.CountsMost([M("a", 1, 0.1), M("b", 0, 0)]).ShouldBe(["a"]);
        SportProfiler.CountsMost([M("a", 0, 0)]).ShouldBeEmpty();

        // Decision 17: the profile's age and gender keep their level but are never "what counts most".
        var withProfile = new[] { M("age", 3, 9), M("gender", 3, 8), M("height", 2, 5), M("weight", 2, 4), M("pulse", 1, 1) };
        SportProfiler.CountsMost(withProfile, new SportProfileConfiguration().EffectiveProfileMeasures).ShouldBe(["height", "weight"]);
        SportProfiler.CountsMost(withProfile).ShouldBe(["age", "gender"]);

        // Uses: by level, then measure order (sensitivity doesn't reorder within a level).
        new SportProfile("x", measures, []).Uses.Select(x => x.Measure).ShouldBe(["a", "b", "d", "c"]);
    }

    [Fact]
    public async Task Age_varied_by_one_and_two_years_moves_a_formula_that_uses_age()
    {
        // Half-year options from 8 to 18: the girl of 9 can't go below 8.
        SportProfiler.Variations(Age, ReferenceAthletes.BoyOf14).ShouldBe(["12", "13", "14", "15", "16"]);
        SportProfiler.Variations(Age, ReferenceAthletes.GirlOf9).ShouldBe(["8", "9", "10", "11"]);

        var profile = (await ProfileAsync(factory.Services, "(context) => context.measures.age * 2 + context.measures.height / 100"))!;

        profile.LevelOf("age").ShouldBe(3);
        Sensitivity(profile, "age").ShouldBe(((11 - 8) * 2 + (13 - 9) * 2 + (16 - 12) * 2) / 3.0, 1e-9);
        // Age keeps its level 3 in the uses, but "what counts most" names measured boxes only (decision 17).
        profile.CountsMost.ShouldBe(["height"]);
    }

    [Fact]
    public async Task Facility_measures_are_profiled_like_the_others()
    {
        var profile = (await ProfileAsync(factory.Services, "(context) => context.measures.shuttle_run * 3 + context.measures.height / 20"))!;

        profile.LevelOf("shuttle_run").ShouldBe(3);
        Sensitivity(profile, "shuttle_run").ShouldBe(3 * 4 * (1.0 + 1.0 + 0.8) / 3, 1e-9);
        profile.CountsMost.First().ShouldBe("shuttle_run");
    }

    [Theory]
    [InlineData(1.0, 3)]
    [InlineData(0.5, 3)]
    [InlineData(0.4999, 2)]
    [InlineData(0.2, 2)]
    [InlineData(0.1999, 1)]
    [InlineData(0.02, 1)]
    [InlineData(0.0199, 0)]
    [InlineData(0.0, 0)]
    public void Levels_follow_the_configured_thresholds(double ratio, int level)
        => SportProfiler.Level(ratio, new SportProfileConfiguration()).ShouldBe(level);

    private static MeasureProfile M(string measure, int level, double sensitivity) => new(measure, level, sensitivity);

    private static double Sensitivity(SportProfile profile, string measure) => profile.Measures.Single(x => x.Measure == measure).Sensitivity;
}
