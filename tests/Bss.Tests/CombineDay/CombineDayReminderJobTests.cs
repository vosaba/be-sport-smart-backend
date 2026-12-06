using Bss.CombineDay.Emails;
using Bss.CombineDay.Jobs;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayStaffAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C6, <see cref="CombineDayReminderJob"/> with a moved clock: "Combine Day is tomorrow" at 10:00 local the day
/// before (New York and Los Angeles), not at 09:59; only Confirmed tickets; once per visit; one email per parent, date
/// and place; again after a move; never for a visit booked the same day; the parent's email setting respected. The
/// visits are in June 2030 (daylight saving: New York UTC-4, Los Angeles UTC-7). Each test empties the tables first.
/// </summary>
[Collection(CombineDayStaffCollection.Name)]
public class CombineDayReminderJobTests(CombineDayStaffAppFactory factory)
{
    private const string Place = "Northside Sports Lab";
    private const string Address = "12 Fieldhouse Lane, Lakemont";
    private static readonly DateOnly Visit = new(2030, 6, 14);

    /// <summary>10:00 local on the day before the visit, as a UTC instant.</summary>
    private static DateTimeOffset TenTheDayBefore(string zoneId)
    {
        var local = Visit.AddDays(-1).ToDateTime(new TimeOnly(10, 0));
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    private async Task<(TestParent Parent, Guid UserId, Guid[] Athletes, Guid RequestId, Guid[] Tickets)> FamilyAsync(params string[] names)
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athletes = new List<Guid>();
        foreach (var name in names)
        {
            athletes.Add(await factory.AddAthleteAsync(userId, name));
        }

        var request = await CombineDayAppFactory.CreateAsync(parent.Client, athletes.ToArray());
        return (parent, userId, athletes.ToArray(), (Guid)request["id"]!, athletes.Select(x => CombineDayAppFactory.TicketOf(request, x)).ToArray());
    }

    private Task BookAsync(Guid ticketId, string zone = "America/New_York", string time = "10:30", string place = Place, DateOnly? on = null)
        => factory.SetTicketAsync(ticketId, CombineDayTicketStatus.Confirmed, on ?? Visit, TimeOnly.Parse(time), zone, place, Address);

    private async Task<List<Notification>> RemindersAsync(Guid userId)
        => (await factory.NotificationsOfAsync(userId)).Where(x => x.Type == NotificationType.CombineDayReminder).ToList();

    private List<Bss.Infrastructure.Email.Abstractions.EmailMessage> ReminderEmails(string to)
        => factory.Transport.Sent.Where(x => x.To == to && x.Template == CombineDayTicketEmails.ReminderTemplate).ToList();

    private async Task StartAsync()
    {
        await factory.ClearCombineDayAsync();
    }

    [Fact]
    public async Task Only_confirmed_tickets_get_a_reminder()
    {
        await StartAsync();
        var family = await FamilyAsync("Ana", "Ben", "Cleo", "Dev", "Eli");
        var statuses = new[]
        {
            CombineDayTicketStatus.Requested, CombineDayTicketStatus.RescheduleRequested, CombineDayTicketStatus.Confirmed,
            CombineDayTicketStatus.Completed, CombineDayTicketStatus.Cancelled,
        };
        for (var i = 0; i < statuses.Length; i++)
        {
            await factory.SetTicketAsync(family.Tickets[i], statuses[i], Visit, new TimeOnly(10, 30), "America/New_York", Place, Address);
        }

        await factory.ResetEmailAsync();
        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));

        var item = (await RemindersAsync(family.UserId)).ShouldHaveSingleItem();
        item.AthleteId.ShouldBe(family.Athletes[2]);
        var email = ReminderEmails(family.Parent.Email).ShouldHaveSingleItem();
        email.Text.ShouldContain("Cleo, ");
        foreach (var other in new[] { "Ana", "Ben", "Dev", "Eli" })
        {
            email.Text.ShouldNotContain(other);
        }

        var tickets = (await factory.RequestAsync(family.RequestId))!.Tickets;
        tickets.Where(x => x.ReminderSentAt != null).Select(x => x.Id).ShouldBe([family.Tickets[2]]);
    }

    [Theory]
    [InlineData("America/New_York")]
    [InlineData("America/Los_Angeles")]
    public async Task The_reminder_goes_at_10_local_the_day_before_not_at_09_59_and_only_once(string zone)
    {
        await StartAsync();
        var family = await FamilyAsync("Mia");
        await BookAsync(family.Tickets[0], zone);
        await factory.ResetEmailAsync();
        var ten = TenTheDayBefore(zone);

        await factory.RunReminderAsync(ten.AddMinutes(-1));
        (await RemindersAsync(family.UserId)).ShouldBeEmpty();
        (await factory.TicketAsync(family.Tickets[0]))!.ReminderSentAt.ShouldBeNull();

        await factory.RunReminderAsync(ten);
        var item = (await RemindersAsync(family.UserId)).ShouldHaveSingleItem();
        item.DedupKey.ShouldBe(CombineDayTicketEmails.ReminderItemKey(family.Tickets[0], Visit, new TimeOnly(10, 30)));
        var data = ItemData(item.Data);
        ((string?)data["ticketId"]).ShouldBe(family.Tickets[0].ToString("D"));
        ((string?)data["requestId"]).ShouldBe(family.RequestId.ToString("D"));
        ((string?)data["scheduledOn"]).ShouldBe("2030-06-14");
        ((string?)data["timeZoneId"]).ShouldBe(zone);
        (await factory.TicketAsync(family.Tickets[0]))!.ReminderSentAt!.Value.ShouldBe(ten.UtcDateTime, TimeSpan.FromSeconds(5));

        var email = ReminderEmails(family.Parent.Email).ShouldHaveSingleItem();
        email.Subject.ShouldBe("Combine Day is tomorrow");
        email.Text.ShouldContain("Fri 14 Jun, 10:30 · Northside Sports Lab, 12 Fieldhouse Lane, Lakemont. About 45 minutes.");
        email.Text.ShouldContain("Mia, ");
        email.Text.ShouldContain("/unsubscribe#t=");
        email.Html.ShouldContain("Admit one athlete");

        // Later runs that day send nothing more.
        await factory.RunReminderAsync(ten.AddHours(1).AddMinutes(5));
        await factory.RunReminderAsync(ten.AddHours(9));
        (await RemindersAsync(family.UserId)).Count.ShouldBe(1);
        ReminderEmails(family.Parent.Email).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Two_athletes_of_one_parent_on_the_same_day_and_place_get_one_email_and_two_items()
    {
        await StartAsync();
        var family = await FamilyAsync("Leo", "Mia");
        await BookAsync(family.Tickets[0], time: "11:15");
        await BookAsync(family.Tickets[1], time: "10:30");
        var other = await FamilyAsync("Ada");
        await BookAsync(other.Tickets[0], place: "Lakemont Fieldhouse");
        await factory.ResetEmailAsync();

        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));

        (await RemindersAsync(family.UserId)).Select(x => x.AthleteId).ShouldBe(family.Athletes, ignoreOrder: true);
        var email = ReminderEmails(family.Parent.Email).ShouldHaveSingleItem();
        email.Text.ShouldContain("Fri 14 Jun, from 10:30 · Northside Sports Lab");
        email.Text.ShouldContain("Leo, ");
        email.Text.ShouldContain("Mia, ");
        email.Text.IndexOf("Mia, ", StringComparison.Ordinal).ShouldBeLessThan(email.Text.IndexOf("Leo, ", StringComparison.Ordinal));
        ReminderEmails(other.Parent.Email).ShouldHaveSingleItem().Text.ShouldContain("Lakemont Fieldhouse");
    }

    [Fact]
    public async Task One_parents_athletes_at_two_places_get_one_email_per_place()
    {
        await StartAsync();
        var family = await FamilyAsync("Leo", "Mia");
        await BookAsync(family.Tickets[0]);
        await BookAsync(family.Tickets[1], place: "Lakemont Fieldhouse");
        await factory.ResetEmailAsync();

        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));

        ReminderEmails(family.Parent.Email).Count.ShouldBe(2);
        (await RemindersAsync(family.UserId)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_moved_ticket_gets_a_new_reminder()
    {
        await StartAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var family = await FamilyAsync("Mia");
        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = family.RequestId, scheduledOn = "2030-06-14", startTime = "10:30", placeName = Place, placeAddress = Address,
        });
        await factory.ResetEmailAsync();
        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));
        ReminderEmails(family.Parent.Email).Count.ShouldBe(1);

        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = family.RequestId, scheduledOn = "2030-06-21", startTime = "10:30", placeName = Place, placeAddress = Address,
        });
        (await factory.TicketAsync(family.Tickets[0]))!.ReminderSentAt.ShouldBeNull();
        await factory.RunReminderAsync(TenTheDayBefore("America/New_York").AddDays(7));

        (await RemindersAsync(family.UserId)).Count.ShouldBe(2);
        var emails = ReminderEmails(family.Parent.Email);
        emails.Count.ShouldBe(2);
        emails[1].Text.ShouldContain("Fri 21 Jun, 10:30");
    }

    [Fact]
    public async Task A_visit_booked_for_the_same_day_gets_no_reminder_and_a_late_run_the_evening_before_still_sends()
    {
        await StartAsync();
        var sameDay = await FamilyAsync("Ada");
        await BookAsync(sameDay.Tickets[0]);
        await factory.ResetEmailAsync();

        // 00:05 on the visit's day in New York: it is today, not tomorrow.
        await factory.RunReminderAsync(TenTheDayBefore("America/New_York").AddHours(14).AddMinutes(5));
        (await RemindersAsync(sameDay.UserId)).ShouldBeEmpty();

        // 23:55 the evening before (the host slept all day): still sent.
        await factory.RunReminderAsync(TenTheDayBefore("America/New_York").AddHours(13).AddMinutes(55));
        (await RemindersAsync(sameDay.UserId)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task With_the_parents_Combine_Day_email_off_the_item_is_written_and_no_email_goes()
    {
        await StartAsync();
        var family = await FamilyAsync("Mia");
        await family.Parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { combineDay = new { email = false } });
        await BookAsync(family.Tickets[0]);
        await factory.ResetEmailAsync();

        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));

        (await RemindersAsync(family.UserId)).ShouldHaveSingleItem();
        ReminderEmails(family.Parent.Email).ShouldBeEmpty();
        (await factory.OutboxAsync()).ShouldBeEmpty();
        (await factory.TicketAsync(family.Tickets[0]))!.ReminderSentAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_ticket_in_a_zone_the_server_doesnt_know_is_skipped()
    {
        await StartAsync();
        var family = await FamilyAsync("Mia");
        await factory.SetTicketAsync(family.Tickets[0], CombineDayTicketStatus.Confirmed, Visit, new TimeOnly(10, 30), "Mars/Olympus_Mons", Place, Address);
        await factory.ResetEmailAsync();

        await factory.RunReminderAsync(TenTheDayBefore("America/New_York"));

        (await RemindersAsync(family.UserId)).ShouldBeEmpty();
        factory.Transport.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void The_reminder_is_a_durable_cron_job_hourly_at_minute_5_that_the_app_finds()
    {
        var config = factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value;
        var jobs = config.CronJobs;
        Bss.Infrastructure.Jobs.JobFinder.GetJobTypes(config).ShouldContain(typeof(CombineDayReminderJob)); // found and registered

        var reminder = jobs.Single(x => x.Name == nameof(CombineDayReminderJob));
        reminder.CronExpression.ShouldBe("5 * * * *");
        reminder.Storage.ShouldBe(JobStorageKind.Durable);
        typeof(CombineDayReminderJob).GetCustomAttributes(typeof(AutomaticRetryAttribute), false).ShouldBeEmpty();
    }

    /// <summary>An item's data as stored: strings only (dates are not parsed).</summary>
    private static JObject ItemData(string json)
        => Newtonsoft.Json.JsonConvert.DeserializeObject<JObject>(json, new Newtonsoft.Json.JsonSerializerSettings { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })!;
}
