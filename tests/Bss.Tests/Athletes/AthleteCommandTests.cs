using System.Net;
using Bss.Dal;
using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Athletes;

/// <summary>CreateAthlete, UpdateAthlete, DeleteAthlete, GetAthletes, and who may call them.</summary>
[Collection(AthletesCollection.Name)]
public class AthleteCommandTests(AthletesAppFactory factory)
{
    [Fact]
    public async Task Create_returns_the_athlete_and_GetAthletes_lists_it_with_its_summary()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var year = DateTime.UtcNow.Year - 11;

        var athlete = await parent.Client.CreateAthleteAsync(NewAthlete(
            name: "  Robin  ", birthYear: year, birthMonth: 1, gender: "Female", colour: "red",
            plays: [new { sport = "volleyball", position = "volleyball_setter" }, new { sport = "swimming" }]));

        ((string)athlete["name"]!).ShouldBe("Robin");
        ((int)athlete["birthYear"]!).ShouldBe(year);
        ((int)athlete["birthMonth"]!).ShouldBe(1);
        ((string)athlete["gender"]!).ShouldBe("Female");
        ((string)athlete["colour"]!).ShouldBe("red");
        ((string)athlete["consentVersion"]!).ShouldBe("2026-12-placeholder");
        athlete["consentGivenAt"]!.Type.ShouldBe(JTokenType.Date);
        athlete["plays"]!.ToString(Newtonsoft.Json.Formatting.None)
            .ShouldBe("""[{"sport":"volleyball","position":"volleyball_setter"},{"sport":"swimming","position":null}]""");

        var list = (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!;
        ((int)list["remeasureAfterDays"]!).ShouldBe(90);
        var entry = list["athletes"]!.Single();
        ((Guid)entry["athlete"]!["id"]!).ShouldBe((Guid)athlete["id"]!);
        entry["athlete"]!["consentGivenAt"].ShouldNotBeNull();
        var latest = entry["latest"]!;
        ((int)latest["valuesCount"]!).ShouldBe(0);
        ((int)latest["notationsCount"]!).ShouldBe(0);
        ((int)latest["sharpness"]!).ShouldBe(7 + 15); // age and gender from the profile count as filled
        latest["lastHeightOn"]!.Type.ShouldBe(JTokenType.Null);
        latest["openCombineDayRequestOn"]!.Type.ShouldBe(JTokenType.Null);
    }

    [Fact]
    public async Task GetAthletes_lists_only_the_parents_own_athletes_in_family_order()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var other = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        await other.Client.CreateAthleteAsync(NewAthlete(name: "Other"));

        var first = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: "First"));
        var second = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: "Second"));
        var third = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: "Third"));

        var list = (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!;
        list["athletes"]!.Select(x => (Guid)x["athlete"]!["id"]!).ShouldBe([first, second, third]);
    }

    [Fact]
    public async Task A_parent_with_no_athletes_gets_an_empty_list()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var list = (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!;

        list["athletes"]!.ShouldBeEmpty();
        ((int)list["remeasureAfterDays"]!).ShouldBe(90);
    }

    public static TheoryData<string, object> InvalidProfiles()
    {
        var year = DateTime.UtcNow.Year;
        var month = DateTime.UtcNow.Month;
        var next = DateTime.UtcNow.AddMonths(1);
        return new TheoryData<string, object>
        {
            { "NameInvalid", NewAthlete(name: "") },
            { "NameInvalid", NewAthlete(name: "   ") },
            { "NameInvalid", NewAthlete(name: new string('a', 41)) },
            { "NameInvalid", NewAthlete(name: "Ro\nbin") },
            { "BirthDateInvalid", NewAthlete(birthMonth: 13) },
            { "BirthDateInvalid", NewAthlete(birthMonth: 0) },
            { "BirthDateInvalid", NewAthlete(birthYear: year - 26) },
            { "BirthDateInFuture", NewAthlete(birthYear: next.Year, birthMonth: next.Month) },
            { "BirthDateInFuture", NewAthlete(birthYear: year + 1, birthMonth: 1) },
            { "AgeOutOfRange", NewAthlete(birthYear: year - 4, birthMonth: month) },
            { "AgeOutOfRange", NewAthlete(birthYear: year - 19, birthMonth: month) },
            { "GenderInvalid", NewAthlete(gender: "male") },
            { "GenderInvalid", NewAthlete(gender: "Girl") },
            { "ColourInvalid", NewAthlete(colour: "gold") },
            { "ColourInvalid", NewAthlete(colour: "Blue") },
            { "PlaysInvalid", NewAthlete(plays: Enumerable.Range(0, 6).Select(i => (object)new { sport = $"sport_{i}" }).ToArray()) },
            { "PlaysInvalid", NewAthlete(plays: [new { sport = "Volleyball" }]) },
            { "PlaysInvalid", NewAthlete(plays: [new { sport = "volleyball", position = "setter " }]) },
            { "PlaysInvalid", NewAthlete(plays: [new { sport = "" }]) },
            { "PlaysInvalid", NewAthlete(plays: [new { sport = "swimming" }, new { sport = "swimming" }]) },
            { "ConsentRequired", NewAthlete(consentVersion: null) },
            { "ConsentRequired", NewAthlete(consentVersion: "  ") },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidProfiles))]
    public async Task Create_refuses_an_invalid_profile_with_a_clear_code(string code, object athlete)
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        await parent.Client.CallForErrorAsync("athletes/createAthlete", athlete, code);

        (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
    }

    [Fact]
    public async Task Create_accepts_the_edges_of_the_age_range_and_this_month()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var today = DateTime.UtcNow;

        await parent.Client.CreateAthleteAsync(NewAthlete(birthYear: today.Year - 5, birthMonth: today.Month)); // 5 exactly
        await parent.Client.CreateAthleteAsync(NewAthlete(birthYear: today.Year - 18, birthMonth: today.Month)); // 18 exactly
        await parent.Client.CreateAthleteAsync(NewAthlete(plays:
            [new { sport = "rowing" }, new { sport = "tennis" }, new { sport = "golf" }, new { sport = "diving" }, new { sport = "rugby" }]));
    }

    [Fact]
    public async Task Age_range_errors_carry_the_range()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync("athletes/createAthlete",
            NewAthlete(birthYear: DateTime.UtcNow.Year - 3), "AgeOutOfRange");

        ((string)error["errorData"]!["minAge"]!).ShouldBe("5");
        ((string)error["errorData"]!["maxAge"]!).ShouldBe("18");
    }

    [Fact]
    public async Task A_parent_can_have_at_most_ten_athletes()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        for (var i = 0; i < 10; i++)
        {
            await parent.Client.CreateAthleteAsync(NewAthlete(name: $"Kid {i}"));
        }

        var error = await parent.Client.CallForErrorAsync("athletes/createAthlete", NewAthlete(name: "Eleven"), "AthleteLimitReached");

        ((string)error["errorData"]!["limit"]!).ShouldBe("10");
    }

    [Fact]
    public async Task Update_changes_the_profile_and_keeps_the_consent()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var created = await parent.Client.CreateAthleteAsync();
        var id = (Guid)created["id"]!;

        var updated = (await parent.Client.CallForJsonAsync("athletes/updateAthlete", new
        {
            athleteId = id,
            name = "Robbie",
            birthYear = DateTime.UtcNow.Year - 10,
            birthMonth = 6,
            gender = "Male",
            colour = "teal",
            plays = new[] { new { sport = "football", position = "football_quarterback" } },
        }))!;

        ((string)updated["name"]!).ShouldBe("Robbie");
        ((string)updated["gender"]!).ShouldBe("Male");
        ((string)updated["colour"]!).ShouldBe("teal");
        ((int)updated["birthMonth"]!).ShouldBe(6);
        ((string)updated["plays"]![0]!["position"]!).ShouldBe("football_quarterback");
        ((string)updated["consentVersion"]!).ShouldBe((string)created["consentVersion"]!);
        ((DateTime)updated["consentGivenAt"]!).ShouldBe((DateTime)created["consentGivenAt"]!);
        ((DateTime)updated["updatedAt"]!).ShouldBeGreaterThanOrEqualTo((DateTime)created["updatedAt"]!);
    }

    [Fact]
    public async Task Update_refuses_a_birth_month_in_the_future()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        var next = DateTime.UtcNow.AddMonths(1);

        await parent.Client.CallForErrorAsync("athletes/updateAthlete", new
        {
            athleteId = id, name = "Robin", birthYear = next.Year, birthMonth = next.Month,
            gender = "Female", colour = "blue", plays = Array.Empty<object>(),
        }, "BirthDateInFuture");
    }

    [Fact]
    public async Task Delete_answers_204_and_removes_the_athlete_and_its_values()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        await parent.Client.SaveValuesAsync(id, Value(C.Height, "150"));

        using (var response = await parent.Client.CallAsync("athletes/deleteAthlete", new { athleteId = id }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
        }

        (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            (await db.AthleteMeasureValues.CountAsync(x => x.AthleteId == id)).ShouldBe(0);
        }

        using var again = await parent.Client.CallAsync("athletes/deleteAthlete", new { athleteId = id });
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_deletion_guard_can_refuse_with_errorData_and_nothing_is_deleted()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        factory.DeletionGuard.Open.Add(id);

        var error = await parent.Client.CallForErrorAsync("athletes/deleteAthlete", new { athleteId = id }, "CombineDayOpen");

        ((string)error["errorData"]!["requestedOn"]!).ShouldBe(TestDeletionGuardAdapter.RequestedOn);
        (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.Count().ShouldBe(1);
    }

    [Fact]
    public async Task With_cancelOpenCombineDay_the_guards_changes_are_saved_with_the_delete()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        factory.DeletionGuard.Open.Add(id);

        using (var response = await parent.Client.CallAsync("athletes/deleteAthlete", new { athleteId = id, cancelOpenCombineDay = true }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await parent.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        (await db.UserMeasureValues.CountAsync(x => x.UserId == id && x.Name == "cancelled-with-delete")).ShouldBe(1);
    }

    [Theory]
    [InlineData("athletes/getAthletes")]
    [InlineData("athletes/createAthlete")]
    [InlineData("athletes/getAthleteValues")]
    [InlineData("athletes/evaluateAthlete")]
    [InlineData("athletes/deleteAthlete")]
    public async Task Signed_out_calls_answer_401(string route)
    {
        using var response = await factory.CreateHttpsClient().CallAsync(route, new { athleteId = Guid.NewGuid() });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("athletes/getAthletes")]
    [InlineData("athletes/createAthlete")]
    [InlineData("athletes/saveAthleteValues")]
    [InlineData("athletes/evaluateAthlete")]
    public async Task Admin_only_staff_accounts_get_403(string route)
    {
        var client = factory.CreateHttpsClient();
        var staff = await client.SignInAsNewParentAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(staff.Email))!;
            (await users.RemoveFromRoleAsync(user, "User")).Succeeded.ShouldBeTrue();
            (await users.AddToRoleAsync(user, "Admin")).Succeeded.ShouldBeTrue();
        }

        await client.SignInAsync(staff.Email, staff.Password);

        using var response = await client.CallAsync(route, NewAthlete());
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetUserInfo_returns_the_user_id()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var info = (await parent.Client.CallForJsonAsync("identity/getUserInfo"))!;

        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(parent.Email))!;
        ((Guid)info["userId"]!).ShouldBe(user.Id);
    }

    [Fact]
    public async Task A_security_stamp_change_ends_every_other_session_at_once()
    {
        var first = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var second = factory.CreateHttpsClient();
        await second.SignInAsync(first.Email, first.Password);
        await second.CreateAthleteAsync();

        // What a password change, "sign out everywhere" or account deletion does to the account.
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(first.Email))!;
            (await users.UpdateSecurityStampAsync(user)).Succeeded.ShouldBeTrue();
        }

        using (var response = await second.CallAsync("athletes/createAthlete", NewAthlete()))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using (var response = await first.Client.CallAsync("athletes/getAthletes"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        await second.SignInAsync(first.Email, first.Password);
        (await second.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.Count().ShouldBe(1);
    }
}
