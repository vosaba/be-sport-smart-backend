using System.Net;
using Bss.Identity.Data;
using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;

namespace Bss.Tests.Identity;

/// <summary>
/// G4-C1 account API: GetAccount, UpdateProfile, ChangePassword. A ChangePassword renews the security stamp, so every
/// test signs its client in again after one before any further call (01-base B2 "Sign-in freshness"), except the one
/// test that checks RefreshSignInAsync keeps this device signed in.
/// </summary>
[Collection(AppCollection.Name)]
public class AccountTests(BssAppFactory factory)
{
    private const string GetAccount = "identity/getAccount";
    private const string UpdateProfile = "identity/updateProfile";
    private const string ChangePassword = "identity/changePassword";

    private static string NewPassword() => $"Nw-{Guid.NewGuid().ToString("N")[..12]}-b2!";

    private async Task<Guid> UserIdAsync(TestParent parent)
        => (Guid)(await parent.Client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;

    private async Task<int> RefreshTokenCountAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IIdentityDbContext>();
        return await db.RefreshTokens.CountAsync(x => x.UserId == userId);
    }

    private async Task<bool> PasswordWorksAsync(string email, string password)
    {
        using var response = await factory.CreateHttpsClient().CallAsync("identity/signIn", new { email, password });
        return response.StatusCode == HttpStatusCode.OK;
    }

    private async Task<bool> StoredPasswordIsAsync(string email, string password)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await users.CheckPasswordAsync((await users.FindByEmailAsync(email))!, password);
    }

    /// <summary>
    /// A signed-in account without a password, as Google or GitHub sign-in creates them: the hash is cleared in the
    /// database directly, so the security stamp (and the client's session) stays as it was.
    /// </summary>
    private async Task<TestParent> SignInAsNewParentWithoutPasswordAsync()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var userId = await UserIdAsync(parent);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Bss.Dal.IdentityDbContext>();
        (await db.Users.Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PasswordHash, (string?)null))).ShouldBe(1);

        return parent;
    }

    [Fact]
    public async Task GetAccount_answers_the_signed_in_parents_account()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var account = (await parent.Client.CallForJsonAsync(GetAccount))!;

        ((string?)account["email"]).ShouldBe(parent.Email);
        account["displayName"]!.Type.ShouldBe(JTokenType.Null);
        ((bool)account["hasPassword"]!).ShouldBeTrue();
        ((bool)account["isAdmin"]!).ShouldBeFalse();
    }

    [Fact]
    public async Task GetAccount_says_when_the_account_has_no_password()
    {
        var parent = await SignInAsNewParentWithoutPasswordAsync();

        var account = (await parent.Client.CallForJsonAsync(GetAccount))!;

        ((string?)account["email"]).ShouldBe(parent.Email);
        ((bool)account["hasPassword"]!).ShouldBeFalse();
    }

    [Fact]
    public async Task GetAccount_marks_admins()
    {
        var client = factory.CreateHttpsClient();
        await client.SignInAsNewAdminAsync(factory);

        ((bool)(await client.CallForJsonAsync(GetAccount))!["isAdmin"]!).ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateProfile_trims_the_name_and_answers_the_account()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var answer = (await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName = "  Dana Parker \t" }))!;

        ((string?)answer["displayName"]).ShouldBe("Dana Parker");
        ((string?)answer["email"]).ShouldBe(parent.Email);
        ((bool)answer["hasPassword"]!).ShouldBeTrue();
        ((string?)(await parent.Client.CallForJsonAsync(GetAccount))!["displayName"]).ShouldBe("Dana Parker");
    }

    [Fact]
    public async Task UpdateProfile_takes_60_characters_and_refuses_61()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var sixty = new string('a', 59) + "é";

        ((string?)(await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName = sixty }))!["displayName"]).ShouldBe(sixty);

        var error = await parent.Client.CallForErrorAsync(UpdateProfile, new { displayName = sixty + "b" }, "DisplayNameInvalid");
        ((string?)error["errorData"]!["maxLength"]).ShouldBe("60");
        ((string?)(await parent.Client.CallForJsonAsync(GetAccount))!["displayName"]).ShouldBe(sixty);

        // Control characters (a line break inside the name) are refused too.
        await parent.Client.CallForErrorAsync(UpdateProfile, new { displayName = "Dana\nParker" }, "DisplayNameInvalid");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task UpdateProfile_with_an_empty_name_clears_it(string? displayName)
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName = "Dana" });

        var answer = (await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName }))!;

        answer["displayName"]!.Type.ShouldBe(JTokenType.Null);
        (await parent.Client.CallForJsonAsync(GetAccount))!["displayName"]!.Type.ShouldBe(JTokenType.Null);
    }

    [Fact]
    public async Task UpdateProfile_changes_only_the_signed_in_parent()
    {
        var a = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var b = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        await b.Client.CallForJsonAsync(UpdateProfile, new { displayName = "Parent B" });

        await a.Client.CallForJsonAsync(UpdateProfile, new { displayName = "Parent A" });

        ((string?)(await b.Client.CallForJsonAsync(GetAccount))!["displayName"]).ShouldBe("Parent B");
        ((string?)(await a.Client.CallForJsonAsync(GetAccount))!["displayName"]).ShouldBe("Parent A");
    }

    [Fact]
    public async Task UpdateProfile_keeps_other_sessions_signed_in()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var second = factory.CreateHttpsClient();
        await second.SignInAsync(parent.Email, parent.Password);

        await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName = "Dana" });

        ((string?)(await second.CallForJsonAsync(GetAccount))!["displayName"]).ShouldBe("Dana");
    }

    [Fact]
    public async Task ChangePassword_with_a_wrong_current_password_changes_nothing()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var newPassword = NewPassword();

        await parent.Client.CallForErrorAsync(ChangePassword,
            new { currentPassword = parent.Password + "x", newPassword }, "PasswordIncorrect");

        (await PasswordWorksAsync(parent.Email, parent.Password)).ShouldBeTrue();
        (await PasswordWorksAsync(parent.Email, newPassword)).ShouldBeFalse();
        (await parent.Client.CallAsync(GetAccount)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_with_the_right_password_switches_passwords_and_deletes_refresh_tokens()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var userId = await UserIdAsync(parent);
        (await RefreshTokenCountAsync(userId)).ShouldBeGreaterThan(0);
        var newPassword = NewPassword();

        using (var response = await parent.Client.CallAsync(ChangePassword, new { currentPassword = parent.Password, newPassword }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        (await RefreshTokenCountAsync(userId)).ShouldBe(0);
        (await PasswordWorksAsync(parent.Email, parent.Password)).ShouldBeFalse();

        // The stamp changed: sign in again (with the new password) before any further call.
        await parent.Client.SignInAsync(parent.Email, newPassword);
        ((string?)(await parent.Client.CallForJsonAsync(GetAccount))!["email"]).ShouldBe(parent.Email);
    }

    [Fact]
    public async Task ChangePassword_ends_every_other_session_and_keeps_this_one()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var second = factory.CreateHttpsClient();
        await second.SignInAsync(parent.Email, parent.Password);
        (await second.CallAsync(GetAccount)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var response = await parent.Client.CallAsync(ChangePassword, new { currentPassword = parent.Password, newPassword = NewPassword() }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        using (var other = await second.CallAsync(GetAccount))
        {
            other.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using (var athletes = await second.CallAsync("athletes/getAthletes"))
        {
            athletes.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // This device was signed in again with the new stamp (RefreshSignInAsync).
        ((string?)(await parent.Client.CallForJsonAsync(GetAccount))!["email"]).ShouldBe(parent.Email);
        (await parent.Client.CallForJsonAsync("athletes/getAthletes")).ShouldNotBeNull();
    }

    [Fact]
    public async Task ChangePassword_refuses_an_account_without_a_password()
    {
        var parent = await SignInAsNewParentWithoutPasswordAsync();

        await parent.Client.CallForErrorAsync(ChangePassword,
            new { currentPassword = parent.Password, newPassword = NewPassword() }, "NoPassword");

        (await parent.Client.CallForJsonAsync(GetAccount))!["hasPassword"]!.Value<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task ChangePassword_answers_Identitys_rules_for_a_weak_new_password()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var error = await parent.Client.CallForErrorAsync(ChangePassword,
            new { currentPassword = parent.Password, newPassword = "abc" }, "InvalidRequest");

        error["errorDetails"]!.Select(x => (string)x!).ShouldContain(x => x.Contains("at least 6 characters"));
        ((string)error["errorData"]!["identityErrors"]!).Split(',').ShouldContain("PasswordTooShort");
        (await StoredPasswordIsAsync(parent.Email, parent.Password)).ShouldBeTrue();
        (await parent.Client.CallAsync(GetAccount)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_needs_both_passwords()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        await parent.Client.CallForErrorAsync(ChangePassword, new { currentPassword = parent.Password }, "InvalidRequest");
        await parent.Client.CallForErrorAsync(ChangePassword, new { newPassword = NewPassword() }, "InvalidRequest");

        (await StoredPasswordIsAsync(parent.Email, parent.Password)).ShouldBeTrue();
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_the_sixth_try_is_refused_even_when_right()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var wrong = new { currentPassword = parent.Password + "x", newPassword = NewPassword() };

        for (var i = 1; i <= 4; i++)
        {
            await parent.Client.CallForErrorAsync(ChangePassword, wrong, "PasswordIncorrect");
        }

        // The fifth wrong try locks the account (Identity's default: 5 tries, 5 minutes).
        await parent.Client.CallForErrorAsync(ChangePassword, wrong, "TooManyTries");

        var newPassword = NewPassword();
        var error = await parent.Client.CallForErrorAsync(ChangePassword,
            new { currentPassword = parent.Password, newPassword }, "TooManyTries");

        ((string?)error["errorMessage"]).ShouldBe("Too many tries. Try again in a few minutes.");
        var retryAfter = int.Parse((string)error["errorData"]!["retryAfterSeconds"]!);
        retryAfter.ShouldBeInRange(1, 300);
        (await StoredPasswordIsAsync(parent.Email, parent.Password)).ShouldBeTrue();

        // The lockout holds for sign-in too, even with the right password.
        (await PasswordWorksAsync(parent.Email, parent.Password)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_right_password_resets_the_count_of_wrong_ones()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var newPassword = NewPassword();

        for (var i = 0; i < 4; i++)
        {
            await parent.Client.CallForErrorAsync(ChangePassword,
                new { currentPassword = "wrong", newPassword }, "PasswordIncorrect");
        }

        (await parent.Client.CallAsync(ChangePassword, new { currentPassword = parent.Password, newPassword }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await parent.Client.SignInAsync(parent.Email, newPassword);

        // Four more wrong tries: still not locked, because the right one reset the count.
        for (var i = 0; i < 4; i++)
        {
            await parent.Client.CallForErrorAsync(ChangePassword,
                new { currentPassword = "wrong", newPassword = NewPassword() }, "PasswordIncorrect");
        }
    }

    [Theory]
    [InlineData(GetAccount)]
    [InlineData(UpdateProfile)]
    [InlineData(ChangePassword)]
    public async Task Signed_out_calls_answer_401(string route)
    {
        using var response = await factory.CreateHttpsClient().CallAsync(route, new { displayName = "x", currentPassword = "x", newPassword = "y" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Names_and_passwords_never_reach_the_answers_or_the_logs()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var marker = "Zq" + Guid.NewGuid().ToString("N")[..10];
        var weakPassword = marker.ToLowerInvariant();
        var newPassword = NewPassword();

        await parent.Client.CallForJsonAsync(UpdateProfile, new { displayName = marker });
        var bodies = new List<string>
        {
            (await parent.Client.CallForErrorAsync(UpdateProfile, new { displayName = marker + new string('x', 60) }, "DisplayNameInvalid")).ToString(),
            (await parent.Client.CallForErrorAsync(ChangePassword, new { currentPassword = marker, newPassword }, "PasswordIncorrect")).ToString(),
            (await parent.Client.CallForErrorAsync(ChangePassword, new { currentPassword = parent.Password, newPassword = weakPassword }, "InvalidRequest")).ToString(),
        };
        (await parent.Client.CallAsync(ChangePassword, new { currentPassword = parent.Password, newPassword }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        foreach (var secret in new[] { marker, weakPassword, newPassword, parent.Password })
        {
            bodies.ShouldAllBe(x => !x.Contains(secret, StringComparison.OrdinalIgnoreCase));
            factory.Logs.Lines.ShouldNotContain(x => x.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }
}
