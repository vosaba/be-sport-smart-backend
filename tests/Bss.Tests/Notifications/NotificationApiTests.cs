using System.Net;
using Bss.Identity.Models;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Notifications;

/// <summary>
/// G5-C3 commands under /api/v1/notifications/: GetNotifications, MarkNotificationsRead, GetNotificationPreferences,
/// UpdateNotificationPreferences. Parents only see and change their own items and settings.
/// </summary>
[Collection(NotificationsCollection.Name)]
public class NotificationApiTests(NotificationsAppFactory factory)
{
    private const string List = "notifications/getNotifications";
    private const string MarkRead = "notifications/markNotificationsRead";
    private const string GetSettings = "notifications/getNotificationPreferences";
    private const string UpdateSettings = "notifications/updateNotificationPreferences";

    /// <summary>Adds one saved item, created at <paramref name="at"/> (real time when null).</summary>
    private async Task<string> AddItemAsync(Guid parentUserId, Guid athleteId, NotificationType type, DateTimeOffset? at = null, object? data = null)
    {
        using var _ = at is { } when ? factory.Clock.Set(when) : null;
        var key = $"{type}:{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<INotificationWriter>().AddAsync(
            parentUserId, type, [new AthleteNotification(athleteId, key, data ?? new { })], null, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        return key;
    }

    private static async Task<JObject> ListAsync(HttpClient client) => (JObject)(await client.CallForJsonAsync(List))!;

    private static string[] Keys(JObject list) => list["items"]!.Select(x => (string)x["key"]!).ToArray();

    private static async Task NoContentAsync(HttpClient client, string route, object body)
    {
        using var response = await client.CallAsync(route, body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, text);
        text.ShouldBeEmpty();
    }

    [Fact]
    public async Task Items_come_newest_first_with_their_fields_and_the_unread_count()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var now = DateTimeOffset.UtcNow;
        var older = await AddItemAsync(userId, ava, NotificationType.CombineDayRequested, now.AddDays(-3));
        var newest = await AddItemAsync(userId, ava, NotificationType.MeasureAgain, now.AddMinutes(-1),
            new Dictionary<string, object> { [NotificationDataKeys.LastMeasuredOn] = new DateOnly(2026, 9, 5), [NotificationDataKeys.DueOn] = new DateOnly(2026, 12, 4) });
        var middle = await AddItemAsync(userId, ava, NotificationType.CombineDayConfirmed, now.AddDays(-1),
            new Dictionary<string, object> { [NotificationDataKeys.PlaceName] = "Northside Sports Lab", [NotificationDataKeys.StartTime] = "10:30" });

        var list = await ListAsync(parent.Client);

        Keys(list).ShouldBe([newest, middle, older]);
        ((int)list["unreadCount"]!).ShouldBe(3);
        var item = (JObject)list["items"]![0]!;
        item.Properties().Select(x => x.Name).ShouldBe(["id", "key", "type", "kind", "category", "athleteId", "createdAt", "read", "data"], ignoreOrder: true);
        ((string?)item["type"]).ShouldBe("MeasureAgain");
        ((string?)item["kind"]).ShouldBe("measureAgain");
        ((string?)item["category"]).ShouldBe("MeasureAgain");
        ((Guid)item["athleteId"]!).ShouldBe(ava);
        ((bool)item["read"]!).ShouldBeFalse();
        ((string?)item["data"]!["lastMeasuredOn"]).ShouldBe("2026-09-05");
        ((string?)item["data"]!["dueOn"]).ShouldBe("2026-12-04");
        ((string?)list["items"]![1]!["kind"]).ShouldBe("combineDayConfirmed");
        ((string?)list["items"]![1]!["data"]!["placeName"]).ShouldBe("Northside Sports Lab");

        // No names anywhere in the answer.
        list.ToString().ShouldNotContain("Ava");
    }

    [Fact]
    public async Task Only_the_last_90_days_and_at_most_50_items_are_listed()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var now = DateTimeOffset.UtcNow;
        var tooOld = await AddItemAsync(userId, ava, NotificationType.CombineDayCancelled, now.AddDays(-91));
        var inside = await AddItemAsync(userId, ava, NotificationType.CombineDayCancelled, now.AddDays(-89));

        var list = await ListAsync(parent.Client);
        Keys(list).ShouldBe([inside]);

        for (var i = 0; i < 52; i++)
        {
            await AddItemAsync(userId, ava, NotificationType.CombineDayReminder, now.AddMinutes(-i));
        }

        list = await ListAsync(parent.Client);
        list["items"]!.Count().ShouldBe(50);
        Keys(list).ShouldNotContain(inside);
        Keys(list).ShouldNotContain(tooOld);
        ((int)list["unreadCount"]!).ShouldBe(50);
    }

    [Fact]
    public async Task Parent_A_never_sees_or_marks_parent_Bs_items()
    {
        var (a, aId) = await factory.NewParentAsync();
        var (b, bId) = await factory.NewParentAsync();
        var aAthlete = await factory.AddAthleteAsync(aId, "Ava");
        var bAthlete = await factory.AddAthleteAsync(bId, "Zyxw");
        var aKey = await AddItemAsync(aId, aAthlete, NotificationType.CombineDayRequested);
        var bKey = await AddItemAsync(bId, bAthlete, NotificationType.CombineDayRequested);
        var bId1 = (Guid)(await ListAsync(b.Client))["items"]![0]!["id"]!;

        Keys(await ListAsync(a.Client)).ShouldBe([aKey]);

        // A marks B's item by id and by key, then "all": B's item stays unread.
        await NoContentAsync(a.Client, MarkRead, new { ids = new[] { bId1 } });
        await NoContentAsync(a.Client, MarkRead, new { keys = new[] { bKey } });
        await NoContentAsync(a.Client, MarkRead, new { });

        var bList = await ListAsync(b.Client);
        ((bool)bList["items"]![0]!["read"]!).ShouldBeFalse();
        ((int)bList["unreadCount"]!).ShouldBe(1);
        ((int)(await ListAsync(a.Client))["unreadCount"]!).ShouldBe(0);
    }

    [Fact]
    public async Task Mark_read_by_ids_by_keys_and_all()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var now = DateTimeOffset.UtcNow;
        var k1 = await AddItemAsync(userId, ava, NotificationType.CombineDayRequested, now.AddMinutes(-4));
        var k2 = await AddItemAsync(userId, ava, NotificationType.CombineDayConfirmed, now.AddMinutes(-3));
        var k3 = await AddItemAsync(userId, ava, NotificationType.CombineDayReminder, now.AddMinutes(-2));
        await AddItemAsync(userId, ava, NotificationType.CombineDayResultsIn, now.AddMinutes(-1));
        var list = await ListAsync(parent.Client);
        var id1 = (Guid)list["items"]!.Single(x => (string)x["key"]! == k1)["id"]!;

        await NoContentAsync(parent.Client, MarkRead, new { ids = new[] { id1 } });
        await NoContentAsync(parent.Client, MarkRead, new { keys = new[] { k2, "measure-again:unknown:2026-01-01" } });
        list = await ListAsync(parent.Client);
        ((int)list["unreadCount"]!).ShouldBe(2);
        list["items"]!.Where(x => (bool)x["read"]!).Select(x => (string)x["key"]!).ShouldBe([k2, k1]);

        // Both at once, then all (empty lists).
        await NoContentAsync(parent.Client, MarkRead, new { ids = Array.Empty<Guid>(), keys = new[] { k3 } });
        ((int)(await ListAsync(parent.Client))["unreadCount"]!).ShouldBe(1);
        await NoContentAsync(parent.Client, MarkRead, new { ids = Array.Empty<Guid>(), keys = Array.Empty<string>() });
        list = await ListAsync(parent.Client);
        ((int)list["unreadCount"]!).ShouldBe(0);
        list["items"]!.ShouldAllBe(x => (bool)x["read"]!);
    }

    [Fact]
    public async Task Mark_all_read_leaves_items_hidden_by_an_in_app_switch_unread()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await AddItemAsync(userId, ava, NotificationType.CombineDayRequested);
        var hidden = await AddItemAsync(userId, ava, NotificationType.MeasureAgain);
        await parent.Client.CallForJsonAsync(UpdateSettings, new { measureAgain = new { inApp = false } });

        await NoContentAsync(parent.Client, MarkRead, new { });
        await parent.Client.CallForJsonAsync(UpdateSettings, new { measureAgain = new { inApp = true } });

        var list = await ListAsync(parent.Client);
        ((int)list["unreadCount"]!).ShouldBe(1);
        ((string?)list["items"]!.Single(x => !(bool)x["read"]!)["key"]).ShouldBe(hidden);
    }

    [Fact]
    public async Task More_than_200_ids_and_keys_is_refused_with_the_limit()
    {
        var (parent, _) = await factory.NewParentAsync();

        var error = await parent.Client.CallForErrorAsync(MarkRead,
            new { ids = Enumerable.Range(0, 150).Select(_ => Guid.NewGuid()), keys = Enumerable.Range(0, 51).Select(i => $"k:{i}") },
            "TooManyNotificationIds");

        ((string?)error["errorData"]!["max"]).ShouldBe("200");
    }

    [Fact]
    public async Task Settings_have_the_defaults_without_a_row()
    {
        var (parent, _) = await factory.NewParentAsync();

        var settings = (JObject)(await parent.Client.CallForJsonAsync(GetSettings))!;

        settings.ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":true,"email":true},"measureAgain":{"inApp":true,"email":false}}""");
    }

    [Fact]
    public async Task Settings_update_round_trips_changes_only_what_is_sent_and_leaves_parent_B_alone()
    {
        var (a, _) = await factory.NewParentAsync();
        var (b, _) = await factory.NewParentAsync();

        var answer = (JObject)(await a.Client.CallForJsonAsync(UpdateSettings,
            new { combineDay = new { inApp = false, email = false }, measureAgain = new { email = true } }))!;
        answer.ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":false,"email":false},"measureAgain":{"inApp":true,"email":true}}""");
        ((JObject)(await a.Client.CallForJsonAsync(GetSettings))!).ShouldBe(answer);

        // One switch only.
        answer = (JObject)(await a.Client.CallForJsonAsync(UpdateSettings, new { combineDay = new { email = true } }))!;
        answer.ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":false,"email":true},"measureAgain":{"inApp":true,"email":true}}""");

        // Nothing sent: nothing changes.
        ((JObject)(await a.Client.CallForJsonAsync(UpdateSettings, new { }))!).ShouldBe(answer);

        ((JObject)(await b.Client.CallForJsonAsync(GetSettings))!).ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":true,"email":true},"measureAgain":{"inApp":true,"email":false}}""");
    }

    [Fact]
    public async Task An_in_app_setting_turned_off_hides_that_category_only()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var combineDay = await AddItemAsync(userId, ava, NotificationType.CombineDayRequested);
        var measureAgain = await AddItemAsync(userId, ava, NotificationType.MeasureAgain);

        await parent.Client.CallForJsonAsync(UpdateSettings, new { combineDay = new { inApp = false } });
        var list = await ListAsync(parent.Client);
        Keys(list).ShouldBe([measureAgain]);
        ((int)list["unreadCount"]!).ShouldBe(1);

        await parent.Client.CallForJsonAsync(UpdateSettings, new { combineDay = new { inApp = true }, measureAgain = new { inApp = false } });
        Keys(await ListAsync(parent.Client)).ShouldBe([combineDay]);
    }

    [Theory]
    [InlineData(List)]
    [InlineData(MarkRead)]
    [InlineData(GetSettings)]
    [InlineData(UpdateSettings)]
    public async Task Anonymous_gets_401(string route)
    {
        using var response = await factory.CreateClientFrom().CallAsync(route, new { });
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(List)]
    [InlineData(MarkRead)]
    [InlineData(GetSettings)]
    [InlineData(UpdateSettings)]
    public async Task Staff_without_the_User_role_gets_403(string route)
    {
        var client = factory.CreateClientFrom();
        var staff = await client.SignInAsNewParentAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(staff.Email))!;
            (await users.RemoveFromRoleAsync(user, "User")).Succeeded.ShouldBeTrue();
            (await users.AddToRoleAsync(user, "Admin")).Succeeded.ShouldBeTrue();
        }

        await client.SignInAsync(staff.Email, staff.Password);
        using var response = await client.CallAsync(route, new { });
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Swagger_lists_the_five_commands_for_the_frontends_generated_types()
    {
        using var response = await factory.CreateClientFrom().GetAsync("/swagger/v1/swagger.json");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);

        var json = JObject.Parse(text);
        var paths = ((JObject)json["paths"]!).Properties().Select(x => x.Name).ToList();
        foreach (var command in new[] { "getNotifications", "markNotificationsRead", "getNotificationPreferences", "updateNotificationPreferences", "unsubscribeEmail" })
        {
            paths.ShouldContain($"/api/v1/notifications/{command}");
        }

        var schemas = ((JObject)json["components"]!["schemas"]!).Properties().Select(x => x.Name).ToList();
        foreach (var schema in new[] { "GetNotificationsResponse", "NotificationDto", "NotificationPreferencesDto", "UpdateNotificationPreferencesRequest", "MarkNotificationsReadRequest", "UnsubscribeEmailRequest", "UnsubscribeEmailResponse" })
        {
            schemas.ShouldContain(schema);
        }
    }
}
