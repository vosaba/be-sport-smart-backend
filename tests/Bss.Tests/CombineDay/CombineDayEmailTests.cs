using System.Text.RegularExpressions;
using Bss.CombineDay.Emails;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using F = Bss.Tests.Infrastructure.CombineDayAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C5 emails and in-app items: "We got your Combine Day request" to the parent (names in the body, never in the
/// subject; unsubscribe link with category CombineDay; follows the parent's Combine Day email setting), "New Combine Day
/// request" to the staff address (phone, ZIP, athletes; no unsubscribe link; whatever the parent's settings), one
/// in-app item per athlete, and what happens when the staff address is missing.
/// </summary>
[Collection(CombineDayCollection.Name)]
public partial class CombineDayEmailTests(CombineDayAppFactory factory)
{
    private async Task DispatchAllAsync()
    {
        while (await factory.DispatchAsync() > 0)
        {
        }
    }

    [Fact]
    public async Task Create_sends_one_parent_email_and_one_staff_email_and_writes_an_item_per_athlete()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia", "Female", 11);
        var request = await F.CreateAsync(parent.Client, leo, mia);
        var requestId = (Guid)request["id"]!;

        // Queued with the request: ids only, never a name, a phone or a ZIP in the parent's row.
        var outbox = await factory.OutboxAsync();
        outbox.Count.ShouldBe(2);
        var parentRow = outbox.Single(x => !x.ToStaff);
        parentRow.DedupKey.ShouldBe($"combine-day-requested:{requestId:D}");
        parentRow.Data.ShouldNotContain("Leo");
        parentRow.Data.ShouldNotContain("12345");
        parentRow.Data.ShouldNotContain("5550100");
        var staffRow = outbox.Single(x => x.ToStaff);
        staffRow.DedupKey.ShouldBe($"staff-combine-day-new:{requestId:D}");
        staffRow.Data.ShouldNotContain("Leo");
        staffRow.Data.ShouldNotContain("5550100");

        await DispatchAllAsync();

        var sent = factory.Transport.Sent.ToList();
        sent.Count.ShouldBe(2);
        var toParent = sent.Single(x => x.To == parent.Email);
        toParent.Template.ShouldBe(CombineDayRequestedEmail.TemplateName);
        toParent.Subject.ShouldBe("We got your Combine Day request");
        foreach (var body in new[] { toParent.Html, toParent.Text })
        {
            body.ShouldContain("Leo");
            body.ShouldContain("Mia");
            body.ShouldContain("12345");
            body.ShouldContain("Sat, Sun");
            body.ShouldContain("+15550100");
            body.ShouldContain("within 2 days");
            body.ShouldContain($"{EmailAppFactory.BaseUrl}/combine-day");
        }

        var token = UnsubscribeToken().Match(toParent.Text).Groups[1].Value;
        token.ShouldNotBeEmpty();
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IUnsubscribeLinks>().TryReadToken(token, out var who, out var category).ShouldBeTrue();
            who.ShouldBe(userId);
            category.ShouldBe(EmailCategory.CombineDay);
        }

        var toStaff = sent.Single(x => x.To == EmailAppFactory.StaffAddress);
        toStaff.Template.ShouldBe(StaffCombineDayNewEmail.TemplateName);
        toStaff.Subject.ShouldBe("New Combine Day request · ZIP 12345 · 2 athletes");
        toStaff.Text.ShouldContain(parent.Email);
        toStaff.Text.ShouldContain("+15550100");
        toStaff.Text.ShouldContain("Sat, Sun");
        toStaff.Text.ShouldContain("Leo, 14, boy · Mia, 11, girl");
        toStaff.Html.ShouldNotContain("/unsubscribe");
        toStaff.Text.ShouldNotContain("/unsubscribe");

        foreach (var message in sent)
        {
            message.Subject.ShouldNotContain("Leo");
            message.Subject.ShouldNotContain("Mia");
        }

        var items = await factory.NotificationsOfAsync(userId);
        items.Count.ShouldBe(2);
        items.ShouldAllBe(x => x.Type == NotificationType.CombineDayRequested);
        items.Select(x => x.AthleteId).ShouldBe([leo, mia], ignoreOrder: true);
        items.Select(x => x.DedupKey).ShouldBe(
            [$"combine-day-requested:{requestId:D}:{leo:D}", $"combine-day-requested:{requestId:D}:{mia:D}"], ignoreOrder: true);
        var leoItem = items.Single(x => x.AthleteId == leo);
        leoItem.Data.ShouldContain(requestId.ToString("D"));
        leoItem.Data.ShouldContain(F.TicketOf(request, leo).ToString("D"));
        leoItem.Data.ShouldNotContain("Leo");
    }

    [Fact]
    public async Task With_the_parents_Combine_Day_email_off_only_the_staff_email_goes_and_the_items_are_written()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        await parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { combineDay = new { email = false } });
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");

        await F.CreateAsync(parent.Client, leo, mia);
        await DispatchAllAsync();

        (await factory.OutboxAsync()).ShouldAllBe(x => x.ToStaff);
        factory.Transport.Sent.ShouldHaveSingleItem().To.ShouldBe(EmailAppFactory.StaffAddress);
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task An_athlete_deleted_before_sending_is_left_out_and_the_staff_email_still_goes()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        await F.CreateAsync(parent.Client, mia);
        await parent.Client.CallForJsonAsync("athletes/deleteAthlete", new { athleteId = mia, cancelOpenCombineDay = true });

        await DispatchAllAsync();

        var outbox = await factory.OutboxAsync();
        var parentRow = outbox.Single(x => !x.ToStaff);
        parentRow.Status.ShouldBe(EmailOutboxStatus.Skipped);
        parentRow.SkipReason.ShouldBe(EmailSkipReasons.AthleteDeleted);

        var staff = factory.Transport.Sent.Where(x => x.To == EmailAppFactory.StaffAddress).ToList();
        staff.Count.ShouldBe(2);
        staff.Single(x => x.Template == StaffCombineDayNewEmail.TemplateName).Text.ShouldContain("an athlete was removed");
        staff.ShouldAllBe(x => !x.Html.Contains("Mia") && !x.Text.Contains("Mia"));
    }

    [Theory]
    [InlineData("", EmailSkipReasons.NoEmail)]
    [InlineData("ADMIN_EMAIL", EmailSkipReasons.NotAllowed)]
    public async Task Without_a_real_staff_address_the_staff_email_is_skipped_once_never_retried(string adminEmail, string reason)
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        await F.CreateAsync(parent.Client, mia);

        // The dispatcher as the app builds it, with the local placeholder or an empty staff address.
        using (var scope = factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var dispatcher = new EmailDispatcher(
                sp.GetRequiredService<INotificationsDbContext>(),
                sp,
                sp.GetRequiredService<IEmailRenderer>(),
                sp.GetRequiredService<IEmailSender>(),
                sp.GetRequiredService<IUserDirectory>(),
                sp.GetRequiredService<IEmailPreferences>(),
                sp.GetRequiredService<IUnsubscribeLinks>(),
                sp.GetRequiredService<IOptions<EmailOutboxConfiguration>>(),
                Options.Create(new StaffEmailConfiguration { AdminEmail = adminEmail }),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<EmailDispatcher>>());
            while (await dispatcher.DispatchDueAsync(CancellationToken.None) > 0)
            {
            }
        }

        var staffRow = (await factory.OutboxAsync()).Single(x => x.ToStaff);
        staffRow.Status.ShouldBe(EmailOutboxStatus.Skipped);
        staffRow.SkipReason.ShouldBe(reason);
        staffRow.Attempts.ShouldBe(1);
        factory.Transport.Sent.ShouldHaveSingleItem().To.ShouldBe(parent.Email);
    }

    [GeneratedRegex(@"/unsubscribe#t=([A-Za-z0-9_\-]+)")]
    private static partial Regex UnsubscribeToken();
}
