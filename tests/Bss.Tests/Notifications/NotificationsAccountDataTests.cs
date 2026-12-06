using Bss.Athletes.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Jobs;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Notifications;

/// <summary>
/// G5-C3: the "notifications" section of "download my data" and account deletion, and NotificationCleanupJob.
/// </summary>
[Collection(NotificationsCollection.Name)]
public class NotificationsAccountDataTests(NotificationsAppFactory factory)
{
    private sealed record Family(TestParent Parent, Guid UserId, Guid AthleteId, string ItemKey);

    private async Task<Family> FamilyWithItemsAndEmailAsync()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });

        var key = $"measure-again:{athleteId:D}:2026-09-05";
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<INotificationWriter>().AddAsync(
            userId, NotificationType.MeasureAgain,
            [new AthleteNotification(athleteId, key, new Dictionary<string, object> { [NotificationDataKeys.LastMeasuredOn] = new DateOnly(2026, 9, 5) })],
            new NotificationEmail("measure-again", new Bss.Notifications.Emails.MeasureAgainEmailData([new(athleteId, new DateOnly(2026, 9, 5))]), $"measure-again:{userId:D}:{Guid.NewGuid():N}"),
            CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();

        return new Family(parent, userId, athleteId, key);
    }

    private async Task<(int Items, int Settings, int Emails)> StoredAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<INotificationsDbContext>();
        return (
            await db.Notifications.CountAsync(x => x.ParentUserId == userId),
            await db.NotificationPreferences.CountAsync(x => x.ParentUserId == userId),
            await db.EmailOutboxItems.CountAsync(x => x.ParentUserId == userId));
    }

    [Fact]
    public async Task Export_holds_the_parents_settings_and_notifications_only()
    {
        var a = await FamilyWithItemsAndEmailAsync();
        var b = await FamilyWithItemsAndEmailAsync();
        await a.Parent.Client.CallForJsonAsync("notifications/markNotificationsRead", new { });

        var file = (JObject)(await a.Parent.Client.CallForJsonAsync("identity/exportMyData"))!;
        var section = (JObject)file["sections"]!["notifications"]!;

        section["settings"]!.ToString(Newtonsoft.Json.Formatting.None).ShouldStartWith(
            """{"combineDay":{"inApp":true,"email":true},"measureAgain":{"inApp":true,"email":true},"changedAt":""");
        section["settings"]!["changedAt"]!.Type.ShouldBe(JTokenType.Date);
        var item = (JObject)section["items"]!.ShouldHaveSingleItem();
        item.Properties().Select(x => x.Name).ShouldBe(["type", "athleteId", "createdAt", "read", "readAt"], ignoreOrder: true);
        ((string?)item["type"]).ShouldBe("MeasureAgain");
        ((Guid)item["athleteId"]!).ShouldBe(a.AthleteId);
        ((bool)item["read"]!).ShouldBeTrue();

        var text = file.ToString();
        text.ShouldNotContain(b.AthleteId.ToString());
        text.ShouldNotContain(b.UserId.ToString());
        text.ShouldNotContain(a.UserId.ToString());

        var sections = ((JObject)file["sections"]!).Properties().Select(x => x.Name).ToList();
        sections.IndexOf("notifications").ShouldBeLessThan(sections.IndexOf("athletes"));
    }

    [Fact]
    public async Task Export_for_a_parent_with_nothing_has_the_default_settings_and_no_items()
    {
        var (parent, _) = await factory.NewParentAsync();

        var section = (await parent.Client.CallForJsonAsync("identity/exportMyData"))!["sections"]!["notifications"]!;

        section["settings"]!.ToString(Newtonsoft.Json.Formatting.None).ShouldBe(
            """{"combineDay":{"inApp":true,"email":true},"measureAgain":{"inApp":true,"email":false},"changedAt":null}""");
        ((JArray)section["items"]!).ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_removes_the_parents_settings_notifications_and_outbox_emails_only_and_a_second_run_does_nothing()
    {
        var a = await FamilyWithItemsAndEmailAsync();
        var b = await FamilyWithItemsAndEmailAsync();
        (await StoredAsync(a.UserId)).ShouldBe((1, 1, 1));

        for (var run = 0; run < 2; run++)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IAccountData>().DeleteAsync(a.UserId, CancellationToken.None);
        }

        (await StoredAsync(a.UserId)).ShouldBe((0, 0, 0));
        (await StoredAsync(b.UserId)).ShouldBe((1, 1, 1));
    }

    [Fact]
    public void The_contributor_runs_before_the_athletes_section()
    {
        using var scope = factory.Services.CreateScope();
        var contributor = scope.ServiceProvider.GetServices<IAccountDataContributor>().Single(x => x.Section == "notifications");
        contributor.Order.ShouldBe(0);
        contributor.Order.ShouldBeLessThan(IAccountDataContributor.AthletesOrder);
    }

    [Fact]
    public async Task Cleanup_deletes_items_older_than_180_days_but_keeps_each_athletes_newest_measure_again_item()
    {
        var (_, userId) = await factory.NewParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var now = DateTimeOffset.UtcNow;

        async Task<string> AddAsync(NotificationType type, int daysAgo)
        {
            using var _ = factory.Clock.Set(now.AddDays(-daysAgo));
            var key = $"{type}:{daysAgo}:{Guid.NewGuid():N}";
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<INotificationWriter>().AddAsync(
                userId, type, [new AthleteNotification(ava, key, new { })], null, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
            return key;
        }

        var oldCombineDay = await AddAsync(NotificationType.CombineDayRequested, 200);
        var recentCombineDay = await AddAsync(NotificationType.CombineDayConfirmed, 170);
        var olderMeasureAgain = await AddAsync(NotificationType.MeasureAgain, 400);
        var newestMeasureAgain = await AddAsync(NotificationType.MeasureAgain, 250);

        await factory.Jobs.RunAsync(typeof(NotificationCleanupJob));

        var keys = (await factory.NotificationsOfAsync(userId)).Select(x => x.DedupKey).ToList();
        keys.ShouldBe([newestMeasureAgain, recentCombineDay], ignoreOrder: true);
        keys.ShouldNotContain(oldCombineDay);
        keys.ShouldNotContain(olderMeasureAgain);
    }
}
