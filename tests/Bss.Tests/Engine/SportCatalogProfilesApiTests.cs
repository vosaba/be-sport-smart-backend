using Bss.Core.Engine.Jobs;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Engine;

/// <summary>
/// getSportCatalog with what each sport uses (G2-C2): per sport and position <c>uses</c> (levels 1 to 3, by level then
/// measure order) and <c>countsMost</c>, plus <c>profilesReady</c>. Never formulas, variable values or sensitivities.
/// Runs on <see cref="AthletesTestCatalogue"/>'s made-up formulas.
/// </summary>
[Collection(AthletesCollection.Name)]
public class SportCatalogProfilesApiTests(AthletesAppFactory factory)
{
    private const string Route = "core/getSportCatalog";

    [Fact]
    public async Task Every_sport_and_position_says_what_it_uses_worked_out_from_its_formula()
    {
        var catalog = (await factory.CreateHttpsClient().CallForJsonAsync(Route))!;

        ((bool)catalog["profilesReady"]!).ShouldBeTrue();
        foreach (var entry in Entries(catalog))
        {
            entry["uses"]!.Type.ShouldBe(JTokenType.Array, (string?)entry["key"]);
            entry["countsMost"]!.Type.ShouldBe(JTokenType.Array, (string?)entry["key"]);
        }

        // 300 − height − age + 5 for girls: height a lot; age (one year moves it by 1) and gender (5) a little.
        Uses(Position(catalog, "volleyball", C.Setter)).ShouldBe([(C.Height, 3), (C.Age, 1), (C.Gender, 1)]);
        // Gender keeps its level in the uses, but "what counts most" names measured boxes only (decision 17).
        Strings(Position(catalog, "volleyball", C.Setter)["countsMost"]!).ShouldBe([C.Height]);

        // 400 − height − wing span + 3 for girls: wing span varies a little more between children than height.
        Uses(Row(catalog, C.Swimming)).ShouldBe([(C.Height, 3), (C.WingSpan, 3), (C.Gender, 1)]);
        Strings(Row(catalog, C.Swimming)["countsMost"]!).ShouldBe([C.WingSpan, C.Height]);

        // A facility measure (shuttle run) is profiled like the others.
        Uses(Row(catalog, C.Sprint)).ShouldBe([(C.ShuttleRun, 3), (C.LongJump, 2)]);
        Uses(Row(catalog, C.Tennis)).ShouldBe([(C.Throw, 3), (C.Kick, 3), (C.RestingHr, 2)]);
        Strings(Row(catalog, C.Tennis)["countsMost"]!).ShouldBe([C.Kick, C.Throw]);

        // Through a metric (BMI from height and weight) and a text measure.
        Uses(Row(catalog, C.Rugby)).Select(x => x.Measure).ShouldBe([C.Height, C.Weight, C.Somatotype], ignoreOrder: true);

        // Constant formulas use nothing; a group of constant positions too (an empty list, not null: profiled).
        Row(catalog, "archery")["uses"]!.ShouldBeEmpty();
        Row(catalog, "archery")["countsMost"]!.ShouldBeEmpty();
        Row(catalog, "football")["uses"]!.ShouldBeEmpty();
        Row(catalog, "volleyball")["uses"]!.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_never_returns_formulas_variable_values_or_sensitivities()
    {
        using var response = await factory.CreateHttpsClient().CallAsync(Route);
        var text = await response.Content.ReadAsStringAsync();

        text.ShouldNotContain("=>");
        text.ShouldNotContain("context");
        text.ShouldNotContain("Math.");
        text.ShouldNotContain("sensitivity", Case.Insensitive);
        text.ShouldNotContain("formula", Case.Insensitive);
        text.ShouldNotContain("variables", Case.Insensitive);

        var catalog = JObject.Parse(text);
        catalog.Properties().Select(x => x.Name).ShouldBe(["total", "sports", "profilesReady"], ignoreOrder: true);
        foreach (var sport in catalog["sports"]!)
        {
            ((JObject)sport).Properties().Select(x => x.Name)
                .ShouldBe(["key", "slug", "computation", "requires", "positions", "uses", "countsMost"], ignoreOrder: true);
            foreach (var position in sport["positions"]!)
            {
                ((JObject)position).Properties().Select(x => x.Name)
                    .ShouldBe(["key", "slug", "requires", "uses", "countsMost"], ignoreOrder: true);
            }
        }

        foreach (var use in Entries(catalog).SelectMany(x => x["uses"]!))
        {
            ((JObject)use).Properties().Select(x => x.Name).ShouldBe(["measure", "level"], ignoreOrder: true);
            ((int)use["level"]!).ShouldBeInRange(1, 3);
        }
    }

    internal static IEnumerable<JToken> Entries(JToken catalog)
        => catalog["sports"]!.SelectMany(x => x["positions"]!.Prepend(x));

    internal static JToken Row(JToken catalog, string key) => catalog["sports"]!.Single(x => (string)x["key"]! == key);

    private static JToken Position(JToken catalog, string sport, string position)
        => Row(catalog, sport)["positions"]!.Single(x => (string)x["key"]! == position);

    private static List<(string Measure, int Level)> Uses(JToken entry)
        => [.. entry["uses"]!.Select(x => ((string)x["measure"]!, (int)x["level"]!))];

    private static List<string> Strings(JToken array) => [.. array.Select(x => (string)x!)];
}

/// <summary>
/// The first seconds after a start: the catalogue is ready but the profiles job hasn't published. getSportCatalog then
/// says <c>profilesReady: false</c>, with every <c>uses</c> and <c>countsMost</c> null (never level-1 fallbacks from
/// the requirements); <c>requires</c> doesn't wait. Its own app, whose profile job triggers are ignored.
/// </summary>
[Collection(ProfilesNotRunCollection.Name)]
public class SportCatalogBeforeProfilesTests(ProfilesNotRunAppFactory factory)
{
    [Fact]
    public async Task Before_the_first_good_run_profilesReady_is_false_and_uses_are_null_then_a_run_fills_them()
    {
        var before = (await factory.CreateHttpsClient().CallForJsonAsync("core/getSportCatalog"))!;

        ((bool)before["profilesReady"]!).ShouldBeFalse();
        ((int)before["total"]!).ShouldBe(C.CatalogueTotal);
        foreach (var entry in SportCatalogProfilesApiTests.Entries(before))
        {
            entry["uses"]!.Type.ShouldBe(JTokenType.Null);
            entry["countsMost"]!.Type.ShouldBe(JTokenType.Null);
            entry["requires"]!.Type.ShouldBe(JTokenType.Array);
        }

        var setter = SportCatalogProfilesApiTests.Row(before, "volleyball")["positions"]!.Single(x => (string)x["key"]! == C.Setter);
        setter["requires"]!.Select(x => (string)x!).ShouldBe([C.Age, C.Gender, C.Height]);

        // The job's first good run (an engine refresh triggers it).
        await factory.Jobs.RunAsync(typeof(SportProfilesRefreshJob));

        var after = (await factory.CreateHttpsClient().CallForJsonAsync("core/getSportCatalog"))!;
        ((bool)after["profilesReady"]!).ShouldBeTrue();
        SportCatalogProfilesApiTests.Entries(after).ShouldAllBe(x => x["uses"]!.Type == JTokenType.Array);
    }
}

/// <summary><see cref="AthletesTestCatalogue"/>, with the sport profiles job's triggers ignored (it runs only when a test runs it).</summary>
public sealed class ProfilesNotRunAppFactory() : BssAppFactory("profiles")
{
    protected override Task SeedCoreAsync() => C.SeedAsync(Services);

    protected override void AfterHostBuilt()
    {
        base.AfterHostBuilt();
        Jobs.Ignored[typeof(SportProfilesRefreshJob)] = true;
    }
}

[CollectionDefinition(Name)]
public sealed class ProfilesNotRunCollection : ICollectionFixture<ProfilesNotRunAppFactory>
{
    public const string Name = "ProfilesNotRun";
}
