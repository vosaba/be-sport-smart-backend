using System.Net;
using System.Text.RegularExpressions;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Core.Bl.Data;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;
using F = Bss.Tests.Infrastructure.CombineDayStaffAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C7, coach results: StaffSaveCombineDayResults (Admin). Values stored as the athlete's Coach rows through B2's
/// writer; partial saves tell nobody; the save that completes the facility measures completes the ticket and tells the
/// parent once (in-app and email); later saves are quiet corrections; every refusal stores nothing. Then how the values
/// reach the parent: latest values (source Coach), the evaluation (parity with the stateless command), the parent's and
/// the staff's request views, and the shared link.
/// </summary>
[Collection(CombineDayStaffCollection.Name)]
public partial class CombineDayResultsTests(CombineDayStaffAppFactory factory)
{
    private const string Place = "Northside Sports Lab";
    private const string Zone = "America/New_York";

    private static DateOnly VisitDay => Today.AddDays(-2);

    private sealed record Booked(HttpClient Staff, Guid StaffId, TestParent Parent, Guid UserId, Guid Mia, Guid Leo, Guid RequestId, Guid MiaTicket, Guid LeoTicket);

    /// <summary>Mia (11) and Leo (14) on one request; Mia's ticket booked two days ago (its start has passed).</summary>
    private async Task<Booked> BookAsync()
    {
        await factory.ClearCombineDayAsync();
        var (staff, staffId) = await factory.NewStaffAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia", "Female", 11);
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var request = await CombineDayAppFactory.CreateAsync(parent.Client, mia, leo);
        var miaTicket = CombineDayAppFactory.TicketOf(request, mia);
        await factory.SetTicketAsync(miaTicket, CombineDayTicketStatus.Confirmed, VisitDay, new TimeOnly(10, 30), Zone, Place, "12 Fieldhouse Lane");
        await factory.DispatchAllAsync();
        await factory.ResetEmailAsync();
        await factory.ExecuteSqlAsync("""DELETE FROM "Notifications";""");
        return new Booked(staff, staffId, parent, userId, mia, leo, (Guid)request["id"]!, miaTicket, CombineDayAppFactory.TicketOf(request, leo));
    }

    private static object Result(string measure, string value) => new { measure, value };

    private static object Dnt(string measure) => new { measure, notation = "DidntTest" };

    private static object Save(Guid ticketId, string? measuredOn, params object[] results) => new { ticketId, measuredOn, results };

    private static async Task<JObject> SaveAsync(HttpClient staff, Guid ticketId, params object[] results)
        => (JObject)(await staff.CallForJsonAsync(F.StaffResults, Save(ticketId, null, results)))!;

    private static JToken TicketIn(JObject request, Guid ticketId) => request["tickets"]!.Single(x => (Guid?)x["id"] == ticketId);

    private async Task<List<AthleteMeasureValue>> RowsAsync(Guid athleteId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().AthleteMeasureValues
            .AsNoTracking().Where(x => x.AthleteId == athleteId).ToListAsync();
    }

    private async Task<List<Notification>> ResultItemsAsync(Guid userId)
        => (await factory.NotificationsOfAsync(userId)).Where(x => x.Type == NotificationType.CombineDayResultsIn).ToList();

    private async Task<JToken> ParentTicketAsync(Booked b)
        => (await b.Parent.Client.CallForJsonAsync(CombineDayAppFactory.List))!["requests"]!.Single()["tickets"]!
            .Single(x => (Guid?)x["id"] == b.MiaTicket);

    [Fact]
    public async Task A_partial_save_stores_coach_values_keeps_the_ticket_confirmed_and_tells_nobody()
    {
        var b = await BookAsync();

        var answer = await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"));

        var ticket = TicketIn(answer, b.MiaTicket);
        ((string?)ticket["status"]).ShouldBe("Confirmed");
        ticket["resultsEnteredAt"]!.Type.ShouldBe(JTokenType.Null);
        var results = ticket["results"]!;
        ((string?)results["measuredOn"]).ShouldBe(Day(VisitDay));
        ((int)results["entered"]!).ShouldBe(1);
        ((int)results["needed"]!).ShouldBe(3);
        var value = results["values"]!.ShouldHaveSingleItem();
        ((string?)value["measure"]).ShouldBe(C.ShuttleRun);
        ((string?)value["value"]).ShouldBe("11.8");
        value["notation"]!.Type.ShouldBe(JTokenType.Null);

        // Leo's ticket (not booked) carries empty results in the staff view.
        var leo = TicketIn(answer, b.LeoTicket)["results"]!;
        ((int)leo["entered"]!).ShouldBe(0);
        leo["measuredOn"]!.Type.ShouldBe(JTokenType.Null);

        var row = (await RowsAsync(b.Mia)).ShouldHaveSingleItem();
        row.Source.ShouldBe(ValueSource.Coach);
        row.MeasuredOn.ShouldBe(VisitDay);
        (await factory.TicketAsync(b.MiaTicket))!.ResultsMeasuredOn.ShouldBe(VisitDay);

        (await ResultItemsAsync(b.UserId)).ShouldBeEmpty();
        (await factory.OutboxAsync()).ShouldBeEmpty();

        // The parent still sees "results pending": no results on a Confirmed ticket.
        var parentTicket = await ParentTicketAsync(b);
        ((string?)parentTicket["status"]).ShouldBe("Confirmed");
        parentTicket["results"]!.Type.ShouldBe(JTokenType.Null);

        // Awaiting results lists it with "1 of 3".
        var awaiting = (JObject)(await b.Staff.CallForJsonAsync(F.StaffList, new { filter = "AwaitingResults" }))!;
        ((Guid)awaiting["ticketRows"]!.ShouldHaveSingleItem()["ticketId"]!).ShouldBe(b.MiaTicket);
        ((int)TicketIn((JObject)awaiting["requests"]!.Single(), b.MiaTicket)["results"]!["entered"]!).ShouldBe(1);
    }

    [Fact]
    public async Task The_save_that_completes_the_three_completes_the_ticket_and_tells_the_parent_once()
    {
        var b = await BookAsync();
        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"));

        var answer = await SaveAsync(b.Staff, b.MiaTicket, Result(C.Throw, "14.2"), Dnt(C.Kick));

        var ticket = TicketIn(answer, b.MiaTicket);
        ((string?)ticket["status"]).ShouldBe("Completed");
        ticket["resultsEnteredAt"]!.Type.ShouldNotBe(JTokenType.Null);
        ((int)ticket["results"]!["entered"]!).ShouldBe(3);
        ((string?)answer["status"]).ShouldBe("Requested"); // Leo's ticket is still requested
        var stored = (await factory.TicketAsync(b.MiaTicket))!;
        stored.Status.ShouldBe(CombineDayTicketStatus.Completed);
        stored.ResultsEnteredBy.ShouldBe(b.StaffId);

        // DNT is stored as a notation.
        var kick = (await RowsAsync(b.Mia)).Single(x => x.MeasureName == C.Kick);
        kick.Value.ShouldBeNull();
        kick.Notation.ShouldBe(Notations.DidntTest);
        kick.Source.ShouldBe(ValueSource.Coach);

        // One in-app item, keyed by the ticket, ids and the day only.
        var item = (await ResultItemsAsync(b.UserId)).ShouldHaveSingleItem();
        item.AthleteId.ShouldBe(b.Mia);
        item.DedupKey.ShouldBe($"combine-day-results:{b.MiaTicket:D}");
        var data = JObject.Parse(item.Data);
        ((string?)data["ticketId"]).ShouldBe(b.MiaTicket.ToString("D"));
        ((string?)data["requestId"]).ShouldBe(b.RequestId.ToString("D"));
        data["measuredOn"]!.ToString().ShouldStartWith(Day(VisitDay));
        item.Data.ShouldNotContain("Mia");

        // One email: ids only in the outbox; the fixed subject; the values; the card button; the unsubscribe link.
        var row = (await factory.OutboxAsync()).ShouldHaveSingleItem();
        row.Template.ShouldBe(CombineDayResultsEmail.TemplateName);
        row.DedupKey.ShouldBe($"combine-day-results:{b.MiaTicket:D}");
        row.Data.ShouldNotContain("Mia");
        row.Data.ShouldNotContain("11.8");

        await factory.DispatchAllAsync();
        var email = factory.Transport.Sent.Where(x => x.To == b.Parent.Email).ShouldHaveSingleItem();
        email.Subject.ShouldBe("Combine Day results are in");
        email.Subject.ShouldNotContain("Mia");
        foreach (var body in new[] { email.Text, WebUtility.HtmlDecode(email.Html) })
        {
            body.ShouldContain("Mia’s results are in");
            body.ShouldContain($"Measured by a coach on {CombineDayTicketEmails.Day(VisitDay, Today)}.");
            body.ShouldContain("11.8 sec");
            body.ShouldContain("14.2 m/s");
            body.ShouldContain("didn’t test");
            body.ShouldContain("her standings are re-ranked");
            body.ShouldContain($"{EmailAppFactory.BaseUrl}/scorecard?a={b.Mia:D}");
        }

        var token = UnsubscribeToken().Match(email.Text).Groups[1].Value;
        token.ShouldNotBeEmpty();
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IUnsubscribeLinks>().TryReadToken(token, out var who, out var category).ShouldBeTrue();
            who.ShouldBe(b.UserId);
            category.ShouldBe(Bss.Infrastructure.Email.Abstractions.EmailCategory.CombineDay);
        }

        // The parent sees "Mia's results are in" with the three results.
        var parentTicket = await ParentTicketAsync(b);
        ((string?)parentTicket["status"]).ShouldBe("Completed");
        ((string?)parentTicket["results"]!["measuredOn"]).ShouldBe(Day(VisitDay));
        parentTicket["results"]!["values"]!.Select(x => (string?)x["measure"]).ShouldBe([C.ShuttleRun, C.Throw, C.Kick]);
        ((string?)parentTicket["results"]!["values"]![2]!["notation"]).ShouldBe("DidntTest");

        // Awaiting results drops it.
        ((JObject)(await b.Staff.CallForJsonAsync(F.StaffList, new { filter = "AwaitingResults" }))!)["ticketRows"]!.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_later_correction_replaces_the_values_without_a_new_notification()
    {
        var b = await BookAsync();
        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"), Result(C.Throw, "14.2"), Dnt(C.Kick));
        await factory.DispatchAllAsync();
        var enteredAt = (await factory.TicketAsync(b.MiaTicket))!.ResultsEnteredAt;

        var answer = await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "12.1"), Result(C.Kick, "9.5"));

        ((string?)TicketIn(answer, b.MiaTicket)["status"]).ShouldBe("Completed");
        (await factory.TicketAsync(b.MiaTicket))!.ResultsEnteredAt.ShouldBe(enteredAt);

        // Re-entry on the same day leaves one row per measure.
        var rows = await RowsAsync(b.Mia);
        rows.Count.ShouldBe(3);
        rows.Single(x => x.MeasureName == C.ShuttleRun).Value.ShouldBe("12.1");
        rows.Single(x => x.MeasureName == C.Kick).Value.ShouldBe("9.5");
        rows.Single(x => x.MeasureName == C.Kick).Notation.ShouldBeNull();

        (await ResultItemsAsync(b.UserId)).ShouldHaveSingleItem();
        (await factory.OutboxAsync()).ShouldHaveSingleItem();
        await factory.DispatchAllAsync();
        factory.Transport.Sent.Where(x => x.To == b.Parent.Email).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Each_wrong_result_is_refused_with_its_index_and_nothing_is_stored()
    {
        var b = await BookAsync();

        async Task<JToken> Refused(string reason, params object[] results)
        {
            var error = await b.Staff.CallForErrorAsync(F.StaffResults, Save(b.MiaTicket, null, results), "CombineDayResultsInvalid");
            var data = error["errorData"]!;
            ((string?)data["field"]).ShouldBe("results");
            ((string?)data["reason"]).ShouldBe(reason);
            return data;
        }

        var outOfRange = await Refused("Value", Result(C.Throw, "14.2"), Result(C.ShuttleRun, "-1"));
        ((string?)outOfRange["index"]).ShouldBe("1");
        ((string?)outOfRange["measure"]).ShouldBe(C.ShuttleRun);
        ((string?)outOfRange["min"]).ShouldBe("0");
        ((string?)outOfRange["max"]).ShouldBe("");
        await Refused("Value", Result(C.ShuttleRun, "fast"));

        var height = await Refused("NotFacility", Result(C.Height, "150"));
        ((string?)height["measure"]).ShouldBe(C.Height);
        ((string?)height["measures"]).ShouldBe("shuttle_run,throw,kick");
        await Refused("NotFacility", Result(C.Age, "12"));

        await Refused("Notation", new { measure = C.Kick, notation = "NotSure" });
        await Refused("ValueAndNotation", new { measure = C.Kick, value = "9", notation = "DidntTest" });
        await Refused("Missing", new { measure = C.Kick, value = " " });
        var duplicate = await Refused("Duplicate", Result(C.Kick, "9"), Dnt(C.Kick));
        ((string?)duplicate["index"]).ShouldBe("1");
        var none = await Refused("Count");
        ((string?)none["min"]).ShouldBe("1");
        ((string?)none["max"]).ShouldBe("3");
        await Refused("Count", Result(C.ShuttleRun, "11"), Result(C.Throw, "11"), Result(C.Kick, "11"), Result(C.Throw, "12"));

        (await RowsAsync(b.Mia)).ShouldBeEmpty();
        (await factory.TicketAsync(b.MiaTicket))!.ResultsMeasuredOn.ShouldBeNull();

        // The error messages are logged; the values are not.
        factory.Logs.Lines.ShouldNotContain(x => x.Contains("'fast'"));
    }

    [Fact]
    public async Task The_day_measured_is_on_or_after_the_visit_not_in_the_future_and_then_fixed()
    {
        var b = await BookAsync();

        async Task<JToken> Refused(string? measuredOn, string reason)
        {
            var error = await b.Staff.CallForErrorAsync(F.StaffResults, Save(b.MiaTicket, measuredOn, Result(C.ShuttleRun, "11.8")), "CombineDayMeasuredOnInvalid");
            ((string?)error["errorData"]!["field"]).ShouldBe("measuredOn");
            ((string?)error["errorData"]!["reason"]).ShouldBe(reason);
            return error["errorData"]!;
        }

        await Refused("13/03/2026", "Format");
        ((string?)(await Refused(Day(VisitDay.AddDays(-1)), "BeforeVisit"))["earliest"]).ShouldBe(Day(VisitDay));
        var future = await Refused(Day(Today.AddDays(3)), "Future");
        DateOnly.Parse((string)future["latest"]!).ShouldBeInRange(Today.AddDays(-1), Today);

        // The day after the visit is fine; then that day is the ticket's.
        var dayAfter = VisitDay.AddDays(1);
        var answer = (JObject)(await b.Staff.CallForJsonAsync(F.StaffResults, Save(b.MiaTicket, Day(dayAfter), Result(C.ShuttleRun, "11.8"))))!;
        ((string?)TicketIn(answer, b.MiaTicket)["results"]!["measuredOn"]).ShouldBe(Day(dayAfter));
        ((string?)(await Refused(Day(VisitDay), "Locked"))["measuredOn"]).ShouldBe(Day(dayAfter));

        // Without a day, a later save uses the ticket's day.
        await SaveAsync(b.Staff, b.MiaTicket, Result(C.Throw, "14.2"));
        (await RowsAsync(b.Mia)).ShouldAllBe(x => x.MeasuredOn == dayAfter);
    }

    [Fact]
    public async Task Another_ticket_of_the_athlete_cannot_take_results_on_the_same_day()
    {
        var b = await BookAsync();
        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"), Result(C.Throw, "14.2"), Dnt(C.Kick));

        // Mia's next request, booked on the same day (as if staff entered the visit twice).
        var next = await CombineDayAppFactory.CreateAsync(b.Parent.Client, b.Mia);
        var nextTicket = CombineDayAppFactory.TicketOf(next, b.Mia);
        await factory.SetTicketAsync(nextTicket, CombineDayTicketStatus.Confirmed, VisitDay, new TimeOnly(11, 0), Zone, Place, "12 Fieldhouse Lane");

        var error = await b.Staff.CallForErrorAsync(F.StaffResults, Save(nextTicket, null, Result(C.ShuttleRun, "10")), "CombineDayMeasuredOnInvalid");
        ((string?)error["errorData"]!["reason"]).ShouldBe("OtherTicket");
        ((string?)error["errorData"]!["measuredOn"]).ShouldBe(Day(VisitDay));
    }

    [Fact]
    public async Task Only_a_booked_or_completed_ticket_with_its_athlete_takes_results()
    {
        var b = await BookAsync();

        var requested = await b.Staff.CallForErrorAsync(F.StaffResults, Save(b.LeoTicket, Day(VisitDay), Result(C.ShuttleRun, "11")), "TicketNotBooked");
        ((string?)requested["errorData"]!["ticketId"]).ShouldBe(b.LeoTicket.ToString("D"));
        ((string?)requested["errorData"]!["status"]).ShouldBe("Requested");

        await b.Staff.CallForJsonAsync(F.StaffCancel, new { requestId = b.RequestId, ticketIds = new[] { b.LeoTicket }, reason = "Other" });
        var cancelled = await b.Staff.CallForErrorAsync(F.StaffResults, Save(b.LeoTicket, Day(VisitDay), Result(C.ShuttleRun, "11")), "TicketNotBooked");
        ((string?)cancelled["errorData"]!["status"]).ShouldBe("Cancelled");

        using (var response = await b.Staff.CallAsync(F.StaffResults, Save(Guid.NewGuid(), null, Result(C.ShuttleRun, "11"))))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        await factory.ExecuteSqlAsync($"""UPDATE "CombineDayTickets" SET "AthleteId" = NULL WHERE "Id" = '{b.MiaTicket}'""");
        var removed = await b.Staff.CallForErrorAsync(F.StaffResults, Save(b.MiaTicket, null, Result(C.ShuttleRun, "11")), "CombineDayAthleteRemoved");
        ((string?)removed["errorData"]!["ticketId"]).ShouldBe(b.MiaTicket.ToString("D"));
        (await RowsAsync(b.Mia)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_parent_cannot_save_results_or_facility_values_and_another_parent_cannot_read_them()
    {
        var b = await BookAsync();

        using (var response = await b.Parent.Client.CallAsync(F.StaffResults, Save(b.MiaTicket, null, Result(C.ShuttleRun, "11"))))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        await b.Parent.Client.CallForErrorAsync("athletes/saveAthleteValues",
            new { athleteId = b.Mia, values = new[] { Value(C.ShuttleRun, "11") } }, "FacilityMeasure");

        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"));
        var (other, _) = await factory.NewParentAsync();
        using var read = await other.Client.CallAsync("athletes/getAthleteValues", new { athleteId = b.Mia });
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await read.Content.ReadAsStringAsync()).ShouldNotContain("11.8");
    }

    [Fact]
    public async Task Coach_values_reach_latest_values_the_evaluation_and_the_shared_link_as_Coach()
    {
        var b = await BookAsync();
        await b.Parent.Client.SaveValuesAsync(b.Mia, Value(C.LongJump, "160", VisitDay));
        var before = (JObject)(await b.Parent.Client.CallForJsonAsync("athletes/evaluateAthlete", new { athleteId = b.Mia }))!;
        AthleteEvaluation beforeService;
        using (var scope = factory.Services.CreateScope())
        {
            var athlete = await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.SingleAsync(x => x.Id == b.Mia);
            beforeService = await scope.ServiceProvider.GetRequiredService<IAthleteEvaluationService>().EvaluateAsync(athlete, CancellationToken.None);
        }

        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"), Result(C.Throw, "14.2"), Dnt(C.Kick));

        // Latest values: source Coach, the day measured, the notation.
        var values = (JObject)(await b.Parent.Client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = b.Mia }))!;
        foreach (var measure in new[] { C.ShuttleRun, C.Throw, C.Kick })
        {
            ((string?)values.Latest(measure)!["source"]).ShouldBe("Coach");
            ((string?)values.Latest(measure)!["measuredOn"]).ShouldBe(Day(VisitDay));
        }

        ((string?)values.Latest(C.Kick)!["notation"]).ShouldBe("DidntTest");
        ((string?)values.Latest(C.LongJump)!["source"]).ShouldBe("Home");

        // Re-rank: a sport that reads a facility measure changes; sharpness rises by the two values (DNT doesn't count).
        AthleteEvaluation afterService;
        using (var scope = factory.Services.CreateScope())
        {
            var sprint = await scope.ServiceProvider.GetRequiredService<ICoreDbContext>().Computations.SingleAsync(x => x.Name == C.Sprint);
            sprint.RequiredMeasures.ShouldContain(C.ShuttleRun);
            var athlete = await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.SingleAsync(x => x.Id == b.Mia);
            afterService = await scope.ServiceProvider.GetRequiredService<IAthleteEvaluationService>().EvaluateAsync(athlete, CancellationToken.None);
        }

        double.IsNaN(Convert.ToDouble(beforeService.Sports.Single(x => x.Name == C.Sprint).Result)).ShouldBeTrue();
        Convert.ToDouble(afterService.Sports.Single(x => x.Name == C.Sprint).Result).ShouldBe(11.8 * 10 - 16, 1e-9);
        afterService.Sharpness.ShouldBeGreaterThan(beforeService.Sharpness);

        var after = (JObject)(await b.Parent.Client.CallForJsonAsync("athletes/evaluateAthlete", new { athleteId = b.Mia }))!;
        JToken.DeepEquals(after["sports"], before["sports"]).ShouldBeFalse();
        ((int)after["sharpness"]!).ShouldBe(afterService.Sharpness);

        // Parity: the same as the stateless evaluation with the same values plus age and gender.
        var age = AgeRule.Format(AgeRule.HalfYearAge(DateTime.UtcNow.Year - 11, 1, Today));
        var measureValues = new Dictionary<string, string>
        {
            [C.Age] = age, [C.Gender] = "Female", [C.LongJump] = "160", [C.ShuttleRun] = "11.8", [C.Throw] = "14.2",
        };
        var stateless = (await b.Parent.Client.CallForJsonAsync("core/evaluateComputations", new { type = "Sport", measureValues }))!;
        after["sports"]!.ToString().ShouldBe(stateless.ToString());

        // The shared link shows them as coach values.
        var created = (JObject)(await b.Parent.Client.CallForJsonAsync("athletes/createAthleteShareLink", new { athleteId = b.Mia }))!;
        var shared = (JObject)(await factory.CreateHttpsClient().CallForJsonAsync("athletes/getSharedAthlete", new { code = (string)created["code"]! }))!;
        var sharedValues = shared["values"]!.ToDictionary(x => (string)x["measure"]!);
        ((string?)sharedValues[C.ShuttleRun]["source"]).ShouldBe("Coach");
        ((string?)sharedValues[C.ShuttleRun]["value"]).ShouldBe("11.8");
        ((string?)sharedValues[C.Kick]["notation"]).ShouldBe("DidntTest");
        ((int)shared["sharpness"]!).ShouldBe(afterService.Sharpness);
    }

    [Fact]
    public async Task The_log_line_has_ids_and_counts_only()
    {
        var b = await BookAsync();
        var before = factory.Logs.Lines.Count;

        await SaveAsync(b.Staff, b.MiaTicket, Result(C.ShuttleRun, "11.8"), Result(C.Throw, "14.2"), Dnt(C.Kick));

        var lines = factory.Logs.Lines.Skip(before).ToList();
        lines.ShouldContain(x => x.Contains(b.MiaTicket.ToString()) && x.Contains("3 of 3") && x.Contains("completed"));
        foreach (var secret in new[] { "Mia", "11.8", "14.2", b.Parent.Email })
        {
            lines.ShouldNotContain(x => x.Contains(secret), secret);
        }
    }

    [Fact]
    public async Task Swagger_lists_the_results_command_and_its_types()
    {
        using var response = await factory.CreateHttpsClient().GetAsync("/swagger/v1/swagger.json");
        var json = JObject.Parse(await response.Content.ReadAsStringAsync());

        ((JObject)json["paths"]!).Properties().Select(x => x.Name).ShouldContain($"/api/v1/{F.StaffResults}");
        var schemas = ((JObject)json["components"]!["schemas"]!).Properties().Select(x => x.Name).ToList();
        foreach (var schema in new[] { "StaffSaveCombineDayResultsRequest", "StaffCombineDayResultRequest", "CombineDayTicketResultsDto", "CombineDayResultValueDto" })
        {
            schemas.ShouldContain(schema);
        }
    }

    [GeneratedRegex(@"/unsubscribe#t=([A-Za-z0-9_\-]+)")]
    private static partial Regex UnsubscribeToken();
}
