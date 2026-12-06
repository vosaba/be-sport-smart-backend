using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Infrastructure.Shared.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using N = Bss.Tests.Infrastructure.SportCatalogueNames;

namespace Bss.Tests.Golden;

/// <summary>
/// The sport catalogue on production's computations (the golden fixture's config tables; skipped without it): exactly
/// 33 rows covering the 48 enabled sport entries once, no template row (01-base B4 acceptance).
/// </summary>
[Collection(GoldenCollection.Name)]
public class RealSportCatalogTests(GoldenFixture fixture)
{
    [SkippableFact]
    public async Task Anonymous_getSportCatalog_has_33_rows_covering_the_48_entries_once()
    {
        Skip.If(fixture.MissingReason is not null, fixture.MissingReason);

        var catalog = (await fixture.Factory!.CreateHttpsClient().CallForJsonAsync("core/getSportCatalog"))!;

        ((int)catalog["total"]!).ShouldBe(33);
        var sports = catalog["sports"]!.ToList();
        sports.Count.ShouldBe(33);

        var entries = sports
            .SelectMany(x => x["positions"]!.Select(p => (string?)p["key"]).Prepend((string?)x["computation"]))
            .OfType<string>()
            .ToList();
        entries.Count.ShouldBe(48);
        entries.ShouldBe(N.All, ignoreOrder: true);
        entries.ShouldBe(EnabledSportEntries(), ignoreOrder: true);
        sports.Select(x => (string)x["key"]!).ShouldNotContain("js_formula_template");

        ((string)Row(sports, "volleyball")["computation"]!).ShouldBe("volleyball");
        Row(sports, "volleyball")["positions"]!.Select(x => (string)x["key"]!).ShouldBe(N.VolleyballPositions);
        foreach (var (group, positions) in new[] { ("football", N.FootballPositions), ("softball", N.SoftballPositions), ("stunt_cheer", N.StuntCheerPositions) })
        {
            Row(sports, group)["computation"]!.Type.ShouldBe(JTokenType.Null);
            Row(sports, group)["positions"]!.Select(x => (string)x["key"]!).ShouldBe(positions);
        }

        sports.ShouldAllBe(x => x["requires"]!.Type == JTokenType.Array);
    }

    [SkippableFact]
    public async Task The_dev_seeds_plays_are_catalogue_entries()
    {
        Skip.If(fixture.MissingReason is not null, fixture.MissingReason);

        var parent = await fixture.Factory!.CreateHttpsClient().SignInAsNewParentAsync();

        // Leo, Mia and Ava's entries (Bss.DevSeed SeedFamily).
        await parent.Client.CreateAthleteAsync(AthleteApi.NewAthlete(plays:
            [new { sport = "volleyball", position = "volleyball_setter" }, new { sport = "swimming" }]));
    }

    private List<string> EnabledSportEntries()
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ILocalCacheCollection<Computation>>().GetAll()
            .Where(x => x.Type == ComputationType.Sport && x.IsExecutableByUser(isSignedIn: false))
            .Select(x => x.Name)
            .ToList();
    }

    private static JToken Row(IEnumerable<JToken> sports, string key) => sports.Single(x => (string)x["key"]! == key);
}
