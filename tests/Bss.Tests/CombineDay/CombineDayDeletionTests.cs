using System.Net;
using Bss.Athletes.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C5 with B2: DeleteAthlete's Combine Day guard (CombineDayOpen, or cancel and tell staff, in the one SaveChanges)
/// and GetAthletes' openCombineDayRequestOn.
/// </summary>
[Collection(CombineDayCollection.Name)]
public class CombineDayDeletionTests(CombineDayAppFactory factory)
{
    private const string DeleteAthlete = "athletes/deleteAthlete";

    private async Task DispatchAllAsync()
    {
        while (await factory.DispatchAsync() > 0)
        {
        }
    }

    private async Task<bool> AthleteExistsAsync(Guid athleteId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.AnyAsync(x => x.Id == athleteId);
    }

    [Fact]
    public async Task Deleting_an_athlete_with_an_open_ticket_answers_CombineDayOpen_with_the_request_date()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, mia);

        var error = await parent.Client.CallForErrorAsync(DeleteAthlete, new { athleteId = mia }, "CombineDayOpen");

        ((string?)error["errorData"]!["requestedOn"]).ShouldBe((string?)request["requestedOn"]);
        (await AthleteExistsAsync(mia)).ShouldBeTrue();
        (await factory.TicketAsync(F.TicketOf(request, mia)))!.Status.ShouldBe(CombineDayTicketStatus.Requested);
    }

    [Fact]
    public async Task With_cancelOpenCombineDay_the_athlete_goes_the_ticket_stays_cancelled_without_her_and_staff_are_told()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, leo, mia);
        var miaTicket = F.TicketOf(request, mia);
        await DispatchAllAsync();

        using (var response = await parent.Client.CallAsync(DeleteAthlete, new { athleteId = mia, cancelOpenCombineDay = true }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        (await AthleteExistsAsync(mia)).ShouldBeFalse();
        var ticket = (await factory.TicketAsync(miaTicket))!;
        ticket.Status.ShouldBe(CombineDayTicketStatus.Cancelled);
        ticket.CancelReason.ShouldBe(CombineDayCancelReason.AthleteDeleted);
        ticket.AthleteId.ShouldBeNull();
        ticket.CancelledBy.ShouldBe(userId);
        (await factory.TicketAsync(F.TicketOf(request, leo)))!.Status.ShouldBe(CombineDayTicketStatus.Requested);

        var row = (await factory.OutboxAsync()).Single(x => x.DedupKey == $"staff-combine-day-changed:athlete-removed:{miaTicket:D}");
        row.Data.ShouldNotContain("Mia");

        await DispatchAllAsync();
        var staff = factory.Transport.Sent.Single(x => x.Template == StaffCombineDayChangedEmail.TemplateName);
        staff.To.ShouldBe(EmailAppFactory.StaffAddress);
        staff.Subject.ShouldBe("Combine Day request changed · ZIP 12345");
        staff.Text.ShouldContain("An athlete was removed from the request");
        foreach (var body in new[] { staff.Html, staff.Text, staff.Subject })
        {
            body.ShouldNotContain("Mia");
        }

        // Her parent sees the request with the ticket cancelled and no athlete.
        var list = (JObject)(await parent.Client.CallForJsonAsync(F.List))!;
        var dto = list["requests"]![0]!["tickets"]!.Single(x => (Guid)x["id"]! == miaTicket);
        dto["athleteId"]!.Type.ShouldBe(JTokenType.Null);
        ((string?)dto["cancelReason"]).ShouldBe("AthleteDeleted");
    }

    [Fact]
    public async Task When_the_one_save_fails_nothing_changes_no_athlete_gone_no_ticket_cancelled_no_email_queued()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, mia);
        var requestId = (Guid)request["id"]!;
        var outboxBefore = (await factory.OutboxAsync()).Count;

        factory.FailingSave.DuplicateKey = $"staff-combine-day-new:{requestId:D}";
        try
        {
            using var response = await parent.Client.CallAsync(DeleteAthlete, new { athleteId = mia, cancelOpenCombineDay = true });
            response.StatusCode.ShouldNotBe(HttpStatusCode.NoContent);
        }
        finally
        {
            factory.FailingSave.DuplicateKey = null;
        }

        (await AthleteExistsAsync(mia)).ShouldBeTrue();
        var ticket = (await factory.TicketAsync(F.TicketOf(request, mia)))!;
        ticket.Status.ShouldBe(CombineDayTicketStatus.Requested);
        ticket.AthleteId.ShouldBe(mia);
        (await factory.OutboxAsync()).Count.ShouldBe(outboxBefore);
    }

    [Fact]
    public async Task Completed_or_cancelled_tickets_never_stop_a_delete_and_the_history_stays()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var done = await F.CreateAsync(parent.Client, mia, leo);
        await factory.SetTicketAsync(F.TicketOf(done, mia), CombineDayTicketStatus.Completed, new DateOnly(2026, 3, 13), new TimeOnly(10, 30), "America/New_York");
        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)done["id"]! });

        foreach (var athleteId in new[] { mia, leo })
        {
            using var response = await parent.Client.CallAsync(DeleteAthlete, new { athleteId });
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        var stored = (await factory.RequestAsync((Guid)done["id"]!))!;
        stored.Tickets.Select(x => x.Status).ShouldBe([CombineDayTicketStatus.Completed, CombineDayTicketStatus.Cancelled], ignoreOrder: true);
        stored.Tickets.ShouldAllBe(x => x.AthleteId == null);
        (await factory.TicketAsync(F.TicketOf(done, leo)))!.CancelReason.ShouldBe(CombineDayCancelReason.ParentCancelled);
    }

    [Fact]
    public async Task GetAthletes_shows_the_open_request_date_and_null_once_it_is_closed()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, mia);

        async Task<Dictionary<Guid, string?>> OpenOnAsync()
        {
            var answer = (JObject)(await parent.Client.CallForJsonAsync("athletes/getAthletes"))!;
            return answer["athletes"]!.ToDictionary(
                x => (Guid)x["athlete"]!["id"]!,
                x => (string?)x["latest"]!["openCombineDayRequestOn"]);
        }

        var open = await OpenOnAsync();
        open[mia].ShouldBe((string?)request["requestedOn"]);
        open[leo].ShouldBeNull();

        await factory.SetTicketAsync(F.TicketOf(request, mia), CombineDayTicketStatus.Confirmed, new DateOnly(2030, 3, 13), new TimeOnly(10, 30), "America/New_York");
        (await OpenOnAsync())[mia].ShouldBe((string?)request["requestedOn"]);

        await factory.SetTicketAsync(F.TicketOf(request, mia), CombineDayTicketStatus.Completed, new DateOnly(2030, 3, 13), new TimeOnly(10, 30), "America/New_York");
        (await OpenOnAsync())[mia].ShouldBeNull();
    }
}
