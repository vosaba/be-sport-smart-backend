using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.SportCatalog;
using N = Bss.Tests.Infrastructure.SportCatalogueNames;

namespace Bss.Tests.Engine;

/// <summary>
/// The sport catalogue map and its rules (01-base B4, G2-C1), on the 48 production names (names only) and made-up
/// requirements: no database, no formulas.
/// </summary>
public class SportCatalogBuilderTests
{
    private const string Template = "js_formula_template";

    private readonly List<string> _warnings = [];

    [Fact]
    public void The_48_production_entries_give_33_rows_with_every_entry_exactly_once()
    {
        var catalog = Build(N.All);

        catalog.Total.ShouldBe(33);
        catalog.Sports.Count.ShouldBe(33);

        var entries = catalog.Sports
            .SelectMany(x => x.Positions.Select(p => p.Key).Prepend(x.Computation))
            .OfType<string>()
            .ToList();
        entries.ShouldBe(N.All, ignoreOrder: true);
        entries.Distinct().Count().ShouldBe(48);
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Rows_are_30_standalone_sports_and_the_football_softball_and_stunt_cheer_groups()
    {
        var catalog = Build(N.All);

        catalog.Sports.Select(x => x.Key).ShouldBe([.. N.Standalone, "football", "softball", "stunt_cheer"], ignoreOrder: true);
        catalog.Sports.Where(x => x.Positions.Count == 0).Select(x => x.Key)
            .ShouldBe(N.Standalone.Except(["volleyball"]), ignoreOrder: true);
    }

    [Fact]
    public void Volleyball_has_its_own_computation_and_six_positions_including_the_unprefixed_ones()
    {
        var volleyball = Build(N.All).FindSport("volleyball")!;

        volleyball.Computation.ShouldBe("volleyball");
        volleyball.Positions.Select(x => x.Key).ShouldBe(N.VolleyballPositions);
        volleyball.FindPosition("libero").ShouldNotBeNull();
        volleyball.FindPosition("defensive_specialist").ShouldNotBeNull();
    }

    [Theory]
    [InlineData("football", 5)]
    [InlineData("softball", 4)]
    [InlineData("stunt_cheer", 3)]
    public void Football_softball_and_stunt_cheer_have_no_computation_only_positions(string key, int positions)
    {
        var group = Build(N.All).FindSport(key)!;

        group.Computation.ShouldBeNull();
        group.Positions.Count.ShouldBe(positions);
        group.Positions.ShouldAllBe(x => x.Key.StartsWith(key + "_"));
    }

    [Fact]
    public void Rows_are_sorted_by_key()
    {
        var keys = Build(N.All).Sports.Select(x => x.Key).ToList();

        keys.ShouldBe(keys.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void Sport_and_position_slugs_are_unique_and_hyphenated()
    {
        var catalog = Build(N.All);
        var slugs = catalog.Sports.SelectMany(x => x.Positions.Select(p => p.Slug).Prepend(x.Slug)).ToList();

        slugs.Count.ShouldBe(33 + 18);
        slugs.Distinct().Count().ShouldBe(slugs.Count);
        slugs.ShouldAllBe(x => !x.Contains('_'));
        catalog.FindSport("stunt_cheer")!.Slug.ShouldBe("stunt-cheer");
        catalog.FindSport("team_handball")!.Slug.ShouldBe("team-handball");
        catalog.FindSport("volleyball")!.FindPosition("volleyball_setter")!.Slug.ShouldBe("volleyball-setter");
        catalog.FindSport("volleyball")!.FindPosition("libero")!.Slug.ShouldBe("libero");
    }

    [Fact]
    public void A_row_requires_its_computations_measures_and_a_group_without_one_what_every_position_requires()
    {
        var requires = new Dictionary<string, string[]>
        {
            ["swimming"] = ["wing_span", "height", "height"],
            ["volleyball"] = ["height"],
            ["volleyball_setter"] = ["age", "height"],
            ["football_quarterback"] = ["weight", "height", "throw"],
            ["football_running_back"] = ["height", "weight", "long_jump"],
            ["football_wide_receiver"] = ["long_jump", "weight", "height"],
            ["football_tight_end"] = ["weight", "height"],
            ["football_offensive_lineman"] = ["height", "age", "weight"],
            ["softball_pitcher"] = ["throw"],
            ["softball_catcher"] = ["kick"],
        };

        var catalog = Build(N.All, requires);

        catalog.FindSport("swimming")!.Requires.ShouldBe(["height", "wing_span"]);
        catalog.FindSport("volleyball")!.Requires.ShouldBe(["height"]); // its own computation's, not its positions'
        catalog.FindSport("volleyball")!.FindPosition("volleyball_setter")!.Requires.ShouldBe(["age", "height"]);
        catalog.FindSport("football")!.Requires.ShouldBe(["height", "weight"]);
        catalog.FindSport("football")!.FindPosition("football_quarterback")!.Requires.ShouldBe(["height", "throw", "weight"]);
        catalog.FindSport("softball")!.Requires.ShouldBeEmpty(); // nothing in common
        catalog.FindSport("archery")!.Requires.ShouldBeEmpty();
    }

    [Fact]
    public void A_sport_computation_not_in_the_map_is_a_standalone_sport()
    {
        var catalog = Build([.. N.All, "pickleball"]);

        catalog.Total.ShouldBe(34);
        var pickleball = catalog.FindSport("pickleball")!;
        pickleball.Computation.ShouldBe("pickleball");
        pickleball.Positions.ShouldBeEmpty();
        pickleball.Slug.ShouldBe("pickleball");
    }

    [Fact]
    public void A_computation_named_like_the_configured_template_is_never_a_row()
    {
        var catalog = Build([.. N.All, Template]);

        catalog.Total.ShouldBe(33);
        catalog.FindSport(Template).ShouldBeNull();
    }

    [Fact]
    public void A_mapped_position_without_a_computation_is_skipped_with_one_warning()
    {
        var catalog = Build(N.All.Except(["libero"]));

        catalog.Total.ShouldBe(33);
        catalog.FindSport("volleyball")!.Positions.Select(x => x.Key).ShouldBe(N.VolleyballPositions.Except(["libero"]));
        _warnings.Count.ShouldBe(1);
        _warnings[0].ShouldContain("libero");
    }

    [Fact]
    public void A_group_with_no_position_left_and_no_own_computation_is_dropped()
    {
        var catalog = Build(N.All.Except(N.StuntCheerPositions));

        catalog.Total.ShouldBe(32);
        catalog.FindSport("stunt_cheer").ShouldBeNull();
        _warnings.Count.ShouldBe(4); // three skipped positions, one dropped group
        _warnings.Last().ShouldContain("stunt_cheer");
    }

    [Fact]
    public void A_group_with_positions_left_but_without_its_own_computation_stays()
    {
        var catalog = Build(N.All.Except(["volleyball"]));

        catalog.Total.ShouldBe(33);
        var volleyball = catalog.FindSport("volleyball")!;
        volleyball.Computation.ShouldBeNull();
        volleyball.Positions.Count.ShouldBe(6);
    }

    [Fact]
    public void A_sport_computation_named_like_a_group_key_becomes_that_groups_own_computation()
    {
        var catalog = Build([.. N.All, "football"]);

        catalog.Total.ShouldBe(33);
        var football = catalog.FindSport("football")!;
        football.Computation.ShouldBe("football");
        football.Positions.Count.ShouldBe(5);
    }

    [Fact]
    public void Positions_are_not_rows()
    {
        var catalog = Build(N.All);

        foreach (var position in N.Positions)
        {
            catalog.FindSport(position).ShouldBeNull(position);
        }
    }

    private Catalog Build(IEnumerable<string> names, IReadOnlyDictionary<string, string[]>? requires = null)
        => SportCatalogBuilder.Build(
            names.Select(Sport),
            x => requires?.GetValueOrDefault(x.Name) ?? [],
            [Template],
            _warnings.Add);

    private static Computation Sport(string name)
        => new(name, ComputationType.Sport, ComputationEngine.Js, Guid.Empty, false, ComputationAvailability.NoRestriction);
}
