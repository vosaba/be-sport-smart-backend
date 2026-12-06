using System.Net;
using Bss.CombineDay.Models;
using Bss.CombineDay.Services;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayStaffAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C6, StaffGetCombineDayRequests and StaffGetCombineDayRequest: each filter, its order and its count, the parent's
/// email, the athlete (null once deleted), the page size cap, Upcoming as ticket rows by date and time, AwaitingResults
/// once the start time has passed and gone once results are in. Each test empties the Combine Day tables first.
/// </summary>
[Collection(CombineDayStaffCollection.Name)]
public class CombineDayStaffListTests(CombineDayStaffAppFactory factory)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<(TestParent Parent, Guid UserId, Guid AthleteId, Guid RequestId, Guid TicketId)> RequestAsync(string name, string gender = "Female", int age = 11)
    {
        var (parent, userId) = await factory.NewParentAsync();
        var athlete = await factory.AddAthleteAsync(userId, name, gender, age);
        var request = await CombineDayAppFactory.CreateAsync(parent.Client, athlete);
        return (parent, userId, athlete, (Guid)request["id"]!, CombineDayAppFactory.TicketOf(request, athlete));
    }

    private static async Task<JObject> ListAsync(HttpClient staff, string? filter = null, int? skip = null, int? take = null)
        => (JObject)(await staff.CallForJsonAsync(F.StaffList, new { filter, skip, take }))!;

    private static List<Guid> RequestIds(JObject list) => list["requests"]!.Select(x => (Guid)x["id"]!).ToList();

    private static List<Guid> RowTickets(JObject list) => list["ticketRows"]!.Select(x => (Guid)x["ticketId"]!).ToList();

    [Fact]
    public async Task Open_lists_requests_waiting_for_staff_oldest_first_with_the_parent_and_the_athletes()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var first = await RequestAsync("Hana", "Female", 9);
        var second = await RequestAsync("Tobi", "Male", 12);
        var booked = await RequestAsync("Leo", "Male", 14);
        await factory.SetTicketAsync(booked.TicketId, CombineDayTicketStatus.Confirmed, Today.AddDays(5), new TimeOnly(10, 30), "America/New_York", "Northside Sports Lab");
        var asked = await RequestAsync("Elsa", "Female", 13);
        await factory.SetTicketAsync(asked.TicketId, CombineDayTicketStatus.RescheduleRequested, Today.AddDays(5), new TimeOnly(9, 0), "America/New_York", "Northside Sports Lab");
        await staff.CallForJsonAsync(F.StaffContacted, new { requestId = second.RequestId, note = "Prefers mornings." });

        var list = await ListAsync(staff);

        ((string?)list["filter"]).ShouldBe("Open");
        ((string?)list["defaultTimeZoneId"]).ShouldBe("America/New_York");
        RequestIds(list).ShouldBe([first.RequestId, second.RequestId, asked.RequestId]);
        ((int)list["total"]!).ShouldBe(3);
        list["ticketRows"]!.ShouldBeEmpty();

        var hana = list["requests"]![0]!;
        ((string?)hana["parentEmail"]).ShouldBe(first.Parent.Email);
        ((string?)hana["phone"]).ShouldBe("+15550100");
        ((string?)hana["zip"]).ShouldBe("12345");
        hana["preferredDays"]!.Select(x => (string)x!).ShouldBe(["Sat", "Sun"]);
        hana["contactedAt"]!.Type.ShouldBe(JTokenType.Null);
        var athlete = hana["tickets"]!.Single()["athlete"]!;
        ((Guid)athlete["id"]!).ShouldBe(first.AthleteId);
        ((string?)athlete["name"]).ShouldBe("Hana");
        ((int)athlete["age"]!).ShouldBe(9);
        ((string?)athlete["gender"]).ShouldBe("Female");
        ((string?)athlete["colour"]).ShouldBe("red");

        var tobi = list["requests"]![1]!;
        tobi["contactedAt"]!.Type.ShouldNotBe(JTokenType.Null);
        ((string?)tobi["staffNote"]).ShouldBe("Prefers mornings.");
        ((string?)tobi["status"]).ShouldBe("InTouch");

        var elsa = list["requests"]![2]!["tickets"]!.Single();
        ((string?)elsa["status"]).ShouldBe("RescheduleRequested");
        ((string?)elsa["scheduledOn"]).ShouldBe(Today.AddDays(5).ToString("yyyy-MM-dd")); // "asked to move · was …"
    }

    [Fact]
    public async Task Upcoming_lists_confirmed_tickets_as_rows_by_date_then_start_time()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var family = await CombineDayAppFactory.CreateAsync(parent.Client, leo, mia);
        var familyId = (Guid)family["id"]!;
        var other = await RequestAsync("Ada", "Female", 10);
        var open = await RequestAsync("Hana");

        // Mia on day 6 at 10:30, Ada on day 5 at 11:15, Leo on day 5 at 09:30.
        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = familyId, ticketIds = new[] { CombineDayAppFactory.TicketOf(family, mia) }, scheduledOn = Today.AddDays(6).ToString("yyyy-MM-dd"),
            startTime = "10:30", placeName = "Northside Sports Lab", placeAddress = "12 Fieldhouse Lane, Lakemont",
        });
        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = other.RequestId, scheduledOn = Today.AddDays(5).ToString("yyyy-MM-dd"), startTime = "11:15",
            placeName = "Lakemont Fieldhouse", placeAddress = "1 Lake Road",
        });
        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = familyId, ticketIds = new[] { CombineDayAppFactory.TicketOf(family, leo) }, scheduledOn = Today.AddDays(5).ToString("yyyy-MM-dd"),
            startTime = "09:30", placeName = "Northside Sports Lab", placeAddress = "12 Fieldhouse Lane, Lakemont",
        });

        var list = await ListAsync(staff, "Upcoming");

        RowTickets(list).ShouldBe([CombineDayAppFactory.TicketOf(family, leo), other.TicketId, CombineDayAppFactory.TicketOf(family, mia)]);
        list["ticketRows"]!.Select(x => (Guid)x["requestId"]!).ShouldBe([familyId, other.RequestId, familyId]);
        RequestIds(list).ShouldBe([familyId, other.RequestId]);
        ((int)list["total"]!).ShouldBe(3);

        var counts = list["counts"]!;
        ((int)counts["open"]!).ShouldBe(1);
        ((int)counts["upcoming"]!).ShouldBe(3);
        ((int)counts["awaitingResults"]!).ShouldBe(0);
        ((int)counts["completed"]!).ShouldBe(0);
        ((int)counts["cancelled"]!).ShouldBe(0);
        ((int)counts["all"]!).ShouldBe(3);

        // A fully booked request is not in Open; the open one is.
        RequestIds(await ListAsync(staff, "open")).ShouldBe([open.RequestId]);
    }

    [Fact]
    public async Task AwaitingResults_lists_a_ticket_once_its_start_time_has_passed_and_drops_it_when_results_are_in()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var mia = await RequestAsync("Mia");
        var date = Today.AddDays(3);
        await staff.CallForJsonAsync(F.StaffConfirm, new
        {
            requestId = mia.RequestId, scheduledOn = date.ToString("yyyy-MM-dd"), startTime = "10:30", timeZoneId = "America/Los_Angeles",
            placeName = "Northside Sports Lab", placeAddress = "12 Fieldhouse Lane, Lakemont",
        });
        var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 30)), TimeSpan.Zero)
            - TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles").GetUtcOffset(date.ToDateTime(new TimeOnly(10, 30)));

        using (factory.Clock.Set(start.AddMinutes(-1)))
        {
            (await AwaitingAsync()).ShouldBeEmpty();
        }

        using (factory.Clock.Set(start))
        {
            var rows = await AwaitingAsync();
            rows.ShouldBe([mia.TicketId]);
        }

        await factory.SetTicketAsync(mia.TicketId, CombineDayTicketStatus.Completed, date, new TimeOnly(10, 30), "America/Los_Angeles", "Northside Sports Lab");
        using (factory.Clock.Set(start.AddDays(1)))
        {
            (await AwaitingAsync()).ShouldBeEmpty();
        }

        async Task<List<Guid>> AwaitingAsync()
        {
            // The clock moved: read through the app's services (a signed-in cookie would carry the old clock).
            using var scope = factory.Services.CreateScope();
            var queries = scope.ServiceProvider.GetRequiredService<CombineDayStaffQueries>();
            var list = await queries.ListAsync(CombineDayStaffFilter.AwaitingResults, null, null, CancellationToken.None);
            list.Counts.AwaitingResults.ShouldBe(list.TicketRows.Count);
            if (list.TicketRows.Count > 0)
            {
                list.Requests.ShouldHaveSingleItem().Tickets.ShouldHaveSingleItem().HasStarted.ShouldBeTrue();
            }

            return list.TicketRows.Select(x => x.TicketId).ToList();
        }
    }

    [Fact]
    public async Task Completed_cancelled_and_all_list_requests_newest_first_and_a_deleted_athlete_reads_as_null()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var done = await RequestAsync("Petra");
        await factory.SetTicketAsync(done.TicketId, CombineDayTicketStatus.Completed, Today.AddDays(-10), new TimeOnly(10, 0), "America/New_York", "Northside Sports Lab");
        var parentCancelled = await RequestAsync("Hana");
        await parentCancelled.Parent.Client.CallForJsonAsync(CombineDayAppFactory.Cancel, new { requestId = parentCancelled.RequestId, reason = "DateDoesntWork" });
        var removed = await RequestAsync("Ivo");
        using (var response = await removed.Parent.Client.CallAsync("athletes/deleteAthlete", new { athleteId = removed.AthleteId, cancelOpenCombineDay = true }))
        {
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        }

        var open = await RequestAsync("Ada");

        RequestIds(await ListAsync(staff, "Completed")).ShouldBe([done.RequestId]);

        var cancelled = await ListAsync(staff, "Cancelled");
        RequestIds(cancelled).ShouldBe([removed.RequestId, parentCancelled.RequestId]);
        var gone = cancelled["requests"]![0]!["tickets"]!.Single();
        gone["athlete"]!.Type.ShouldBe(JTokenType.Null);
        ((string?)gone["cancelReason"]).ShouldBe("AthleteDeleted");
        var hana = cancelled["requests"]![1]!["tickets"]!.Single();
        ((string?)hana["cancelReason"]).ShouldBe("ParentCancelled");
        ((string?)hana["parentReason"]).ShouldBe("DateDoesntWork");

        var all = await ListAsync(staff, "All");
        RequestIds(all).ShouldBe([open.RequestId, removed.RequestId, parentCancelled.RequestId, done.RequestId]);
        var counts = all["counts"]!;
        ((int)counts["open"]!).ShouldBe(1);
        ((int)counts["completed"]!).ShouldBe(1);
        ((int)counts["cancelled"]!).ShouldBe(2);
        ((int)counts["all"]!).ShouldBe(4);
    }

    [Fact]
    public async Task Pages_are_capped_at_100_and_skip_moves_through_them()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var a = await RequestAsync("Ada");
        var b = await RequestAsync("Ben");
        var c = await RequestAsync("Cleo");

        var capped = await ListAsync(staff, "All", take: 500);
        ((int)capped["take"]!).ShouldBe(100);
        RequestIds(capped).Count.ShouldBe(3);

        var page = await ListAsync(staff, "Open", skip: 1, take: 1);
        ((int)page["skip"]!).ShouldBe(1);
        ((int)page["take"]!).ShouldBe(1);
        ((int)page["total"]!).ShouldBe(3);
        RequestIds(page).ShouldBe([b.RequestId]);

        ((int)(await ListAsync(staff))["take"]!).ShouldBe(50);
        RequestIds(await ListAsync(staff, "Open", skip: -5, take: 0)).ShouldBe([a.RequestId]);
        c.RequestId.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task An_unknown_filter_answers_CombineDayFilterInvalid()
    {
        var (staff, _) = await factory.NewStaffAsync();

        var error = await staff.CallForErrorAsync(F.StaffList, new { filter = "Booked" }, "CombineDayFilterInvalid");

        ((string?)error["errorData"]!["field"]).ShouldBe("filter");
        ((string?)error["errorData"]!["filters"]).ShouldBe("Open,Upcoming,AwaitingResults,Completed,Cancelled,All");
    }

    [Fact]
    public async Task One_request_by_id_for_any_family_and_404_for_an_unknown_id()
    {
        await factory.ClearCombineDayAsync();
        var (staff, _) = await factory.NewStaffAsync();
        var mia = await RequestAsync("Mia");

        var one = (JObject)(await staff.CallForJsonAsync(F.StaffGet, new { requestId = mia.RequestId }))!;
        ((Guid)one["id"]!).ShouldBe(mia.RequestId);
        ((string?)one["parentEmail"]).ShouldBe(mia.Parent.Email);
        ((string?)one["tickets"]!.Single()["athlete"]!["name"]).ShouldBe("Mia");

        using var response = await staff.CallAsync(F.StaffGet, new { requestId = Guid.NewGuid() });
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
