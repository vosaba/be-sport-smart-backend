using System.Net;
using Bss.Core.Admin.Jobs;
using Bss.Core.Bl.Configuration;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Events.ComputationsCacheRefreshed;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Infrastructure.Shared.Abstractions;
using Bss.Tests.Infrastructure;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Engine;

/// <summary>
/// getSportCatalog (01-base B4): anonymous, cached, built from the computation cache; 503 CatalogNotReady while the
/// cache is empty. Runs on <see cref="AthletesTestCatalogue"/>: the 33 production rows and 3 standalone test sports.
/// </summary>
[Collection(AthletesCollection.Name)]
public class SportCatalogApiTests(AthletesAppFactory factory)
{
    private const string Route = "core/getSportCatalog";

    [Fact]
    public async Task Anonymous_callers_get_the_catalogue_with_requires_per_sport_and_position()
    {
        var catalog = (await factory.CreateHttpsClient().CallForJsonAsync(Route))!;

        ((int)catalog["total"]!).ShouldBe(C.CatalogueTotal);
        var sports = catalog["sports"]!.ToList();
        sports.Count.ShouldBe(C.CatalogueTotal);
        sports.Select(x => (string)x["key"]!).ShouldBe(sports.Select(x => (string)x["key"]!).Order(StringComparer.Ordinal));
        sports.ShouldAllBe(x => x["requires"]!.Type == JTokenType.Array && x["positions"]!.Type == JTokenType.Array);

        var volleyball = Row(catalog, "volleyball");
        ((string)volleyball["slug"]!).ShouldBe("volleyball");
        ((string)volleyball["computation"]!).ShouldBe("volleyball");
        volleyball["requires"]!.ShouldBeEmpty();
        var setter = volleyball["positions"]!.Single(x => (string)x["key"]! == C.Setter);
        ((string)setter["slug"]!).ShouldBe("volleyball-setter");
        setter["requires"]!.Select(x => (string)x!).ShouldBe([C.Age, C.Gender, C.Height]);
        volleyball["positions"]!.Select(x => (string)x["key"]!).ShouldBe(SportCatalogueNames.VolleyballPositions);

        var football = Row(catalog, "football");
        football["computation"]!.Type.ShouldBe(JTokenType.Null);
        football["positions"]!.Count().ShouldBe(5);
        football["positions"]!.ShouldAllBe(x => x["requires"]!.Type == JTokenType.Array);

        Row(catalog, C.Swimming)["requires"]!.Select(x => (string)x!).ShouldBe([C.Gender, C.Height, C.WingSpan]);
        Row(catalog, "stunt_cheer")["slug"]!.ToString().ShouldBe("stunt-cheer");
        Row(catalog, C.Sprint)["positions"]!.ShouldBeEmpty();
    }

    [Fact]
    public void The_template_names_are_one_setting_in_Core_Bl_read_by_the_catalogue_and_the_sport_manager()
    {
        var setting = factory.Services.GetRequiredService<IOptions<CoreSportsConfiguration>>().Value;

        setting.SportFormulaTemplateNames.ShouldBe(new Dictionary<ComputationEngine, string> { [ComputationEngine.Js] = "js_formula_template" });
    }

    [Fact]
    public async Task A_signed_in_parent_gets_the_same_catalogue()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var signedIn = (await parent.Client.CallForJsonAsync(Route))!;
        var anonymous = (await factory.CreateHttpsClient().CallForJsonAsync(Route))!;

        JToken.DeepEquals(signedIn, anonymous).ShouldBeTrue();
    }

    [Fact]
    public async Task While_the_computation_cache_is_empty_it_answers_503_CatalogNotReady_and_never_an_empty_list()
    {
        await WithEmptyComputationCacheAsync(async () =>
        {
            using var response = await factory.CreateHttpsClient().CallAsync(Route);
            var text = await response.Content.ReadAsStringAsync();

            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, text);
            response.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(2));
            var error = JObject.Parse(text);
            ((string)error["code"]!).ShouldBe(SportCatalogErrorCodes.CatalogNotReady);
            ((string)error["errorCode"]!).ShouldBe(SportCatalogErrorCodes.CatalogNotReady);
            ((string)error["errorData"]!["retryAfterSeconds"]!).ShouldBe("2");
        });

        // Ready again once the cache is loaded.
        ((int)(await factory.CreateHttpsClient().CallForJsonAsync(Route))!["total"]!).ShouldBe(C.CatalogueTotal);
    }

    [Fact]
    public async Task The_catalogue_is_built_again_when_the_computation_cache_is_refreshed()
    {
        var client = factory.CreateHttpsClient();
        ((int)(await client.CallForJsonAsync(Route))!["total"]!).ShouldBe(C.CatalogueTotal); // built and kept

        var cache = factory.Services.GetRequiredService<ILocalCacheCollection<Computation>>();
        var all = cache.GetAll().ToList();
        try
        {
            cache.Overwrite(all.Where(x => x.Name != C.Tennis && !SportCatalogueNames.StuntCheerPositions.Contains(x.Name)));
            await PublishCacheRefreshedAsync();

            var catalog = (await client.CallForJsonAsync(Route))!;
            ((int)catalog["total"]!).ShouldBe(C.CatalogueTotal - 2);
            catalog["sports"]!.Select(x => (string)x["key"]!).ShouldNotContain(C.Tennis);
            catalog["sports"]!.Select(x => (string)x["key"]!).ShouldNotContain("stunt_cheer");
        }
        finally
        {
            await factory.Jobs.RunAsync(typeof(ComputationsCacheRefreshJob));
        }

        ((int)(await client.CallForJsonAsync(Route))!["total"]!).ShouldBe(C.CatalogueTotal);
    }

    [Fact]
    public async Task Plays_are_answered_CatalogNotReady_not_UnknownSport_before_the_catalogue_is_ready()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();

        await WithEmptyComputationCacheAsync(async () =>
        {
            await NotReadyAsync(parent.Client, "athletes/createAthlete", NewAthlete(plays: [new { sport = "volleyball" }]));
            await NotReadyAsync(parent.Client, "athletes/updateAthlete", Update(id, [new { sport = "football", position = "football_quarterback" }]));

            // Nothing to check without plays.
            await parent.Client.CreateAthleteAsync(NewAthlete(plays: []));
        });

        await parent.Client.CallForJsonAsync("athletes/updateAthlete", Update(id, [new { sport = "football", position = "football_quarterback" }]));
    }

    private static object Update(Guid athleteId, object[] plays)
        => new { athleteId, name = "Robin", birthYear = DateTime.UtcNow.Year - 12, birthMonth = 3, gender = "Female", colour = "blue", plays };

    private static async Task NotReadyAsync(HttpClient client, string route, object body)
    {
        using var response = await client.CallAsync(route, body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, text);
        ((string)JObject.Parse(text)["code"]!).ShouldBe(SportCatalogErrorCodes.CatalogNotReady, text);
    }

    private static JToken Row(JToken catalog, string key) => catalog["sports"]!.Single(x => (string)x["key"]! == key);

    /// <summary>The state of the first seconds after a start: no computation loaded, no catalogue built.</summary>
    private async Task WithEmptyComputationCacheAsync(Func<Task> test)
    {
        var cache = factory.Services.GetRequiredService<ILocalCacheCollection<Computation>>();
        var catalogService = factory.Services.GetRequiredService<ISportCatalogService>();
        try
        {
            cache.Clear();
            catalogService.Invalidate();
            catalogService.IsReady.ShouldBeFalse();

            await test();
        }
        finally
        {
            await factory.Jobs.RunAsync(typeof(ComputationsCacheRefreshJob));
        }

        catalogService.IsReady.ShouldBeTrue();
    }

    private async Task PublishCacheRefreshedAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMediator>().Publish(new ComputationsCacheRefreshedEvent());
    }
}
