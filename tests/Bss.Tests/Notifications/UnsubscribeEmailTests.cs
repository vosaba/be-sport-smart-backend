using System.Net;
using Bss.Identity.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Notifications;

/// <summary>
/// G5-C3 UnsubscribeEmail: the email's link works without signing in, turns that category's email off, and refuses
/// tampered, expired and orphaned tokens with UnsubscribeLinkInvalid. 10 a minute per client address.
/// </summary>
[Collection(NotificationsCollection.Name)]
public class UnsubscribeEmailTests(NotificationsAppFactory factory)
{
    private const string Unsubscribe = "notifications/unsubscribeEmail";

    private string Token(Guid userId, EmailCategory category, DateTimeOffset? expiresAt = null)
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IUnsubscribeLinks>().CreateToken(userId, category, expiresAt);
    }

    private static async Task<JObject> SettingsAsync(HttpClient client)
        => (JObject)(await client.CallForJsonAsync("notifications/getNotificationPreferences"))!;

    [Fact]
    public async Task A_valid_token_turns_the_measure_again_email_off_without_a_cookie()
    {
        var (parent, userId) = await factory.NewParentAsync();
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });
        var token = Token(userId, EmailCategory.MeasureAgain);

        var anonymous = factory.CreateClientFrom();
        var answer = (JObject)(await anonymous.CallForJsonAsync(Unsubscribe, new { token }))!;

        answer.ToString(Newtonsoft.Json.Formatting.None).ShouldBe("""{"category":"MeasureAgain"}""");
        var settings = await SettingsAsync(parent.Client);
        ((bool)settings["measureAgain"]!["email"]!).ShouldBeFalse();
        ((bool)settings["measureAgain"]!["inApp"]!).ShouldBeTrue();
        ((bool)settings["combineDay"]!["email"]!).ShouldBeTrue();

        // Twice: the same answer.
        ((string?)(await anonymous.CallForJsonAsync(Unsubscribe, new { token }))!["category"]).ShouldBe("MeasureAgain");
    }

    [Fact]
    public async Task A_combine_day_token_turns_only_the_combine_day_email_off()
    {
        var (parent, userId) = await factory.NewParentAsync();

        var answer = (await factory.CreateClientFrom().CallForJsonAsync(Unsubscribe, new { token = Token(userId, EmailCategory.CombineDay) }))!;

        ((string?)answer["category"]).ShouldBe("CombineDay");
        (await SettingsAsync(parent.Client)).ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":true,"email":false},"measureAgain":{"inApp":true,"email":false}}""");
    }

    [Fact]
    public async Task Tampered_expired_malformed_and_missing_tokens_are_refused()
    {
        var (parent, userId) = await factory.NewParentAsync();
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });
        var valid = Token(userId, EmailCategory.MeasureAgain);
        var tampered = valid[..^3] + (valid[^3] == 'A' ? 'B' : 'A') + valid[^2..];

        // ITimeLimitedDataProtector reads the system clock: protect with an expiry in the past.
        var expired = Token(userId, EmailCategory.MeasureAgain, DateTimeOffset.UtcNow.AddMinutes(-1));

        var client = factory.CreateClientFrom();
        foreach (var token in new[] { tampered, expired, "not-a-token", "" })
        {
            var error = await client.CallForErrorAsync(Unsubscribe, new { token }, "UnsubscribeLinkInvalid");
            error.ToString().ShouldNotContain(valid);
        }

        await client.CallForErrorAsync(Unsubscribe, new { }, "UnsubscribeLinkInvalid");
        ((bool)(await SettingsAsync(parent.Client))["measureAgain"]!["email"]!).ShouldBeTrue();
    }

    [Fact]
    public async Task A_token_of_an_account_that_is_gone_is_refused_and_stores_nothing()
    {
        var userId = await factory.CreateParentAsync($"gone-{Guid.NewGuid():N}@parents.test");
        var token = Token(userId, EmailCategory.MeasureAgain);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            (await users.DeleteAsync((await users.FindByIdAsync(userId.ToString()))!)).Succeeded.ShouldBeTrue();
        }

        await factory.CreateClientFrom().CallForErrorAsync(Unsubscribe, new { token }, "UnsubscribeLinkInvalid");

        using var check = factory.Services.CreateScope();
        check.ServiceProvider.GetRequiredService<Bss.Notifications.Data.INotificationsDbContext>()
            .NotificationPreferences.Any(x => x.ParentUserId == userId).ShouldBeFalse();
    }

    [Fact]
    public async Task The_eleventh_call_from_one_address_in_a_minute_gets_429()
    {
        var (_, userId) = await factory.NewParentAsync();
        var token = Token(userId, EmailCategory.MeasureAgain);
        var client = factory.CreateClientFrom();

        for (var i = 0; i < 10; i++)
        {
            using var ok = await client.CallAsync(Unsubscribe, new { token = i % 2 == 0 ? token : "bad" });
            ok.StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }

        using var refused = await client.CallAsync(Unsubscribe, new { token });
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter.ShouldNotBeNull();

        // Another address is not affected.
        using var other = await factory.CreateClientFrom().CallAsync(Unsubscribe, new { token });
        other.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Neither_the_token_nor_the_address_reaches_the_logs()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var token = Token(userId, EmailCategory.MeasureAgain);
        var client = factory.CreateClientFrom();

        await client.CallForJsonAsync(Unsubscribe, new { token });
        await client.CallForErrorAsync(Unsubscribe, new { token = token + "x" }, "UnsubscribeLinkInvalid");

        foreach (var line in factory.Logs.Lines)
        {
            line.ShouldNotContain(token);
            line.ShouldNotContain(parent.Email);
        }
    }
}
