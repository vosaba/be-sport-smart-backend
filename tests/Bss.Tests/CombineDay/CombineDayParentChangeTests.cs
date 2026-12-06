using System.Net;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C5: AskCombineDayReschedule and CancelCombineDayTickets: everyone or one athlete, new preferred days, the reason
/// reaching staff, ownership (404), closed tickets, too late once the visit began (in the place's time zone), and
/// startsAtUtc across time zones.
/// </summary>
[Collection(CombineDayCollection.Name)]
public class CombineDayParentChangeTests(CombineDayAppFactory factory)
{
    private async Task DispatchAllAsync()
    {
        while (await factory.DispatchAsync() > 0)
        {
        }
    }

    private async Task<(TestParent Parent, Guid Leo, Guid Mia, JObject Request)> FamilyWithRequestAsync()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        return (parent, leo, mia, await F.CreateAsync(parent.Client, leo, mia));
    }

    private List<EmailMessageView> StaffChanged() => factory.Transport.Sent
        .Where(x => x.Template == StaffCombineDayChangedEmail.TemplateName)
        .Select(x => new EmailMessageView(x.To, x.Subject, x.Text, x.Html))
        .ToList();

    private sealed record EmailMessageView(string To, string Subject, string Text, string Html);

    [Fact]
    public async Task Ask_to_move_for_everyone_moves_every_open_ticket_stores_new_days_and_tells_staff()
    {
        await factory.ResetEmailAsync();
        var (parent, leo, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;
        await factory.SetTicketAsync(F.TicketOf(request, mia), CombineDayTicketStatus.Confirmed, new DateOnly(2030, 3, 13), new TimeOnly(10, 30), "America/New_York", "Northside Sports Lab");

        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Ask, new { requestId, preferredDays = new[] { "Sun" } }))!;

        answer["preferredDays"]!.Select(x => (string)x!).ShouldBe(["Sun"]);
        answer["tickets"]!.ShouldAllBe(x => (string?)x["status"] == "RescheduleRequested");
        var miaTicket = answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == mia);
        ((string?)miaTicket["scheduledOn"]).ShouldBe("2030-03-13"); // the old date is kept: "asked to move"
        ((string?)miaTicket["startTime"]).ShouldBe("10:30");

        await DispatchAllAsync();
        var staff = StaffChanged().ShouldHaveSingleItem();
        staff.To.ShouldBe(EmailAppFactory.StaffAddress);
        staff.Subject.ShouldBe("Combine Day request changed · ZIP 12345");
        staff.Text.ShouldContain("A parent asked to move");
        staff.Text.ShouldContain("For Leo and Mia.");
        staff.Text.ShouldContain("New preferred days: Sun.");
        staff.Text.ShouldContain("The ticket keeps its date until you move it.");
        staff.Text.ShouldContain("+15550100");
    }

    [Fact]
    public async Task Ask_to_move_for_one_athlete_leaves_the_other_ticket_alone()
    {
        var (parent, leo, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;

        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Ask, new { requestId, ticketIds = new[] { F.TicketOf(request, leo) } }))!;

        ((string?)answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == leo)["status"]).ShouldBe("RescheduleRequested");
        ((string?)answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == mia)["status"]).ShouldBe("Requested");
        answer["preferredDays"]!.Select(x => (string)x!).ShouldBe(["Sat", "Sun"]);
    }

    [Fact]
    public async Task Ask_to_move_with_bad_days_answers_PreferredDaysInvalid_and_changes_nothing()
    {
        var (parent, _, _, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;

        await parent.Client.CallForErrorAsync(F.Ask, new { requestId, preferredDays = new[] { "Someday" } }, "PreferredDaysInvalid");

        (await factory.RequestAsync(requestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);
    }

    [Fact]
    public async Task Cancel_for_one_athlete_keeps_the_other_and_the_reason_reaches_staff()
    {
        await factory.ResetEmailAsync();
        var (parent, leo, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;

        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Cancel, new
        {
            requestId,
            ticketIds = new[] { F.TicketOf(request, mia) },
            reason = "DateDoesntWork",
        }))!;

        var miaTicket = answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == mia);
        ((string?)miaTicket["status"]).ShouldBe("Cancelled");
        ((string?)miaTicket["cancelReason"]).ShouldBe("ParentCancelled");
        ((string?)miaTicket["parentReason"]).ShouldBe("DateDoesntWork");
        miaTicket["cancelledAt"]!.Type.ShouldNotBe(JTokenType.Null);
        ((string?)answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == leo)["status"]).ShouldBe("Requested");
        ((string?)answer["status"]).ShouldBe("Requested");

        var stored = (await factory.TicketAsync(F.TicketOf(request, mia)))!;
        stored.CancelledBy.ShouldNotBeNull();

        await DispatchAllAsync();
        var staff = StaffChanged().ShouldHaveSingleItem();
        staff.Text.ShouldContain("A parent cancelled");
        staff.Text.ShouldContain("Their reason: The date doesn’t work.");
        staff.Text.ShouldContain("For Mia.");
        staff.Text.ShouldNotContain("Leo");

        // Only the staff hear about it: the parent did it themselves.
        factory.Transport.Sent.Where(x => x.To == parent.Email).ShouldAllBe(x => x.Template == CombineDayRequestedEmail.TemplateName);
    }

    [Fact]
    public async Task Cancel_for_everyone_closes_the_request_and_a_bad_reason_answers_CancelReasonInvalid()
    {
        var (parent, _, _, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;

        await parent.Client.CallForErrorAsync(F.Cancel, new { requestId, reason = "Bored" }, "CancelReasonInvalid");
        (await factory.RequestAsync(requestId))!.Status.ShouldBe(CombineDayRequestStatus.Requested);

        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Cancel, new { requestId }))!;
        ((string?)answer["status"]).ShouldBe("Cancelled");
        answer["tickets"]!.ShouldAllBe(x => (string?)x["parentReason"] == null);

        var error = await parent.Client.CallForErrorAsync(F.Cancel, new { requestId }, "TicketNotOpen");
        ((string?)error["errorData"]!["ticketIds"]).ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_completed_ticket_is_not_touched_and_naming_it_answers_TicketNotOpen()
    {
        var (parent, leo, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;
        var miaTicket = F.TicketOf(request, mia);
        await factory.SetTicketAsync(miaTicket, CombineDayTicketStatus.Completed, new DateOnly(2026, 3, 13), new TimeOnly(10, 30), "America/New_York");

        var error = await parent.Client.CallForErrorAsync(F.Cancel, new { requestId, ticketIds = new[] { miaTicket } }, "TicketNotOpen");
        ((string?)error["errorData"]!["ticketIds"]).ShouldBe(miaTicket.ToString("D"));

        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId });
        (await factory.TicketAsync(miaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Completed);
        (await factory.TicketAsync(F.TicketOf(request, leo)))!.Status.ShouldBe(CombineDayTicketStatus.Cancelled);
    }

    [Fact]
    public async Task Another_parents_request_or_a_ticket_outside_the_request_answers_404_and_changes_nothing()
    {
        var (owner, _, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;
        var (stranger, _) = await factory.NewParentAsync();

        foreach (var route in new[] { F.Ask, F.Cancel })
        {
            using (var response = await stranger.Client.CallAsync(route, new { requestId }))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            }

            using (var response = await owner.Client.CallAsync(route, new { requestId, ticketIds = new[] { Guid.NewGuid() } }))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            }
        }

        (await factory.RequestAsync(requestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);
        (await factory.TicketAsync(F.TicketOf(request, mia)))!.CancelledAt.ShouldBeNull();
    }

    [Fact]
    public async Task Once_the_visit_has_begun_in_its_time_zone_changes_answer_CombineDayTooLate()
    {
        var (parent, leo, mia, request) = await FamilyWithRequestAsync();
        var requestId = (Guid)request["id"]!;
        var miaTicket = F.TicketOf(request, mia);
        var leoTicket = F.TicketOf(request, leo);

        // Real time (signed-in tokens follow the clock): Mia's visit began 2 minutes ago in New York, Leo's is in an hour
        // in Los Angeles.
        var ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var la = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var now = DateTimeOffset.UtcNow;
        var miaStart = Minute(TimeZoneInfo.ConvertTime(now.AddMinutes(-2), ny).DateTime);
        var leoStart = Minute(TimeZoneInfo.ConvertTime(now.AddMinutes(60), la).DateTime);
        await factory.SetTicketAsync(miaTicket, CombineDayTicketStatus.Confirmed, DateOnly.FromDateTime(miaStart), TimeOnly.FromDateTime(miaStart), "America/New_York", "Northside Sports Lab");
        await factory.SetTicketAsync(leoTicket, CombineDayTicketStatus.Confirmed, DateOnly.FromDateTime(leoStart), TimeOnly.FromDateTime(leoStart), "America/Los_Angeles");

        var list = (JObject)(await parent.Client.CallForJsonAsync(F.List))!;
        var tickets = list["requests"]![0]!["tickets"]!;
        var miaDto = tickets.Single(x => (Guid)x["id"]! == miaTicket);
        ((DateTime)miaDto["startsAtUtc"]!).ShouldBe(TimeZoneInfo.ConvertTimeToUtc(miaStart, ny));
        ((string?)miaDto["startTime"]).ShouldBe(miaStart.ToString("HH:mm"));
        ((string?)miaDto["timeZoneId"]).ShouldBe("America/New_York");
        ((string?)miaDto["placeName"]).ShouldBe("Northside Sports Lab");
        ((DateTime)tickets.Single(x => (Guid)x["id"]! == leoTicket)["startsAtUtc"]!).ShouldBe(TimeZoneInfo.ConvertTimeToUtc(leoStart, la));

        var error = await parent.Client.CallForErrorAsync(F.Ask, new { requestId, ticketIds = new[] { miaTicket } }, "CombineDayTooLate");
        ((string?)error["errorData"]!["ticketIds"]).ShouldBe(miaTicket.ToString("D"));
        await parent.Client.CallForErrorAsync(F.Cancel, new { requestId, ticketIds = new[] { miaTicket } }, "CombineDayTooLate");

        // "Everyone" skips the started ticket and changes the rest.
        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Cancel, new { requestId }))!;
        ((string?)answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == leo)["status"]).ShouldBe("Cancelled");
        ((string?)answer["tickets"]!.Single(x => (Guid?)x["athleteId"] == mia)["status"]).ShouldBe("Confirmed");

        // With only the started ticket left open, "everyone" is too late.
        await parent.Client.CallForErrorAsync(F.Ask, new { requestId }, "CombineDayTooLate");
        (await factory.TicketAsync(miaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Confirmed);
    }

    private static DateTime Minute(DateTime local)
        => new(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData("America/New_York", 2027, 3, 13, 15, 30)] // EST, UTC-5
    [InlineData("America/New_York", 2027, 3, 20, 14, 30)] // EDT, UTC-4
    [InlineData("America/Los_Angeles", 2027, 7, 10, 17, 30)] // PDT, UTC-7
    [InlineData("America/Phoenix", 2027, 7, 10, 17, 30)] // MST all year, UTC-7
    public void StartsAtUtc_is_the_local_start_in_the_places_time_zone(string zone, int y, int m, int d, int hourUtc, int minuteUtc)
    {
        CombineDayTimes.StartsAtUtc(new DateOnly(y, m, d), new TimeOnly(10, 30), zone)
            .ShouldBe(new DateTime(y, m, d, hourUtc, minuteUtc, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void StartsAtUtc_is_null_without_a_date_a_time_or_a_known_zone()
    {
        CombineDayTimes.StartsAtUtc(null, new TimeOnly(10, 30), "America/New_York").ShouldBeNull();
        CombineDayTimes.StartsAtUtc(new DateOnly(2027, 3, 13), null, "America/New_York").ShouldBeNull();
        CombineDayTimes.StartsAtUtc(new DateOnly(2027, 3, 13), new TimeOnly(10, 30), "Mars/Olympus").ShouldBeNull();
    }
}
