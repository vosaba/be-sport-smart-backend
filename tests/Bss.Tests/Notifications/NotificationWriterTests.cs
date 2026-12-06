using Bss.Athletes.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Emails;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Notifications;

/// <summary>
/// G5-C3 <see cref="INotificationWriter"/>: one row per athlete always (the dedupe anchor, hidden while the in-app
/// setting is off), one email per event only while the email setting is on, nothing saved until the caller saves.
/// </summary>
[Collection(NotificationsCollection.Name)]
public class NotificationWriterTests(NotificationsAppFactory factory)
{
    private static readonly object CombineDayData = new Dictionary<string, object>
    {
        [NotificationDataKeys.RequestId] = Guid.Parse("4b1f6a9e-0c55-4a8e-9a43-1f1b0f6d0a01"),
        [NotificationDataKeys.ScheduledOn] = new DateOnly(2027, 3, 13),
        [NotificationDataKeys.PlaceName] = "Northside Sports Lab",
    };

    private static MeasureAgainEmailData EmailData(params Guid[] athleteIds)
        => new(athleteIds.Select(x => new MeasureAgainEmailAthlete(x, new DateOnly(2026, 9, 5))).ToArray());

    private async Task<NotificationWriteResult> WriteMeasureAgainAsync(Guid parentUserId, Guid athleteId, string key, bool save = true)
    {
        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
        var result = await writer.AddAsync(
            parentUserId,
            NotificationType.MeasureAgain,
            [new AthleteNotification(athleteId, key, new Dictionary<string, object> { [NotificationDataKeys.LastMeasuredOn] = new DateOnly(2026, 9, 5) })],
            new NotificationEmail(MeasureAgainEmail.TemplateName, EmailData(athleteId), "email:" + key),
            CancellationToken.None);
        if (save)
        {
            await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        }

        return result;
    }

    private static string NewKey(string prefix = "test") => $"{prefix}:{Guid.NewGuid():N}";

    [Fact]
    public async Task Nothing_is_saved_until_the_caller_saves()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });

        var result = await WriteMeasureAgainAsync(userId, athleteId, NewKey(), save: false);

        result.Added.Count.ShouldBe(1);
        result.Email.ShouldNotBeNull();
        (await factory.NotificationsOfAsync(userId)).ShouldBeEmpty();
        (await factory.OutboxOfAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task One_row_per_athlete_and_one_email_for_the_event_saved_with_the_callers_change()
    {
        var (_, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo");
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var requestId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
            var result = await writer.AddAsync(
                userId, [leo, mia], NotificationType.CombineDayRequested, CombineDayData,
                $"combine-day-requested:{requestId:D}", EmailTestTemplates.Parent,
                new TestParentEmailData([leo, mia], "received", "5 Dec"), CancellationToken.None);
            result.Added.Count.ShouldBe(2);
            await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        }

        var rows = await factory.NotificationsOfAsync(userId);
        rows.Select(x => x.AthleteId).ShouldBe([leo, mia], ignoreOrder: true);
        rows.ShouldAllBe(x => x.Type == NotificationType.CombineDayRequested && x.Category == NotificationCategory.CombineDay && x.ReadAt == null);
        rows.Select(x => x.DedupKey).ShouldBe([$"combine-day-requested:{requestId:D}:{leo:D}", $"combine-day-requested:{requestId:D}:{mia:D}"], ignoreOrder: true);
        var data = JObject.Parse(rows[0].Data);
        ((string?)data["requestId"]).ShouldBe("4b1f6a9e-0c55-4a8e-9a43-1f1b0f6d0a01");
        ((string?)data["scheduledOn"]).ShouldBe("2027-03-13");

        // Combine Day email is on by default: one outbox row for the whole event.
        var email = (await factory.OutboxOfAsync(userId)).ShouldHaveSingleItem();
        email.Template.ShouldBe(EmailTestTemplates.Parent);
        email.DedupKey.ShouldBe($"combine-day-requested:{requestId:D}");
    }

    [Fact]
    public async Task With_the_categorys_email_off_the_row_is_written_and_no_email_is_queued()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");

        // "Time to measure again" email is off by default.
        var result = await WriteMeasureAgainAsync(userId, athleteId, NewKey());

        result.Added.Count.ShouldBe(1);
        result.Email.ShouldBeNull();
        (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem();
        (await factory.OutboxOfAsync(userId)).ShouldBeEmpty();

        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });
        (await WriteMeasureAgainAsync(userId, athleteId, NewKey())).Email.ShouldNotBeNull();
        (await factory.OutboxOfAsync(userId)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task With_the_in_app_setting_off_the_row_is_still_written_and_GetNotifications_hides_it()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { inApp = false } });

        var key = NewKey("measure-again");
        (await WriteMeasureAgainAsync(userId, athleteId, key)).Added.Count.ShouldBe(1);

        (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem().DedupKey.ShouldBe(key);
        var list = (await parent.Client.CallForJsonAsync("notifications/getNotifications"))!;
        ((JArray)list["items"]!).ShouldBeEmpty();
        ((int)list["unreadCount"]!).ShouldBe(0);

        // Back on: the item is there at once.
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { inApp = true } });
        list = (await parent.Client.CallForJsonAsync("notifications/getNotifications"))!;
        ((string?)list["items"]!.ShouldHaveSingleItem()["key"]).ShouldBe(key);
    }

    [Fact]
    public async Task An_existing_key_is_not_added_again_and_brings_no_second_email()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { measureAgain = new { email = true } });
        var key = NewKey();

        (await WriteMeasureAgainAsync(userId, athleteId, key)).Added.Count.ShouldBe(1);
        var again = await WriteMeasureAgainAsync(userId, athleteId, key);

        again.Added.ShouldBeEmpty();
        again.Email.ShouldBeNull();
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(1);
        (await factory.OutboxOfAsync(userId)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_key_staged_on_the_same_context_is_not_added_twice()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        var key = NewKey();

        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
        var first = await writer.AddAsync(userId, NotificationType.MeasureAgain, [new AthleteNotification(athleteId, key, new { })], null, CancellationToken.None);
        var second = await writer.AddAsync(userId, NotificationType.MeasureAgain, [new AthleteNotification(athleteId, key, new { })], null, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();

        first.Added.Count.ShouldBe(1);
        second.Added.ShouldBeEmpty();
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("athleteName")]
    [InlineData("phone")]
    public async Task Data_under_a_key_that_is_not_a_notification_data_key_is_refused(string key)
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();

        await Should.ThrowAsync<ArgumentException>(() => writer.AddAsync(
            userId, NotificationType.MeasureAgain,
            [new AthleteNotification(athleteId, NewKey(), new Dictionary<string, object> { [key] = "Zyxw" })], null, CancellationToken.None));
    }

    [Fact]
    public async Task Data_with_an_email_address_a_number_or_a_nested_object_is_refused()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();

        foreach (var data in new object[]
        {
            new Dictionary<string, object> { [NotificationDataKeys.PlaceName] = "dana@parker.test" },
            new Dictionary<string, object> { [NotificationDataKeys.TicketId] = 12 },
            new Dictionary<string, object> { [NotificationDataKeys.PlaceName] = new { name = "x" } },
            "not an object",
        })
        {
            await Should.ThrowAsync<ArgumentException>(() => writer.AddAsync(
                userId, NotificationType.CombineDayConfirmed, [new AthleteNotification(athleteId, NewKey(), data)], null, CancellationToken.None));
        }

        // A key with an address, an empty key and a too long key.
        foreach (var key in new[] { "x:dana@parker.test", " ", new string('k', 201) })
        {
            await Should.ThrowAsync<ArgumentException>(() => writer.AddAsync(
                userId, NotificationType.MeasureAgain, [new AthleteNotification(athleteId, key, new { })], null, CancellationToken.None));
        }

        scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().Staged<Notification>().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_email_of_another_category_is_refused()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();

        // A MeasureAgain notification can't carry a Combine Day email, nor a staff one.
        foreach (var template in new[] { EmailTestTemplates.Parent, EmailTestTemplates.Staff })
        {
            await Should.ThrowAsync<ArgumentException>(() => writer.AddAsync(
                userId, NotificationType.MeasureAgain, [new AthleteNotification(athleteId, NewKey(), new { })],
                new NotificationEmail(template, new { }, NewKey()), CancellationToken.None));
        }
    }

    [Fact]
    public async Task While_the_dev_seed_runs_the_rows_are_written_and_no_email_is_queued()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<NotificationSuppression>().Suppressed = true;
        var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
        var result = await writer.AddAsync(
            userId, [athleteId], NotificationType.CombineDayRequested, CombineDayData, NewKey("combine-day-requested"),
            EmailTestTemplates.Parent, new TestParentEmailData([athleteId], "seed", "5 Dec"), CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();

        result.Added.Count.ShouldBe(1);
        result.Email.ShouldBeNull();
        (await factory.OutboxOfAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Deleting_the_athlete_deletes_its_notifications()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        await WriteMeasureAgainAsync(userId, athleteId, NewKey());

        await factory.DeleteAthleteAsync(athleteId);

        (await factory.NotificationsOfAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public void Kinds_are_the_frontends_notification_kinds()
    {
        NotificationTypes.All.Select(x => x.Kind()).ShouldBe(
        [
            "combineDayRequested", "combineDayConfirmed", "combineDayMoved", "combineDayCancelled", "combineDayReminder",
            "combineDayResultsIn", "measureAgain",
        ]);
        NotificationTypes.All.Where(x => x.Category() == NotificationCategory.MeasureAgain).ShouldBe([NotificationType.MeasureAgain]);
    }

    [Fact]
    public async Task Two_runs_that_race_on_one_key_the_second_save_is_a_recognised_duplicate()
    {
        var (_, userId) = await factory.NewParentAsync();
        var athleteId = await factory.AddAthleteAsync(userId, "Zyxw");
        var key = NewKey();

        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();
        foreach (var scope in new[] { first, second })
        {
            (await scope.ServiceProvider.GetRequiredService<INotificationWriter>().AddAsync(
                userId, NotificationType.MeasureAgain, [new AthleteNotification(athleteId, key, new { })], null, CancellationToken.None))
                .Added.Count.ShouldBe(1);
        }

        await first.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        var error = await Should.ThrowAsync<Exception>(() => second.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync());

        INotificationWriter.IsDuplicateKey(error).ShouldBeTrue();
        INotificationWriter.IsDuplicateKey(new InvalidOperationException("x")).ShouldBeFalse();
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(1);
    }
}
