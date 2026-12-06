using System.Net;
using System.Text.RegularExpressions;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayStaffAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C6, the staff commands (Admin only): mark contacted, confirm or move, cancel. Who may call them; what each does to
/// the tickets (audit ids and times); the parent's in-app items and the one email per action (subjects without names,
/// unsubscribe link with category CombineDay, the parent's setting respected); first confirmation vs move vs same values
/// vs a kept date; the errors with their errorData.
/// </summary>
[Collection(CombineDayStaffCollection.Name)]
public partial class CombineDayStaffCommandTests(CombineDayStaffAppFactory factory)
{
    private const string Place = "Northside Sports Lab";
    private const string Address = "12 Fieldhouse Lane, Lakemont";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static string Day(int daysAhead) => Today.AddDays(daysAhead).ToString("yyyy-MM-dd");

    private static object Confirm(Guid requestId, string scheduledOn, string startTime = "10:30", Guid[]? ticketIds = null,
        string? timeZoneId = "America/New_York", string? placeName = Place, string? placeAddress = Address)
        => new { requestId, ticketIds = ticketIds ?? [], scheduledOn, startTime, timeZoneId, placeName, placeAddress };

    private async Task<Family> FamilyAsync()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia", "Female", 11);
        var request = await CombineDayAppFactory.CreateAsync(parent.Client, leo, mia);
        return new Family(parent, userId, leo, mia, (Guid)request["id"]!, request);
    }

    private sealed record Family(TestParent Parent, Guid UserId, Guid Leo, Guid Mia, Guid RequestId, JObject Request)
    {
        public Guid LeoTicket => CombineDayAppFactory.TicketOf(Request, Leo);

        public Guid MiaTicket => CombineDayAppFactory.TicketOf(Request, Mia);
    }

    /// <summary>Starts clean and sends nothing left over from the request itself.</summary>
    private async Task<(HttpClient Staff, Guid StaffId, Family Family)> StartAsync()
    {
        await factory.ClearCombineDayAsync();
        var (staff, staffId) = await factory.NewStaffAsync();
        var family = await FamilyAsync();
        await factory.DispatchAllAsync();
        await factory.ResetEmailAsync();
        return (staff, staffId, family);
    }

    private List<Bss.Infrastructure.Email.Abstractions.EmailMessage> SentTo(string address)
        => factory.Transport.Sent.Where(x => x.To == address).ToList();

    private async Task<List<Notification>> ItemsAsync(Guid userId, NotificationType type)
        => (await factory.NotificationsOfAsync(userId)).Where(x => x.Type == type).ToList();

    private void ShouldHaveCombineDayUnsubscribeLink(string text, Guid userId)
    {
        var token = UnsubscribeToken().Match(text).Groups[1].Value;
        token.ShouldNotBeEmpty();
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IUnsubscribeLinks>().TryReadToken(token, out var who, out var category).ShouldBeTrue();
        who.ShouldBe(userId);
        category.ShouldBe(Bss.Infrastructure.Email.Abstractions.EmailCategory.CombineDay);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_parent_gets_403_and_anonymous_401(string route)
    {
        var (parent, _) = await factory.NewParentAsync();
        using (var response = await parent.Client.CallAsync(route, new { requestId = Guid.NewGuid() }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var anonymous = await factory.CreateHttpsClient().CallAsync(route, new { requestId = Guid.NewGuid() });
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    public static TheoryData<string> Routes()
    {
        var data = new TheoryData<string>();
        foreach (var route in F.StaffRoutes)
        {
            data.Add(route);
        }

        return data;
    }

    [Fact]
    public async Task Swagger_lists_the_staff_commands_and_their_types_for_the_staff_page()
    {
        using var response = await factory.CreateHttpsClient().GetAsync("/swagger/v1/swagger.json");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);

        var json = JObject.Parse(text);
        var paths = ((JObject)json["paths"]!).Properties().Select(x => x.Name).ToList();
        foreach (var route in F.StaffRoutes)
        {
            paths.ShouldContain($"/api/v1/{route}");
        }

        var schemas = ((JObject)json["components"]!["schemas"]!).Properties().Select(x => x.Name).ToList();
        foreach (var schema in new[]
        {
            "StaffGetCombineDayRequestsResponse", "StaffCombineDayRequestDto", "StaffCombineDayTicketDto", "StaffCombineDayAthleteDto",
            "StaffCombineDayCounts", "StaffCombineDayTicketRow", "StaffConfirmCombineDayTicketsRequest", "StaffCancelCombineDayTicketsRequest",
            "StaffMarkCombineDayContactedRequest",
        })
        {
            schemas.ShouldContain(schema);
        }
    }

    [Fact]
    public async Task A_parent_cannot_change_their_own_request_through_a_staff_command()
    {
        var (_, _, family) = await StartAsync();

        using var response = await family.Parent.Client.CallAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);
    }

    [Fact]
    public async Task Mark_contacted_keeps_the_first_time_and_the_note_stays_with_staff()
    {
        var (staff, _, family) = await StartAsync();

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffContacted, new { requestId = family.RequestId, note = "  Saturdays work, mornings best.  " }))!;
        var first = (DateTime)answer["contactedAt"]!;
        ((string?)answer["staffNote"]).ShouldBe("Saturdays work, mornings best.");
        ((string?)answer["status"]).ShouldBe("InTouch");
        ((string?)answer["parentEmail"]).ShouldBe(family.Parent.Email);

        // Again without a note: the first time and the note stay. With "" the note is cleared.
        answer = (JObject)(await staff.CallForJsonAsync(F.StaffContacted, new { requestId = family.RequestId }))!;
        ((DateTime)answer["contactedAt"]!).ShouldBe(first);
        ((string?)answer["staffNote"]).ShouldBe("Saturdays work, mornings best.");
        answer = (JObject)(await staff.CallForJsonAsync(F.StaffContacted, new { requestId = family.RequestId, note = "" }))!;
        answer["staffNote"]!.Type.ShouldBe(JTokenType.Null);

        // The parent sees "in touch", never the note; nobody is notified.
        var mine = (await family.Parent.Client.CallForJsonAsync(CombineDayAppFactory.List))!["requests"]!.Single();
        ((bool)mine["contacted"]!).ShouldBeTrue();
        ((string?)mine["status"]).ShouldBe("InTouch");
        mine.ToString().ShouldNotContain("staffNote");
        (await factory.OutboxAsync()).ShouldBeEmpty();
        (await factory.NotificationsOfAsync(family.UserId)).ShouldAllBe(x => x.Type == NotificationType.CombineDayRequested);
    }

    [Fact]
    public async Task Mark_contacted_refuses_a_note_over_500_characters_and_an_unknown_request()
    {
        var (staff, _, family) = await StartAsync();

        var error = await staff.CallForErrorAsync(F.StaffContacted, new { requestId = family.RequestId, note = new string('x', 501) }, "StaffNoteInvalid");
        ((string?)error["errorData"]!["field"]).ShouldBe("note");
        ((string?)error["errorData"]!["maxLength"]).ShouldBe("500");
        (await factory.RequestAsync(family.RequestId))!.ContactedAt.ShouldBeNull();

        using var response = await staff.CallAsync(F.StaffContacted, new { requestId = Guid.NewGuid() });
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Confirming_everyone_books_both_tickets_with_one_email_and_an_item_per_athlete()
    {
        var (staff, staffId, family) = await StartAsync();
        var date = Today.AddDays(10);

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, date.ToString("yyyy-MM-dd"))))!;

        ((string?)answer["status"]).ShouldBe("Confirmed");
        foreach (var ticket in answer["tickets"]!)
        {
            ((string?)ticket["status"]).ShouldBe("Confirmed");
            ((string?)ticket["scheduledOn"]).ShouldBe(date.ToString("yyyy-MM-dd"));
            ((string?)ticket["startTime"]).ShouldBe("10:30");
            ((string?)ticket["timeZoneId"]).ShouldBe("America/New_York");
            ((string?)ticket["placeName"]).ShouldBe(Place);
            ((string?)ticket["placeAddress"]).ShouldBe(Address);
            ticket["startsAtUtc"]!.Type.ShouldNotBe(JTokenType.Null);
            ticket["confirmedAt"]!.Type.ShouldNotBe(JTokenType.Null);
            ticket["movedAt"]!.Type.ShouldBe(JTokenType.Null);
        }

        var stored = (await factory.RequestAsync(family.RequestId))!.Tickets;
        stored.ShouldAllBe(x => x.ConfirmedBy == staffId);

        // One outbox row for the action, ids only.
        var row = (await factory.OutboxAsync()).ShouldHaveSingleItem();
        row.Template.ShouldBe(CombineDayTicketEmails.ConfirmedTemplate);
        row.ParentUserId.ShouldBe(family.UserId);
        row.Data.ShouldNotContain("Leo");
        row.Data.ShouldNotContain(Place);

        await factory.DispatchAllAsync();
        var email = SentTo(family.Parent.Email).ShouldHaveSingleItem();
        email.Subject.ShouldBe("Your Combine Day is confirmed");
        var when = CombineDayTicketEmails.When(date, new TimeOnly(10, 30), Today);
        foreach (var (body, encode) in new (string, Func<string, string>)[] { (email.Html, WebUtility.HtmlEncode), (email.Text, x => x) })
        {
            body.ShouldContain("Leo, 14");
            body.ShouldContain("Mia, 11");
            body.ShouldContain(encode(when));
            body.ShouldContain(Place);
            body.ShouldContain("12 Fieldhouse Lane, Lakemont");
            body.ShouldContain(encode("Shuttle run · throw · kick"));
            body.ShouldContain(encode(CombineDayTicketEmails.WhatToBring));
            body.ShouldContain($"{EmailAppFactory.BaseUrl}/combine-day");
        }

        email.Html.ShouldContain("Admit one athlete");
        ShouldHaveCombineDayUnsubscribeLink(email.Text, family.UserId);

        var items = await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed);
        items.Select(x => x.AthleteId).ShouldBe([family.Leo, family.Mia], ignoreOrder: true);
        var mia = ItemData(items.Single(x => x.AthleteId == family.Mia).Data);
        ((string?)mia["ticketId"]).ShouldBe(family.MiaTicket.ToString("D"));
        ((string?)mia["scheduledOn"]).ShouldBe(date.ToString("yyyy-MM-dd"));
        ((string?)mia["startTime"]).ShouldBe("10:30");
        ((string?)mia["timeZoneId"]).ShouldBe("America/New_York");
        ((string?)mia["placeName"]).ShouldBe(Place);
        var startsAt = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(10, 30)), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        ((string?)mia["startsAtUtc"]).ShouldBe(startsAt.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
    }

    [Fact]
    public async Task Confirming_selected_tickets_leaves_the_others_requested()
    {
        var (staff, _, family) = await StartAsync();

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), ticketIds: [family.MiaTicket])))!;

        ((string?)answer["tickets"]!.Single(x => (Guid?)x["id"] == family.MiaTicket)["status"]).ShouldBe("Confirmed");
        ((string?)answer["tickets"]!.Single(x => (Guid?)x["id"] == family.LeoTicket)["status"]).ShouldBe("Requested");
        (await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed)).ShouldHaveSingleItem().AthleteId.ShouldBe(family.Mia);

        await factory.DispatchAllAsync();
        var email = SentTo(family.Parent.Email).ShouldHaveSingleItem();
        email.Text.ShouldContain("Mia, 11");
        email.Text.ShouldNotContain("Leo");
    }

    [Fact]
    public async Task A_new_date_is_a_move_the_reminder_resets_and_the_parent_gets_the_new_date_with_the_old_struck()
    {
        var (staff, _, family) = await StartAsync();
        var first = Today.AddDays(10);
        var next = Today.AddDays(17);
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, first.ToString("yyyy-MM-dd"), ticketIds: [family.MiaTicket]));
        await factory.SetReminderSentAsync(family.MiaTicket, DateTime.UtcNow);
        await factory.DispatchAllAsync();
        await factory.ResetEmailAsync();

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, next.ToString("yyyy-MM-dd"), "11:15", [family.MiaTicket])))!;

        var ticket = answer["tickets"]!.Single(x => (Guid?)x["id"] == family.MiaTicket);
        ((string?)ticket["scheduledOn"]).ShouldBe(next.ToString("yyyy-MM-dd"));
        ticket["movedAt"]!.Type.ShouldNotBe(JTokenType.Null);
        ticket["reminderSentAt"]!.Type.ShouldBe(JTokenType.Null);
        (await factory.TicketAsync(family.MiaTicket))!.ReminderSentAt.ShouldBeNull();

        var moved = (await ItemsAsync(family.UserId, NotificationType.CombineDayMoved)).ShouldHaveSingleItem();
        var data = ItemData(moved.Data);
        ((string?)data["previousScheduledOn"]).ShouldBe(first.ToString("yyyy-MM-dd"));
        ((string?)data["previousStartTime"]).ShouldBe("10:30");
        ((string?)data["scheduledOn"]).ShouldBe(next.ToString("yyyy-MM-dd"));
        ((string?)data["startTime"]).ShouldBe("11:15");
        (await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed)).Count.ShouldBe(1); // only the first booking

        await factory.DispatchAllAsync();
        var email = SentTo(family.Parent.Email).ShouldHaveSingleItem();
        email.Template.ShouldBe(CombineDayTicketEmails.MovedTemplate);
        email.Subject.ShouldBe("Your Combine Day has a new date");
        email.Text.ShouldContain("Mia’s Combine Day has moved");
        email.Text.ShouldContain("Was: " + CombineDayTicketEmails.When(first, new TimeOnly(10, 30), Today));
        email.Text.ShouldContain(CombineDayTicketEmails.When(next, new TimeOnly(11, 15), Today));
        email.Html.ShouldContain("text-decoration:line-through");
        email.Html.ShouldContain(WebUtility.HtmlEncode("Admit one athlete · new date"));
        ShouldHaveCombineDayUnsubscribeLink(email.Text, family.UserId);
    }

    [Fact]
    public async Task The_same_values_again_change_nothing_and_tell_nobody()
    {
        var (staff, _, family) = await StartAsync();
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));
        var before = (await factory.RequestAsync(family.RequestId))!;
        await factory.ResetEmailAsync();
        var itemsBefore = (await factory.NotificationsOfAsync(family.UserId)).Count;

        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));

        (await factory.OutboxAsync()).ShouldBeEmpty();
        (await factory.NotificationsOfAsync(family.UserId)).Count.ShouldBe(itemsBefore);
        var after = (await factory.RequestAsync(family.RequestId))!;
        after.UpdatedAt.ShouldBe(before.UpdatedAt);
        after.Tickets.Select(x => x.UpdatedAt).ShouldBe(before.Tickets.Select(x => x.UpdatedAt), ignoreOrder: true);
    }

    [Fact]
    public async Task A_ticket_the_parent_asked_to_move_is_moved_by_a_new_date_and_confirmed_again_by_the_same_date()
    {
        var (staff, _, family) = await StartAsync();
        var date = Today.AddDays(10);
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, date.ToString("yyyy-MM-dd")));
        await family.Parent.Client.CallForJsonAsync(CombineDayAppFactory.Ask, new { requestId = family.RequestId });
        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.RescheduleRequested);
        await factory.DispatchAllAsync();
        await factory.ResetEmailAsync();

        // Leo: a new date → moved. Mia: the same date → kept, Confirmed again, "confirmed".
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(12), ticketIds: [family.LeoTicket]));
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, date.ToString("yyyy-MM-dd"), ticketIds: [family.MiaTicket]));

        var tickets = (await factory.RequestAsync(family.RequestId))!.Tickets;
        tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Confirmed);
        tickets.Single(x => x.Id == family.MiaTicket).MovedAt.ShouldBeNull();
        (await ItemsAsync(family.UserId, NotificationType.CombineDayMoved)).ShouldHaveSingleItem().AthleteId.ShouldBe(family.Leo);
        (await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed)).Count(x => x.AthleteId == family.Mia).ShouldBe(2);

        await factory.DispatchAllAsync();
        SentTo(family.Parent.Email).Select(x => x.Template).ShouldBe(
            [CombineDayTicketEmails.MovedTemplate, CombineDayTicketEmails.ConfirmedTemplate], ignoreOrder: true);
    }

    [Fact]
    public async Task A_ticket_the_parent_asked_to_move_before_any_date_gets_its_first_confirmation()
    {
        var (staff, _, family) = await StartAsync();
        await family.Parent.Client.CallForJsonAsync(CombineDayAppFactory.Ask, new { requestId = family.RequestId, ticketIds = new[] { family.MiaTicket } });
        await factory.ResetEmailAsync();

        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), ticketIds: [family.MiaTicket]));

        (await factory.TicketAsync(family.MiaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Confirmed);
        (await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed)).ShouldHaveSingleItem();
        (await ItemsAsync(family.UserId, NotificationType.CombineDayMoved)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Confirm_refuses_a_past_date_in_the_places_zone_and_accepts_that_zones_today()
    {
        var (staff, _, family) = await StartAsync();

        // UTC-11 and UTC+14 are always on different dates: the later zone's yesterday is the earlier zone's today or before.
        var lateZone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati");
        var earlyZone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Pago_Pago");
        var earlyToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, earlyZone));
        var lateToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, lateZone));
        earlyToday.ShouldBeLessThan(lateToday);

        var error = await staff.CallForErrorAsync(
            F.StaffConfirm, Confirm(family.RequestId, earlyToday.ToString("yyyy-MM-dd"), timeZoneId: "Pacific/Kiritimati"), "CombineDayDateInvalid");
        ((string?)error["errorData"]!["field"]).ShouldBe("scheduledOn");
        ((string?)error["errorData"]!["today"]).ShouldBe(lateToday.ToString("yyyy-MM-dd"));
        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);

        await staff.CallForJsonAsync(
            F.StaffConfirm, Confirm(family.RequestId, earlyToday.ToString("yyyy-MM-dd"), "23:30", timeZoneId: "Pacific/Pago_Pago"));
        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Confirmed);
    }

    [Fact]
    public async Task Confirm_without_a_zone_uses_the_default_zone()
    {
        var (staff, _, family) = await StartAsync();

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), timeZoneId: null)))!;

        answer["tickets"]!.ShouldAllBe(x => (string?)x["timeZoneId"] == "America/New_York");
    }

    [Theory]
    [InlineData("scheduledOn", "not-a-date", "CombineDayDateInvalid")]
    [InlineData("scheduledOn", null, "CombineDayDateInvalid")]
    [InlineData("startTime", "25:00", "CombineDayStartTimeInvalid")]
    [InlineData("startTime", null, "CombineDayStartTimeInvalid")]
    [InlineData("timeZoneId", "Mars/Olympus_Mons", "TimeZoneUnknown")]
    [InlineData("placeName", " ", "CombineDayPlaceInvalid")]
    [InlineData("placeAddress", null, "CombineDayPlaceInvalid")]
    public async Task Confirm_names_the_field_it_refuses_and_changes_nothing(string field, string? value, string code)
    {
        var (staff, _, family) = await StartAsync();
        var body = JObject.FromObject(Confirm(family.RequestId, Day(10)));
        body[field] = value is null ? JValue.CreateNull() : new JValue(value);

        var error = await staff.CallForErrorAsync(F.StaffConfirm, body, code);

        ((string?)error["errorData"]!["field"]).ShouldBe(field);
        if (value is not null && value.Trim().Length > 0)
        {
            error.ToString().ShouldNotContain(value);
        }

        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);
        (await factory.OutboxAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Confirm_refuses_a_place_name_over_100_characters()
    {
        var (staff, _, family) = await StartAsync();

        var error = await staff.CallForErrorAsync(
            F.StaffConfirm, Confirm(family.RequestId, Day(10), placeName: new string('x', 101)), "CombineDayPlaceInvalid");

        ((string?)error["errorData"]!["maxLength"]).ShouldBe("100");
    }

    [Fact]
    public async Task Confirm_and_cancel_refuse_completed_or_cancelled_tickets_and_answer_404_for_unknown_ids()
    {
        var (staff, _, family) = await StartAsync();
        await factory.SetTicketAsync(family.LeoTicket, CombineDayTicketStatus.Completed, Today.AddDays(-3), new TimeOnly(10, 30), "America/New_York", Place);

        var error = await staff.CallForErrorAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), ticketIds: [family.LeoTicket]), "TicketNotOpen");
        ((string?)error["errorData"]!["ticketIds"]).ShouldBe(family.LeoTicket.ToString("D"));
        await staff.CallForErrorAsync(F.StaffCancel, new { requestId = family.RequestId, ticketIds = new[] { family.LeoTicket }, reason = "Other" }, "TicketNotOpen");

        // Everyone = the open ones: Mia only; Leo's completed ticket is left alone.
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));
        (await factory.TicketAsync(family.LeoTicket))!.Status.ShouldBe(CombineDayTicketStatus.Completed);
        (await factory.TicketAsync(family.MiaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Confirmed);

        using (var unknownRequest = await staff.CallAsync(F.StaffConfirm, Confirm(Guid.NewGuid(), Day(10))))
        {
            unknownRequest.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        var other = await FamilyAsync();
        using var foreignTicket = await staff.CallAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), ticketIds: [other.MiaTicket]));
        foreignTicket.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await factory.TicketAsync(other.MiaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Requested);
    }

    [Theory]
    [InlineData("NotInArea", "We can’t run Combine Day in your area yet. We’ll write when we can.")]
    [InlineData("CouldNotReach", "We tried to reach you to agree a date and couldn’t. Request again any time.")]
    [InlineData("Other", "We had to cancel this one. Request again any time; sorry for the trouble.")]
    public async Task Staff_cancel_with_each_reason_tells_the_parent_kindly(string reason, string line)
    {
        var (staff, staffId, family) = await StartAsync();
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10), ticketIds: [family.LeoTicket]));
        await factory.ResetEmailAsync();

        var answer = (JObject)(await staff.CallForJsonAsync(F.StaffCancel, new { requestId = family.RequestId, reason }))!;

        ((string?)answer["status"]).ShouldBe("Cancelled");
        answer["tickets"]!.ShouldAllBe(x => (string?)x["status"] == "Cancelled" && (string?)x["cancelReason"] == reason);
        var stored = (await factory.RequestAsync(family.RequestId))!.Tickets;
        stored.ShouldAllBe(x => x.CancelledBy == staffId && x.ParentReason == null);

        var items = await ItemsAsync(family.UserId, NotificationType.CombineDayCancelled);
        items.Select(x => x.AthleteId).ShouldBe([family.Leo, family.Mia], ignoreOrder: true);
        items.Select(x => x.DedupKey).ShouldBe(
            [CombineDayTicketEmails.CancelledItemKey(family.LeoTicket), CombineDayTicketEmails.CancelledItemKey(family.MiaTicket)], ignoreOrder: true);
        ((string?)ItemData(items[0].Data)["reason"]).ShouldBe(reason);

        await factory.DispatchAllAsync();
        var email = SentTo(family.Parent.Email).ShouldHaveSingleItem();
        email.Subject.ShouldBe("Your Combine Day was cancelled");
        email.Text.ShouldContain("Leo and Mia’s Combine Day request is cancelled.");
        email.Text.ShouldContain(line);
        email.Html.ShouldContain(System.Net.WebUtility.HtmlEncode(line));
        email.Text.ShouldContain($"Request again: {EmailAppFactory.BaseUrl}/combine-day");
        ShouldHaveCombineDayUnsubscribeLink(email.Text, family.UserId);

        // The parent sees the staff reason.
        var mine = (await family.Parent.Client.CallForJsonAsync(CombineDayAppFactory.List))!["requests"]!.Single();
        mine["tickets"]!.ShouldAllBe(x => (string?)x["cancelReason"] == reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ParentCancelled")]
    [InlineData("AthleteDeleted")]
    [InlineData("notinarea")]
    [InlineData("1")]
    public async Task Staff_cancel_needs_one_of_the_three_staff_reasons(string? reason)
    {
        var (staff, _, family) = await StartAsync();

        var error = await staff.CallForErrorAsync(F.StaffCancel, new { requestId = family.RequestId, reason }, "CancelReasonInvalid");

        ((string?)error["errorData"]!["field"]).ShouldBe("reason");
        ((string?)error["errorData"]!["reasons"]).ShouldBe("NotInArea,CouldNotReach,Other");
        (await factory.RequestAsync(family.RequestId))!.Tickets.ShouldAllBe(x => x.Status == CombineDayTicketStatus.Requested);
    }

    [Fact]
    public async Task Cancelling_one_athlete_keeps_the_other_open()
    {
        var (staff, _, family) = await StartAsync();

        await staff.CallForJsonAsync(F.StaffCancel, new { requestId = family.RequestId, ticketIds = new[] { family.MiaTicket }, reason = "Other" });

        (await factory.TicketAsync(family.MiaTicket))!.Status.ShouldBe(CombineDayTicketStatus.Cancelled);
        (await factory.TicketAsync(family.LeoTicket))!.Status.ShouldBe(CombineDayTicketStatus.Requested);
        await factory.DispatchAllAsync();
        var email = SentTo(family.Parent.Email).ShouldHaveSingleItem();
        email.Text.ShouldContain("Mia’s Combine Day request is cancelled.");
        email.Text.ShouldNotContain("Leo");
    }

    [Fact]
    public async Task With_the_parents_Combine_Day_email_off_staff_actions_write_items_but_send_no_email()
    {
        var (staff, _, family) = await StartAsync();
        await family.Parent.Client.CallForJsonAsync("notifications/updateNotificationPreferences", new { combineDay = new { email = false } });

        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(11)));
        await staff.CallForJsonAsync(F.StaffCancel, new { requestId = family.RequestId, reason = "Other" });

        (await factory.OutboxAsync()).ShouldBeEmpty();
        (await ItemsAsync(family.UserId, NotificationType.CombineDayConfirmed)).Count.ShouldBe(2);
        (await ItemsAsync(family.UserId, NotificationType.CombineDayMoved)).Count.ShouldBe(2);
        (await ItemsAsync(family.UserId, NotificationType.CombineDayCancelled)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task No_staff_email_subject_or_log_line_carries_a_name_phone_or_zip()
    {
        var (staff, _, family) = await StartAsync();
        var before = factory.Logs.Lines.Count;

        // Each email goes out before the next action (an email whose tickets changed meanwhile is skipped: TicketChanged).
        await staff.CallForJsonAsync(F.StaffContacted, new { requestId = family.RequestId, note = "Spoke to Dana." });
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(10)));
        await factory.DispatchAllAsync();
        await staff.CallForJsonAsync(F.StaffConfirm, Confirm(family.RequestId, Day(11)));
        await factory.DispatchAllAsync();
        await staff.CallForJsonAsync(F.StaffCancel, new { requestId = family.RequestId, reason = "NotInArea" });
        await factory.DispatchAllAsync();

        var sent = SentTo(family.Parent.Email);
        sent.Select(x => x.Subject).ShouldBe(
            ["Your Combine Day is confirmed", "Your Combine Day has a new date", "Your Combine Day was cancelled"], ignoreOrder: true);
        foreach (var message in sent)
        {
            message.Subject.ShouldNotContain("Leo");
            message.Subject.ShouldNotContain("Mia");
        }

        var lines = factory.Logs.Lines.Skip(before).ToList();
        lines.ShouldContain(x => x.Contains("Combine Day staff ") && x.Contains(family.RequestId.ToString()));
        foreach (var secret in new[] { "Leo", "Mia", "Dana", "5550100", "12345", family.Parent.Email, Place })
        {
            lines.ShouldNotContain(x => x.Contains(secret), secret);
        }
    }

    [GeneratedRegex(@"/unsubscribe#t=([A-Za-z0-9_\-]+)")]
    private static partial Regex UnsubscribeToken();

    /// <summary>An item's data as stored: strings only (dates are not parsed).</summary>
    private static JObject ItemData(string json)
        => Newtonsoft.Json.JsonConvert.DeserializeObject<JObject>(json, new Newtonsoft.Json.JsonSerializerSettings { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })!;
}
