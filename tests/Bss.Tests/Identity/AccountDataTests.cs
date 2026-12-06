using System.Net;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Identity.Data;
using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Bss.UserValues.Data;
using Bss.UserValues.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Identity;

/// <summary>
/// G4-C2: "download my data" (ExportMyData) and account deletion (DeleteAccount). A delete renews the security stamp
/// first, so after a delete call (even a failed one) a test signs in again before any further call as that user
/// (01-base B2 "Sign-in freshness"). Deletes only ever touch accounts made by the test itself.
/// </summary>
[Collection(AccountDataCollection.Name)]
public class AccountDataTests(AccountDataAppFactory factory)
{
    private const string Export = "identity/exportMyData";
    private const string Delete = "identity/deleteAccount";

    /// <summary>A parent with one athlete (two value rows), a legacy row and a display name. Names are unique markers.</summary>
    private sealed record Family(TestParent Parent, Guid UserId, Guid AthleteId, string DisplayName, string AthleteName, string LegacyValue);

    private static string Marker(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private async Task<Guid> UserIdAsync(HttpClient client)
        => (Guid)(await client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;

    private async Task<Family> NewFamilyAsync()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var userId = await UserIdAsync(parent.Client);
        var displayName = Marker("Dn");
        var athleteName = Marker("Zq");
        var legacyValue = Random.Shared.Next(100000, 999999).ToString();

        await parent.Client.CallForJsonAsync("identity/updateProfile", new { displayName });
        var athleteId = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: athleteName,
            plays: [new { sport = "volleyball", position = C.Setter }]));
        await parent.Client.SaveValuesAsync(athleteId, Value(C.Height, "150", Today.AddDays(-10)), Notation(C.Weight, "NotSure", Today));

        using var scope = factory.Services.CreateScope();
        var legacy = scope.ServiceProvider.GetRequiredService<IUserValuesDbContext>();
        legacy.Push(new UserMeasureValue(userId, C.Height, legacyValue));
        await legacy.SaveChangesAsync();

        return new Family(parent, userId, athleteId, displayName, athleteName, legacyValue);
    }

    /// <summary>A signed-in account without a password (as Google or GitHub sign-in makes them).</summary>
    private async Task<TestParent> NewParentWithoutPasswordAsync()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var userId = await UserIdAsync(parent.Client);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Bss.Dal.IdentityDbContext>();
        (await db.Users.Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PasswordHash, (string?)null))).ShouldBe(1);

        return parent;
    }

    private sealed record Stored(bool User, int Athletes, int Values, int Legacy, int RefreshTokens);

    private async Task<Stored> StoredAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var athletes = services.GetRequiredService<IAthletesDbContext>();
        var athleteIds = await athletes.Athletes.Where(x => x.ParentUserId == userId).Select(x => x.Id).ToListAsync();

        return new Stored(
            await services.GetRequiredService<IIdentityDbContext>().Users.AnyAsync(x => x.Id == userId),
            athleteIds.Count,
            await athletes.AthleteMeasureValues.CountAsync(x => athleteIds.Contains(x.AthleteId)),
            await services.GetRequiredService<IUserValuesDbContext>().UserMeasureValues.CountAsync(x => x.UserId == userId),
            await services.GetRequiredService<IIdentityDbContext>().RefreshTokens.CountAsync(x => x.UserId == userId));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string route, object? body = null)
    {
        using var response = await client.CallAsync(route, body);
        return response.StatusCode;
    }

    private async Task<bool> SignInWorksAsync(string email, string password)
        => await StatusAsync(factory.CreateHttpsClient(), "identity/signIn", new { email, password }) == HttpStatusCode.OK;

    private static async Task DeleteOkAsync(HttpClient client, object body)
    {
        using var response = await client.CallAsync(Delete, body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, text);
        text.ShouldBeEmpty();
    }

    // ---- Export ----

    [Fact]
    public async Task Export_holds_the_parents_account_athletes_values_and_legacy_rows_and_nothing_of_another_parent()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();

        using var response = await a.Parent.Client.CallAsync(Export);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var file = JObject.Parse(text);

        ((DateTime)file["exportedAt"]!).ShouldBe(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        var account = (JObject)file["account"]!;
        account.Properties().Select(x => x.Name).ToArray().ShouldBe(new[] { "email", "displayName", "hasPassword" });
        ((string?)account["email"]).ShouldBe(a.Parent.Email);
        ((string?)account["displayName"]).ShouldBe(a.DisplayName);
        ((bool)account["hasPassword"]!).ShouldBeTrue();

        var sections = (JObject)file["sections"]!;
        sections.Properties().Select(x => x.Name).ToArray().ShouldBe(new[] { "combineDayRequests", "legacyMeasureValues", "notifications", "shareLinks", "athletes", ProbeAccountDataContributor.Name });

        var legacy = sections["legacyMeasureValues"]!.ShouldHaveSingleItem();
        ((string?)legacy["measure"]).ShouldBe(C.Height);
        ((string?)legacy["value"]).ShouldBe(a.LegacyValue);

        var athlete = (JObject)sections["athletes"]!.ShouldHaveSingleItem();
        athlete.Properties().Select(x => x.Name).ShouldBe(
            ["id", "name", "birthYear", "birthMonth", "gender", "colour", "plays", "consentGivenAt", "consentVersion", "createdAt", "updatedAt", "values"],
            ignoreOrder: true);
        ((Guid)athlete["id"]!).ShouldBe(a.AthleteId);
        ((string?)athlete["name"]).ShouldBe(a.AthleteName);
        ((int)athlete["birthMonth"]!).ShouldBe(3);
        ((string?)athlete["gender"]).ShouldBe("Female");
        ((string?)athlete["colour"]).ShouldBe("blue");
        ((string?)athlete["consentVersion"]).ShouldBe("2026-12-placeholder");
        var play = athlete["plays"]!.ShouldHaveSingleItem();
        ((string?)play["sport"]).ShouldBe("volleyball");
        ((string?)play["position"]).ShouldBe(C.Setter);

        var values = athlete["values"]!.ToList();
        values.Count.ShouldBe(2);
        var height = values.Single(x => (string?)x["measure"] == C.Height);
        ((string?)height["value"]).ShouldBe("150");
        ((string?)height["measuredOn"]).ShouldBe(Day(Today.AddDays(-10)));
        ((string?)height["source"]).ShouldBe("Home");
        height["createdAt"].ShouldNotBeNull();
        var weight = values.Single(x => (string?)x["measure"] == C.Weight);
        weight["value"]!.Type.ShouldBe(JTokenType.Null);
        ((string?)weight["notation"]).ShouldBe("NotSure");

        // Nothing of parent B.
        foreach (var other in new[] { b.Parent.Email, b.DisplayName, b.AthleteName, b.LegacyValue, b.UserId.ToString(), b.AthleteId.ToString() })
        {
            text.ShouldNotContain(other, Case.Insensitive);
        }
    }

    [Fact]
    public async Task Export_holds_no_password_hash_security_stamp_tokens_or_user_id()
    {
        var a = await NewFamilyAsync();
        var text = (await a.Parent.Client.CallForJsonAsync(Export))!.ToString();

        using var scope = factory.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(a.UserId.ToString()))!;
        var tokens = await scope.ServiceProvider.GetRequiredService<IIdentityDbContext>().RefreshTokens
            .Where(x => x.UserId == a.UserId).Select(x => x.Token).ToListAsync();
        tokens.ShouldNotBeEmpty();

        foreach (var secret in new[] { user.PasswordHash!, user.SecurityStamp!, user.ConcurrencyStamp!, a.Parent.Password, a.UserId.ToString() }.Concat(tokens))
        {
            text.ShouldNotContain(secret);
        }

        foreach (var key in new[] { "passwordHash", "securityStamp", "concurrencyStamp", "token", "refreshToken", "userId", "parentUserId" })
        {
            text.ShouldNotContain($"\"{key}\"", Case.Insensitive);
        }
    }

    [Fact]
    public async Task Export_for_a_parent_without_athletes_has_empty_sections()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var file = (await parent.Client.CallForJsonAsync(Export))!;

        file["account"]!["displayName"]!.Type.ShouldBe(JTokenType.Null);
        ((JArray)file["sections"]!["athletes"]!).ShouldBeEmpty();
        ((JArray)file["sections"]!["legacyMeasureValues"]!).ShouldBeEmpty();
    }

    [Fact]
    public async Task Export_for_an_account_without_a_password_says_so()
    {
        var parent = await NewParentWithoutPasswordAsync();

        var file = (await parent.Client.CallForJsonAsync(Export))!;

        ((bool)file["account"]!["hasPassword"]!).ShouldBeFalse();
        ((string?)file["account"]!["email"]).ShouldBe(parent.Email);
    }

    // ---- Delete ----

    [Fact]
    public async Task Delete_with_a_wrong_password_deletes_nothing_and_keeps_the_session()
    {
        var a = await NewFamilyAsync();
        var before = await StoredAsync(a.UserId);

        var error = await a.Parent.Client.CallForErrorAsync(Delete, new { password = a.Parent.Password + "x" }, "PasswordIncorrect");

        ((string?)error["errorMessage"]).ShouldBe("That password isn't right.");
        (await StoredAsync(a.UserId)).ShouldBe(before);
        (await StatusAsync(a.Parent.Client, "identity/getAccount")).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_without_a_password_on_a_password_account_is_refused_and_not_counted()
    {
        var a = await NewFamilyAsync();
        var before = await StoredAsync(a.UserId);

        await a.Parent.Client.CallForErrorAsync(Delete, new { confirmEmail = a.Parent.Email }, "InvalidRequest");
        await a.Parent.Client.CallForErrorAsync(Delete, new { password = "" }, "InvalidRequest");

        (await StoredAsync(a.UserId)).ShouldBe(before);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await users.GetAccessFailedCountAsync((await users.FindByIdAsync(a.UserId.ToString()))!)).ShouldBe(0);
    }

    [Fact]
    public async Task Delete_with_the_right_password_removes_everything_of_the_parent_and_nothing_of_another()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var bBefore = await StoredAsync(b.UserId);
        var aBefore = await StoredAsync(a.UserId);
        (aBefore.User, aBefore.Athletes, aBefore.Values, aBefore.Legacy).ShouldBe((true, 1, 2, 1));
        aBefore.RefreshTokens.ShouldBeGreaterThan(0);

        await DeleteOkAsync(a.Parent.Client, new { password = a.Parent.Password });

        (await StoredAsync(a.UserId)).ShouldBe(new Stored(false, 0, 0, 0, 0));
        (await StoredAsync(b.UserId)).ShouldBe(bBefore);
        (await StatusAsync(b.Parent.Client, "identity/getAccount")).ShouldBe(HttpStatusCode.OK);

        // This device is signed out, and the account is gone.
        (await StatusAsync(a.Parent.Client, "identity/getAccount")).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(a.Parent.Client, "athletes/getAthletes")).ShouldBe(HttpStatusCode.Unauthorized);
        (await SignInWorksAsync(a.Parent.Email, a.Parent.Password)).ShouldBeFalse();
    }

    [Fact]
    public async Task Another_session_of_the_deleted_account_is_signed_out_at_once_and_cannot_add_an_athlete()
    {
        var a = await NewFamilyAsync();
        var second = factory.CreateHttpsClient();
        await second.SignInAsync(a.Parent.Email, a.Parent.Password);
        (await StatusAsync(second, "athletes/getAthletes")).ShouldBe(HttpStatusCode.OK);

        await DeleteOkAsync(a.Parent.Client, new { password = a.Parent.Password });

        (await StatusAsync(second, "athletes/createAthlete", NewAthlete(name: "Late"))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(second, "identity/exportMyData")).ShouldBe(HttpStatusCode.Unauthorized);
        (await StoredAsync(a.UserId)).ShouldBe(new Stored(false, 0, 0, 0, 0));
    }

    [Fact]
    public async Task Delete_of_an_account_without_a_password_needs_its_email()
    {
        var parent = await NewParentWithoutPasswordAsync();
        var userId = await UserIdAsync(parent.Client);
        await parent.Client.CreateAthleteIdAsync();

        foreach (var wrong in new[] { "someone-else@parents.test", "", "  " })
        {
            var error = await parent.Client.CallForErrorAsync(Delete, new { confirmEmail = wrong }, "EmailMismatch");
            ((string?)error["errorMessage"]).ShouldBe("That email doesn't match.");
        }

        // A password is no way around it (the account has none).
        await parent.Client.CallForErrorAsync(Delete, new { password = parent.Password }, "EmailMismatch");
        (await StoredAsync(userId)).Athletes.ShouldBe(1);
        (await StoredAsync(userId)).User.ShouldBeTrue();

        await DeleteOkAsync(parent.Client, new { confirmEmail = "  " + parent.Email.ToUpperInvariant() + " " });

        (await StoredAsync(userId)).ShouldBe(new Stored(false, 0, 0, 0, 0));
        (await StatusAsync(parent.Client, "identity/getAccount")).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_failure_halfway_keeps_all_core_data_and_a_second_try_after_signing_in_again_finishes_the_job()
    {
        var a = await NewFamilyAsync();
        var before = await StoredAsync(a.UserId);
        factory.Probe.FailOnce[a.UserId] = true;

        using (var response = await a.Parent.Client.CallAsync(Delete, new { password = a.Parent.Password }))
        {
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, text);
            var error = JObject.Parse(text);
            ((string?)error["code"]).ShouldBe("DeleteAccountIncomplete");
            ((string?)error["errorData"]!["step"]).ShouldBe("data");
            text.ShouldNotContain(a.AthleteName, Case.Insensitive);
        }

        // The probe runs after the athletes section: the athletes' delete was rolled back with it.
        (await StoredAsync(a.UserId)).ShouldBe(before);

        // The stamp changed before the failure: this device is signed out. Sign in again, delete again.
        (await StatusAsync(a.Parent.Client, "identity/getAccount")).ShouldBe(HttpStatusCode.Unauthorized);
        await a.Parent.Client.SignInAsync(a.Parent.Email, a.Parent.Password);
        await DeleteOkAsync(a.Parent.Client, new { password = a.Parent.Password });

        (await StoredAsync(a.UserId)).ShouldBe(new Stored(false, 0, 0, 0, 0));
        factory.Probe.DeleteCalls.Count(x => x == a.UserId).ShouldBe(2);
    }

    [Fact]
    public async Task Admin_accounts_are_refused()
    {
        var client = factory.CreateHttpsClient();
        var admin = await client.SignInAsNewAdminAsync(factory);
        var userId = await UserIdAsync(client);

        var error = await client.CallForErrorAsync(Delete, new { password = admin.Password }, "AdminAccount");

        ((string?)error["errorMessage"]).ShouldBe("Admin accounts are removed by another admin.");
        (await StoredAsync(userId)).User.ShouldBeTrue();
        (await StatusAsync(client, "identity/getAccount")).ShouldBe(HttpStatusCode.OK);
        factory.Probe.DeleteCalls.ShouldNotContain(userId);
    }

    [Fact]
    public async Task Wrong_passwords_count_toward_the_lockout_and_a_locked_account_is_not_deleted()
    {
        var a = await NewFamilyAsync();
        var wrong = new { password = a.Parent.Password + "x" };

        for (var i = 1; i <= 4; i++)
        {
            await a.Parent.Client.CallForErrorAsync(Delete, wrong, "PasswordIncorrect");
        }

        await a.Parent.Client.CallForErrorAsync(Delete, wrong, "TooManyTries");
        var error = await a.Parent.Client.CallForErrorAsync(Delete, new { password = a.Parent.Password }, "TooManyTries");

        int.Parse((string)error["errorData"]!["retryAfterSeconds"]!).ShouldBeInRange(1, 300);
        (await StoredAsync(a.UserId)).User.ShouldBeTrue();
        (await StoredAsync(a.UserId)).Athletes.ShouldBe(1);
    }

    [Theory]
    [InlineData(Export)]
    [InlineData(Delete)]
    public async Task Signed_out_calls_answer_401(string route)
    {
        (await StatusAsync(factory.CreateHttpsClient(), route, new { password = "x", confirmEmail = "x@parents.test" }))
            .ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Names_emails_and_passwords_never_reach_the_logs()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var noPassword = await NewParentWithoutPasswordAsync();

        await a.Parent.Client.CallForJsonAsync(Export);
        await a.Parent.Client.CallForErrorAsync(Delete, new { password = a.Parent.Password + "x" }, "PasswordIncorrect");
        await noPassword.Client.CallForErrorAsync(Delete, new { confirmEmail = b.Parent.Email }, "EmailMismatch");
        factory.Probe.FailOnce[a.UserId] = true;
        (await StatusAsync(a.Parent.Client, Delete, new { password = a.Parent.Password })).ShouldBe(HttpStatusCode.InternalServerError);
        await a.Parent.Client.SignInAsync(a.Parent.Email, a.Parent.Password);
        await DeleteOkAsync(a.Parent.Client, new { password = a.Parent.Password });

        foreach (var secret in new[] { a.AthleteName, a.DisplayName, a.Parent.Email, a.Parent.Password, b.Parent.Email, noPassword.Email })
        {
            factory.Logs.Lines.ShouldNotContain(x => x.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Swagger_lists_both_commands_for_the_frontends_generated_types()
    {
        using var response = await factory.CreateHttpsClient().GetAsync("/swagger/v1/swagger.json");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);

        var paths = (JObject)JObject.Parse(text)["paths"]!;
        paths.Properties().Select(x => x.Name).ShouldContain("/api/v1/identity/exportMyData");
        paths.Properties().Select(x => x.Name).ShouldContain("/api/v1/identity/deleteAccount");
        var schemas = (JObject)JObject.Parse(text)["components"]!["schemas"]!;
        schemas.Properties().Select(x => x.Name).ShouldContain("DeleteAccountRequest");
        schemas.Properties().Select(x => x.Name).ShouldContain("AccountDataExport");
    }

    // ---- The runner (IAccountData) ----

    [Fact]
    public async Task Deleting_twice_does_nothing_the_second_time()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var bBefore = await StoredAsync(b.UserId);

        for (var i = 0; i < 2; i++)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IAccountData>().DeleteAsync(a.UserId, default);
        }

        var after = await StoredAsync(a.UserId);
        (after.Athletes, after.Values, after.Legacy).ShouldBe((0, 0, 0));
        after.User.ShouldBeTrue(); // the runner leaves the Identity account to its caller
        (await StoredAsync(b.UserId)).ShouldBe(bBefore);
    }
}
