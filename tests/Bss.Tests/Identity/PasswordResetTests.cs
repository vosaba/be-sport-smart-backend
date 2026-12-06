using System.Net;
using System.Text.RegularExpressions;
using Bss.Identity.Commands.RequestPasswordReset;
using Bss.Identity.Constants;
using Bss.Identity.Data;
using Bss.Identity.Models;
using Bss.Identity.PasswordReset;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Identity;

/// <summary>
/// G6-C1: "forgot password" (<c>identity/requestPasswordReset</c>) and the reset itself (<c>identity/resetPassword</c>).
/// The request never reveals an account; the email goes through the guard and never through the outbox; a link works
/// once, for the configured lifespan, and a reset ends every other session.
/// </summary>
[Collection(PasswordResetCollection.Name)]
public partial class PasswordResetTests(PasswordResetAppFactory factory) : IAsyncLifetime
{
    public const string RequestRoute = "identity/requestPasswordReset";
    public const string ResetRoute = "identity/resetPassword";

    public Task InitializeAsync()
    {
        factory.Jobs.Reset();
        factory.Transport.Clear();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        factory.Jobs.Reset();
        factory.Transport.Clear();
        return Task.CompletedTask;
    }

    // ---- RequestPasswordReset ---------------------------------------------------------------------------------

    [Fact]
    public async Task Known_and_unknown_addresses_get_the_same_answer_and_only_the_known_one_gets_an_email()
    {
        var client = factory.CreateClientFrom();
        var known = await SignUpAsync(client);
        var unknown = NewEmail();
        var failuresBefore = factory.Jobs.Failures.Count;

        using var knownResponse = await RequestAsync(client, known.Email);
        using var unknownResponse = await RequestAsync(client, unknown);

        knownResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        unknownResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await knownResponse.Content.ReadAsStringAsync()).ShouldBeEmpty();
        (await unknownResponse.Content.ReadAsStringAsync()).ShouldBeEmpty();
        knownResponse.Content.Headers.ContentType.ShouldBe(unknownResponse.Content.Headers.ContentType);

        var email = EmailsTo(known.Email).ShouldHaveSingleItem();
        EmailsTo(unknown).ShouldBeEmpty();

        email.Template.ShouldBe(PasswordResetEmail.TemplateName);
        email.Category.ShouldBe(EmailCategory.Account);
        email.Subject.ShouldBe("Reset your Be Sport Smart password");
        email.Text.ShouldContain("The link works for 1 hour and only once.");
        email.Text.ShouldContain("If you didn’t ask for this, ignore this email; your password stays the same.");
        email.Text.ShouldContain(PasswordResetEmail.FooterNote);
        email.Html.ShouldNotContain("/unsubscribe");
        email.Text.ShouldNotContain("/unsubscribe");

        var link = ParseLink(email);
        link.UserId.ShouldBe(await UserIdAsync(known.Email));
        link.Url.ShouldStartWith(EmailAppFactory.BaseUrl + "/forgot-password#uid=");
        new Uri(link.Url).Query.ShouldBeEmpty("uid and token are in the fragment, never in the query");
        email.Html.ShouldContain(link.Url.Replace("&", "&amp;"));

        factory.Jobs.Failures.Count.ShouldBe(failuresBefore);
    }

    [Fact]
    public async Task The_handler_never_looks_up_the_account_and_queues_only_an_opaque_argument()
    {
        var client = factory.CreateClientFrom();
        var known = await SignUpAsync(client);
        factory.Transport.Clear();
        factory.Jobs.Defer = true;

        var before = factory.UserManagers.Created;
        using (var response = await RequestAsync(factory.CreateClientFrom(), known.Email.ToUpperInvariant()))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using (var response = await RequestAsync(factory.CreateClientFrom(), NewEmail()))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        factory.UserManagers.Created.ShouldBe(before, "the request handler must not create a UserManager");
        factory.Transport.Sent.ShouldBeEmpty();

        var held = factory.Jobs.Held.ToList();
        held.Count.ShouldBe(2);
        foreach (var job in held)
        {
            job.JobType.ShouldBe(typeof(PasswordResetEmailJob));
            job.Arguments.ShouldNotContain(known.Email, Case.Insensitive);
            job.Arguments.ShouldNotContain(known.Email.Split('@')[0], Case.Insensitive);
            job.Arguments.ShouldNotContain("parents.test", Case.Insensitive);
            job.Arguments.ShouldNotContain("@");
        }

        // The job does the lookup, later, on its own.
        factory.Jobs.RunHeld();
        EmailsTo(known.Email).ShouldHaveSingleItem();
        factory.UserManagers.Created.ShouldBeGreaterThan(before);
    }

    [Fact]
    public void The_request_handler_takes_no_account_service()
    {
        var parameters = typeof(RequestPasswordResetHandler).GetConstructors().Single().GetParameters().Select(x => x.ParameterType).ToList();

        parameters.ShouldNotContain(typeof(UserManager<ApplicationUser>));
        parameters.ShouldNotContain(typeof(SignInManager<ApplicationUser>));
        parameters.ShouldNotContain(typeof(IIdentityDbContext));
        parameters.ShouldNotContain(typeof(IUserStore<ApplicationUser>));
    }

    [Fact]
    public async Task Two_accounts_sharing_an_address_get_no_email()
    {
        var shared = NewEmail();
        await CreateAccountWithoutPasswordAsync(shared, userName: $"first-{Guid.NewGuid():N}");
        await CreateAccountWithoutPasswordAsync(shared, userName: $"second-{Guid.NewGuid():N}");
        var failuresBefore = factory.Jobs.Failures.Count;

        using var response = await RequestAsync(factory.CreateClientFrom(), shared);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        EmailsTo(shared).ShouldBeEmpty();
        factory.Jobs.Failures.Count.ShouldBe(failuresBefore);
        factory.Logs.Lines.ShouldContain(x => x.Contains("2 accounts share the address; nothing sent."));
    }

    [Fact]
    public async Task At_most_three_emails_per_address_per_hour()
    {
        var client = factory.CreateClientFrom();
        var known = await SignUpAsync(client);

        for (var i = 0; i < 4; i++)
        {
            using var response = await RequestAsync(client, known.Email);
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, $"request {i + 1}");
        }

        EmailsTo(known.Email).Count.ShouldBe(3);

        // An hour later the address gets email again.
        using (factory.Clock.Set(DateTimeOffset.UtcNow.AddMinutes(61)))
        {
            using var later = await RequestAsync(factory.CreateClientFrom(), known.Email);
            later.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            EmailsTo(known.Email).Count.ShouldBe(4);
        }
    }

    [Fact]
    public async Task A_transport_failure_throws_for_a_retry_and_gives_its_slot_back()
    {
        var client = factory.CreateClientFrom();
        var known = await SignUpAsync(client);
        var failuresBefore = factory.Jobs.Failures.Count;

        factory.Transport.Fail = _ => new EmailTransportException("Test", 503);
        using (var failed = await RequestAsync(client, known.Email))
        {
            failed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        factory.Jobs.Failures.Count.ShouldBe(failuresBefore + 1);
        factory.Jobs.Failures.Last().Error.ShouldBeOfType<EmailTransportException>();
        factory.Transport.Fail = null;

        for (var i = 0; i < 3; i++)
        {
            using var response = await RequestAsync(client, known.Email);
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        EmailsTo(known.Email).Count.ShouldBe(3, "the failed attempt didn't use up one of the hour's three emails");
    }

    [Fact]
    public async Task An_expired_job_argument_sends_nothing()
    {
        var client = factory.CreateClientFrom();
        var known = await SignUpAsync(client);

        using (var scope = factory.Services.CreateScope())
        {
            var argument = scope.ServiceProvider.GetRequiredService<PasswordResetJobArgument>();
            var normalizer = scope.ServiceProvider.GetRequiredService<ILookupNormalizer>();
            var expired = argument.Protect(normalizer.NormalizeEmail(known.Email), DateTimeOffset.UtcNow.AddMinutes(-1));

            await scope.ServiceProvider.GetRequiredService<PasswordResetEmailJob>().SendAsync(expired, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<PasswordResetEmailJob>().SendAsync("not-a-protected-value", CancellationToken.None);
        }

        EmailsTo(known.Email).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task A_malformed_address_is_refused_and_nothing_is_queued(string email)
    {
        factory.Jobs.Defer = true;

        using var response = await RequestAsync(factory.CreateClientFrom(), email);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        factory.Jobs.Held.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_sixth_request_from_one_address_in_15_minutes_gets_429_and_the_reset_still_works_from_it()
    {
        var address = PasswordResetAppFactory.NewAddress();
        var client = factory.CreateClientFrom(address);
        var known = await SignUpAsync(client);

        for (var i = 0; i < 5; i++)
        {
            using var ok = await RequestAsync(client, i == 0 ? known.Email : NewEmail());
            ok.StatusCode.ShouldBe(HttpStatusCode.NoContent, $"request {i + 1}");
        }

        using (var refused = await RequestAsync(client, known.Email))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            var body = JToken.Parse(await refused.Content.ReadAsStringAsync());
            ((string?)body["code"]).ShouldBe(RateLimitPolicies.RejectedErrorCode);
        }

        // reset-confirm is its own bucket: the parent can still finish from the same address.
        var link = ParseLink(EmailsTo(known.Email).ShouldHaveSingleItem());
        using var reset = await ResetAsync(client, link.UserId.ToString(), link.Token, NewPassword());
        reset.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    // ---- The guard -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_known_account_off_the_allow_list_gets_204_and_no_email_and_no_retry()
    {
        // example.com is reserved, and not on this app's allow-list (*.test). RestrictRecipients=false is set and ignored.
        var blocked = $"reset-{Guid.NewGuid():N}@example.com";
        await CreateAccountWithoutPasswordAsync(blocked, userName: blocked);
        var markersBefore = factory.BlockedMarkers(PasswordResetEmail.TemplateName).Count;
        var failuresBefore = factory.Jobs.Failures.Count;

        using var response = await RequestAsync(factory.CreateClientFrom(), blocked);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
        factory.Transport.Sent.ShouldBeEmpty();
        factory.Jobs.Failures.Count.ShouldBe(failuresBefore, "NotAllowed ends the job without an error, so no retry");

        var markers = factory.BlockedMarkers(PasswordResetEmail.TemplateName);
        markers.Count.ShouldBe(markersBefore + 1);
        factory.PickupFiles().ShouldAllBe(x => Path.GetFileName(x).StartsWith("blocked-"));

        var marker = await File.ReadAllTextAsync(markers.OrderBy(x => x).Last());
        marker.ShouldNotContain(blocked, Case.Insensitive);
        marker.ShouldNotContain("forgot-password");
        factory.Logs.Lines.ShouldContain(x => x.Contains("Password reset: email not sent (NotAllowed)."));
    }

    // ---- ResetPassword ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_valid_link_sets_the_password_once_and_ends_every_other_session()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);
        await client.SignInAsync(parent.Email, parent.Password);
        var otherDevice = factory.CreateClientFrom();
        await otherDevice.SignInAsync(parent.Email, parent.Password);
        (await RefreshTokenCountAsync(parent.Email)).ShouldBe(2);
        (await otherDevice.CallAsync("athletes/getAthletes")).StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var request = await RequestAsync(factory.CreateClientFrom(), parent.Email))
        {
            request.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var link = ParseLink(EmailsTo(parent.Email).ShouldHaveSingleItem());
        var newPassword = NewPassword();
        var resetter = factory.CreateClientFrom();

        using (var reset = await ResetAsync(resetter, link.UserId.ToString(), link.Token, newPassword))
        {
            reset.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await reset.Content.ReadAsStringAsync()).ShouldBeEmpty();
        }

        // Every other session ends at once; the refresh tokens are gone.
        (await otherDevice.CallAsync("athletes/getAthletes")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.CallAsync("athletes/getAthletes")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshTokenCountAsync(parent.Email)).ShouldBe(0);

        // The old password fails, the new one works.
        using (var old = await factory.CreateClientFrom().CallAsync("identity/signIn", new { email = parent.Email, password = parent.Password }))
        {
            old.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        await factory.CreateClientFrom().SignInAsync(parent.Email, newPassword);

        // The same link again.
        using var again = await ResetAsync(resetter, link.UserId.ToString(), link.Token, NewPassword());
        await ShouldBeLinkInvalidAsync(again);
        await factory.CreateClientFrom().SignInAsync(parent.Email, newPassword);
    }

    [Fact]
    public async Task Using_a_newer_link_kills_the_older_one()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);

        (await RequestAsync(client, parent.Email)).Dispose();
        (await RequestAsync(client, parent.Email)).Dispose();
        var links = EmailsTo(parent.Email).Select(ParseLink).ToList();
        links.Count.ShouldBe(2);

        (await ResetAsync(client, links[1].UserId.ToString(), links[1].Token, NewPassword())).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var older = await ResetAsync(client, links[0].UserId.ToString(), links[0].Token, NewPassword());
        await ShouldBeLinkInvalidAsync(older);
    }

    [Fact]
    public async Task Another_users_id_or_a_bad_token_or_bad_id_answers_ResetLinkInvalid()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);
        var other = await SignUpAsync(factory.CreateClientFrom());
        (await RequestAsync(client, parent.Email)).Dispose();
        var link = ParseLink(EmailsTo(parent.Email).ShouldHaveSingleItem());
        var otherId = await UserIdAsync(other.Email);

        var attempts = new (string UserId, string Token)[]
        {
            (otherId.ToString(), link.Token),
            (Guid.NewGuid().ToString(), link.Token),
            ("not-a-guid", link.Token),
            (link.UserId.ToString(), link.Token[..^4] + "AAAA"),
            (link.UserId.ToString(), "%%%not-base64url%%%"),
            (link.UserId.ToString(), PasswordResetEmail.EncodeToken("made-up-token")),
        };

        foreach (var (userId, token) in attempts)
        {
            using var response = await ResetAsync(client, userId, token, NewPassword());
            await ShouldBeLinkInvalidAsync(response);
        }

        // None of that used the real link up.
        (await ResetAsync(client, link.UserId.ToString(), link.Token, NewPassword())).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_weak_password_answers_InvalidRequest_with_the_rules_and_keeps_the_link()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);
        (await RequestAsync(client, parent.Email)).Dispose();
        var link = ParseLink(EmailsTo(parent.Email).ShouldHaveSingleItem());

        using (var weak = await ResetAsync(client, link.UserId.ToString(), link.Token, "abc"))
        {
            weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var body = JToken.Parse(await weak.Content.ReadAsStringAsync());
            ((string?)body["code"]).ShouldBe("InvalidRequest");
            var details = body["errorDetails"]!.Select(x => (string?)x).ToList();
            details.ShouldContain(x => x!.Contains("at least 6 characters"));
            details.ShouldContain(x => x!.Contains("uppercase"));
        }

        var newPassword = NewPassword();
        (await ResetAsync(client, link.UserId.ToString(), link.Token, newPassword)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await factory.CreateClientFrom().SignInAsync(parent.Email, newPassword);
    }

    [Fact]
    public async Task An_account_made_with_Google_or_GitHub_can_set_a_first_password()
    {
        // As OAuthTicketHandlers creates it: user name = email, no password.
        var email = NewEmail();
        await CreateAccountWithoutPasswordAsync(email, userName: email);

        (await RequestAsync(factory.CreateClientFrom(), email)).Dispose();
        var link = ParseLink(EmailsTo(email).ShouldHaveSingleItem());
        var password = NewPassword();

        (await ResetAsync(factory.CreateClientFrom(), link.UserId.ToString(), link.Token, password)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await factory.CreateClientFrom().SignInAsync(email, password);
    }

    [Fact]
    public async Task A_reset_clears_the_wrong_password_count_and_a_lockout()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(parent.Email))!;
            await users.AccessFailedAsync(user);
            await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(5));
        }

        (await RequestAsync(client, parent.Email)).Dispose();
        var link = ParseLink(EmailsTo(parent.Email).ShouldHaveSingleItem());
        var password = NewPassword();
        (await ResetAsync(client, link.UserId.ToString(), link.Token, password)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(parent.Email))!;
            (await users.GetAccessFailedCountAsync(user)).ShouldBe(0);
            (await users.GetLockoutEndDateAsync(user)).ShouldBeNull();
        }

        await factory.CreateClientFrom().SignInAsync(parent.Email, password);
    }

    // ---- Logs ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Logs_never_carry_the_address_the_user_id_the_token_or_the_link()
    {
        var client = factory.CreateClientFrom();
        var parent = await SignUpAsync(client);
        var unknown = NewEmail();
        var linesBefore = factory.Logs.Lines.Count;

        (await RequestAsync(client, parent.Email)).Dispose();
        (await RequestAsync(client, unknown)).Dispose();
        var link = ParseLink(EmailsTo(parent.Email).ShouldHaveSingleItem());
        (await ResetAsync(client, link.UserId.ToString(), link.Token, "abc")).Dispose();
        (await ResetAsync(client, link.UserId.ToString(), link.Token, NewPassword())).Dispose();
        (await ResetAsync(client, link.UserId.ToString(), link.Token, NewPassword())).Dispose();

        var lines = factory.Logs.Lines.Skip(linesBefore).ToList();
        lines.ShouldNotBeEmpty();
        lines.ShouldContain(x => x.Contains("Email password-reset (Account) handed to"));

        var decodedToken = PasswordResetEmail.DecodeToken(link.Token)!;
        foreach (var line in lines)
        {
            line.ShouldNotContain(parent.Email, Case.Insensitive);
            line.ShouldNotContain(parent.Email.Split('@')[0], Case.Insensitive);
            line.ShouldNotContain(unknown.Split('@')[0], Case.Insensitive);
            line.ShouldNotContain(link.UserId.ToString(), Case.Insensitive);
            line.ShouldNotContain(link.Token);
            line.ShouldNotContain(decodedToken);
            line.ShouldNotContain("forgot-password#");
        }
    }

    // ---- Sign-in limits --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_eleventh_sign_in_from_one_address_in_a_minute_gets_429()
    {
        var client = factory.CreateClientFrom();

        for (var i = 0; i < 10; i++)
        {
            using var wrong = await client.CallAsync("identity/signIn", new { email = NewEmail(), password = "Wrong-1!" });
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"call {i + 1}");
        }

        using var refused = await client.CallAsync("identity/signIn", new { email = NewEmail(), password = "Wrong-1!" });
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------

    public static string NewEmail() => $"reset-{Guid.NewGuid():N}"[..18] + "@parents.test";

    public static string NewPassword() => $"Pw-{Guid.NewGuid():N}"[..14] + "-New1!";

    private async Task<TestParent> SignUpAsync(HttpClient client)
    {
        var email = NewEmail();
        var password = NewPassword();
        await client.CallForJsonAsync("identity/signUp", new { email, password });
        return new TestParent(email, password, client);
    }

    public static Task<HttpResponseMessage> RequestAsync(HttpClient client, string email)
        => client.CallAsync(RequestRoute, new { email });

    public static Task<HttpResponseMessage> ResetAsync(HttpClient client, string userId, string token, string newPassword)
        => client.CallAsync(ResetRoute, new { userId, token, newPassword });

    public static async Task ShouldBeLinkInvalidAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        var body = JToken.Parse(text);
        ((string?)body["code"]).ShouldBe(PasswordResetErrorCodes.ResetLinkInvalid);
        ((string?)body["errorCode"]).ShouldBe(PasswordResetErrorCodes.ResetLinkInvalid);
        body["errorData"]!.Children().ShouldBeEmpty();
    }

    private List<EmailMessage> EmailsTo(string address)
        => factory.Transport.Sent.Where(x => string.Equals(x.To, address, StringComparison.OrdinalIgnoreCase)).ToList();

    public sealed record ResetLink(string Url, Guid UserId, string Token);

    public static ResetLink ParseLink(EmailMessage email)
    {
        var match = LinkPattern().Match(email.Text);
        match.Success.ShouldBeTrue("the email has a reset link");
        return new ResetLink(match.Value, Guid.Parse(match.Groups["uid"].Value), match.Groups["token"].Value);
    }

    [GeneratedRegex(@"https://app\.bss\.test/forgot-password#uid=(?<uid>[0-9a-f-]{36})&token=(?<token>[A-Za-z0-9_-]+)")]
    private static partial Regex LinkPattern();

    private async Task<Guid> UserIdAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;
    }

    private async Task<int> RefreshTokenCountAsync(string email)
    {
        var userId = await UserIdAsync(email);
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityDbContext>().RefreshTokens.CountAsync(x => x.UserId == userId);
    }

    private async Task CreateAccountWithoutPasswordAsync(string email, string userName)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await users.CreateAsync(new ApplicationUser { UserName = userName, Email = email });
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(x => x.Description)));
    }
}
