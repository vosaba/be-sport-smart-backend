using System.Net;
using Bss.Tests.Infrastructure;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Athletes;

/// <summary>Parent B can't read, change, evaluate or delete parent A's athlete: every command answers 404.</summary>
[Collection(AthletesCollection.Name)]
public class AthleteOwnershipTests(AthletesAppFactory factory)
{
    public static TheoryData<string, Func<Guid, object>> Commands() => new()
    {
        { "athletes/getAthleteValues", id => new { athleteId = id, includeHistory = true } },
        { "athletes/saveAthleteValues", id => new { athleteId = id, values = new[] { Value(C.Height, "160") } } },
        { "athletes/evaluateAthlete", id => new { athleteId = id } },
        { "athletes/updateAthlete", id => new { athleteId = id, name = "Taken", birthYear = DateTime.UtcNow.Year - 12, birthMonth = 3, gender = "Male", colour = "red", plays = Array.Empty<object>() } },
        { "athletes/deleteAthlete", id => new { athleteId = id, cancelOpenCombineDay = true } },
        { "athletes/getAthleteShareLink", id => new { athleteId = id } },
        { "athletes/createAthleteShareLink", id => new { athleteId = id, replace = true } },
        { "athletes/revokeAthleteShareLink", id => new { athleteId = id } },
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Another_parents_athlete_answers_404_and_stays_unchanged(string route, Func<Guid, object> body)
    {
        var a = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var b = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await a.Client.CreateAthleteIdAsync(NewAthlete(name: "Robin"));
        await a.Client.SaveValuesAsync(id, Value(C.Height, "150"));

        using (var response = await b.Client.CallAsync(route, body(id)))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        var list = (await a.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!;
        ((string)list.Single()["athlete"]!["name"]!).ShouldBe("Robin");
        var values = (Newtonsoft.Json.Linq.JObject)(await a.Client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = id }))!;
        ((string)values.Latest(C.Height)!["value"]!).ShouldBe("150");
        (await b.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task A_made_up_id_answers_404(string route, Func<Guid, object> body)
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        using var response = await parent.Client.CallAsync(route, body(Guid.NewGuid()));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
