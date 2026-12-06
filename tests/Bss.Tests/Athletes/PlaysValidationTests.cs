using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;

namespace Bss.Tests.Athletes;

/// <summary>
/// Plays against the sport catalogue (01-base B4) in CreateAthlete and UpdateAthlete: PlaysInvalid with
/// errorData.reason UnknownSport or UnknownPosition. (CatalogNotReady before the catalogue is ready: SportCatalogApiTests.)
/// </summary>
[Collection(AthletesCollection.Name)]
public class PlaysValidationTests(AthletesAppFactory factory)
{
    private const string Create = "athletes/createAthlete";

    public static TheoryData<object, string> UnknownPositions() => new()
    {
        { new { sport = "volleyball", position = "football_quarterback" }, "volleyball" },  // another group's position
        { new { sport = "swimming", position = "volleyball_setter" }, "swimming" },         // a sport without positions
        { new { sport = "volleyball", position = "setter" }, "volleyball" },                // the short form
        { new { sport = "volleyball", position = "volleyball" }, "volleyball" },            // the sport's own computation
        { new { sport = "football", position = "football" }, "football" },
    };

    [Theory]
    [MemberData(nameof(UnknownPositions))]
    public async Task A_position_that_isnt_one_of_the_sports_positions_is_UnknownPosition(object play, string sport)
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync(Create, NewAthlete(plays: [play]), "PlaysInvalid");

        var data = error["errorData"]!;
        ((string)data["reason"]!).ShouldBe("UnknownPosition");
        ((string)data["index"]!).ShouldBe("0");
        ((string)data["sport"]!).ShouldBe(sport);
        ((string)data["position"]!).ShouldBe((string)JObject.FromObject(play)["position"]!);
        (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
    }

    [Fact]
    public async Task UnknownPosition_lists_the_sports_positions()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var volleyball = await parent.Client.CallForErrorAsync(Create,
            NewAthlete(plays: [new { sport = "volleyball", position = "setter" }]), "PlaysInvalid");
        var swimming = await parent.Client.CallForErrorAsync(Create,
            NewAthlete(plays: [new { sport = "swimming", position = "volleyball_setter" }]), "PlaysInvalid");

        ((string)volleyball["errorData"]!["positions"]!).Split(',').ShouldBe(SportCatalogueNames.VolleyballPositions);
        ((string)swimming["errorData"]!["positions"]!).ShouldBe(string.Empty);
    }

    [Theory]
    [InlineData("quidditch")]
    [InlineData("volleyball_setter")] // a position is not a sport row
    [InlineData("test_volleyball")]
    public async Task A_sport_that_isnt_a_catalogue_row_is_UnknownSport(string sport)
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync(Create, NewAthlete(plays: [new { sport }]), "PlaysInvalid");

        ((string)error["errorData"]!["reason"]!).ShouldBe("UnknownSport");
        ((string)error["errorData"]!["index"]!).ShouldBe("0");
        ((string)error["errorData"]!["sport"]!).ShouldBe(sport);
    }

    [Fact]
    public async Task The_index_names_the_first_entry_refused()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync(Create, NewAthlete(plays:
        [
            new { sport = "swimming" },
            new { sport = "volleyball", position = "libero" },
            new { sport = "football", position = "football_pitcher" },
            new { sport = "quidditch" },
        ]), "PlaysInvalid");

        ((string)error["errorData"]!["index"]!).ShouldBe("2");
        ((string)error["errorData"]!["reason"]!).ShouldBe("UnknownPosition");
    }

    [Fact]
    public async Task Catalogue_entries_are_accepted_and_stored_as_sent()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        object[] plays =
        [
            new { sport = "football", position = "football_quarterback" },
            new { sport = "volleyball", position = "libero" },
            new { sport = "volleyball" },
            new { sport = "stunt_cheer" },
            new { sport = AthletesTestCatalogue.Sprint }, // a sport an admin added: standalone, no code change
        ];

        var athlete = await parent.Client.CreateAthleteAsync(NewAthlete(plays: plays));

        athlete["plays"]!.ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """[{"sport":"football","position":"football_quarterback"},{"sport":"volleyball","position":"libero"},"""
            + """{"sport":"volleyball","position":null},{"sport":"stunt_cheer","position":null},{"sport":"test_sprint","position":null}]""");
    }

    [Fact]
    public async Task UpdateAthlete_checks_plays_against_the_catalogue_too()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync(NewAthlete(plays: [new { sport = "volleyball", position = "volleyball_setter" }]));

        var error = await parent.Client.CallForErrorAsync("athletes/updateAthlete", Update(id, [new { sport = "volleyball", position = "setter" }]), "PlaysInvalid");
        ((string)error["errorData"]!["reason"]!).ShouldBe("UnknownPosition");

        error = await parent.Client.CallForErrorAsync("athletes/updateAthlete", Update(id, [new { sport = "quidditch" }]), "PlaysInvalid");
        ((string)error["errorData"]!["reason"]!).ShouldBe("UnknownSport");

        var updated = (await parent.Client.CallForJsonAsync("athletes/updateAthlete",
            Update(id, [new { sport = "softball", position = "softball_catcher" }])))!;
        ((string)updated["plays"]![0]!["position"]!).ShouldBe("softball_catcher");
    }

    [Fact]
    public async Task Shape_errors_come_first_and_say_so()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync(Create,
            NewAthlete(plays: [new { sport = "Volleyball" }]), "PlaysInvalid");

        ((string)error["errorData"]!["reason"]!).ShouldBe("Shape");
        ((string)error["errorData"]!["max"]!).ShouldBe("5");
    }

    private static object Update(Guid athleteId, object[] plays)
        => new { athleteId, name = "Robin", birthYear = DateTime.UtcNow.Year - 12, birthMonth = 3, gender = "Female", colour = "blue", plays };
}
