using System.Net;
using Bss.Athletes.Abstractions;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using F = Bss.Tests.Infrastructure.CombineDayAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C5 with G4-C2: the "combineDayRequests" section of "download my data", and account deletion removing the
/// requests and tickets (no deletion guard; staff told once per open request, without names).
/// </summary>
[Collection(CombineDayCollection.Name)]
public class CombineDayAccountDataTests(CombineDayAppFactory factory)
{
    private async Task DispatchAllAsync()
    {
        while (await factory.DispatchAsync() > 0)
        {
        }
    }

    [Fact]
    public async Task Export_has_the_parents_requests_and_tickets_without_the_staff_note_or_staff_ids()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var (other, otherId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var theirs = await factory.AddAthleteAsync(otherId, "Ava");
        var request = await F.CreateAsync(parent.Client, mia);
        var otherRequest = await F.CreateAsync(other.Client, theirs);
        const string note = "StaffNoteMarker-call-after-5";
        await factory.ExecuteSqlAsync($"""
            UPDATE "CombineDayRequests" SET "StaffNote" = '{note}' WHERE "Id" = '{(Guid)request["id"]!}';
            UPDATE "CombineDayTickets" SET "ConfirmedBy" = '{otherId}' WHERE "RequestId" = '{(Guid)request["id"]!}';
            """);

        var file = (JObject)(await parent.Client.CallForJsonAsync("identity/exportMyData"))!;
        var section = (JArray)file["sections"]!["combineDayRequests"]!;
        var text = file.ToString();

        var exported = (JObject)section.ShouldHaveSingleItem();
        ((Guid)exported["id"]!).ShouldBe((Guid)request["id"]!);
        ((string?)exported["zip"]).ShouldBe("12345");
        ((string?)exported["phone"]).ShouldBe("+15550100");
        ((string?)exported["status"]).ShouldBe("Requested");
        var ticket = (JObject)exported["tickets"]!.ShouldHaveSingleItem();
        ((Guid?)ticket["athleteId"]).ShouldBe(mia);
        ((string?)ticket["status"]).ShouldBe("Requested");
        text.ShouldNotContain(note);
        text.ShouldNotContain("staffNote", Case.Insensitive);
        text.ShouldNotContain("confirmedBy", Case.Insensitive);
        text.ShouldNotContain(otherId.ToString("D"));
        text.ShouldNotContain((string)otherRequest["id"]!);
    }

    [Fact]
    public async Task Account_deletion_removes_requests_and_tickets_with_no_guard_and_tells_staff_once_per_open_request()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var open = await F.CreateAsync(parent.Client, leo, mia);
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var closed = await F.CreateAsync(parent.Client, ava);
        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)closed["id"]! });
        await DispatchAllAsync();
        factory.Transport.Clear();

        using (var response = await parent.Client.CallAsync("identity/deleteAccount", new { password = parent.Password }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        (await factory.RequestsOfAsync(userId)).ShouldBeEmpty();
        (await factory.TicketAsync(F.TicketOf(open, mia))).ShouldBeNull();

        var outbox = await factory.OutboxAsync();
        var row = outbox.Single(x => x.DedupKey == $"staff-combine-day-changed:account-closed:{(Guid)open["id"]!:D}");
        row.ToStaff.ShouldBeTrue();
        row.Data.ShouldNotContain("Leo");
        row.Data.ShouldNotContain("Mia");
        row.Data.ShouldNotContain(userId.ToString("D"));
        outbox.ShouldNotContain(x => x.DedupKey == $"staff-combine-day-changed:account-closed:{(Guid)closed["id"]!:D}");

        // Sent after the rows are gone: the ZIP and the date come from the row itself.
        await DispatchAllAsync();
        var staff = factory.Transport.Sent.ShouldHaveSingleItem();
        staff.To.ShouldBe(EmailAppFactory.StaffAddress);
        staff.Template.ShouldBe(StaffCombineDayChangedEmail.TemplateName);
        staff.Subject.ShouldBe("Combine Day request changed · ZIP 12345");
        staff.Text.ShouldContain("A family closed their account; their request (ZIP 12345, ");
        staff.Text.ShouldNotContain(parent.Email);
        staff.Text.ShouldNotContain("Leo");
        staff.Text.ShouldNotContain("Mia");

        // A second run (a retried deletion) finds nothing and stages nothing.
        using (var scope = factory.Services.CreateScope())
        {
            var contributor = scope.ServiceProvider.GetServices<IAccountDataContributor>().Single(x => x.Section == "combineDayRequests");
            contributor.Order.ShouldBe(0);
            await contributor.DeleteAsync(userId, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>().SaveChangesAsync(CancellationToken.None);
            ((System.Collections.IEnumerable)(await contributor.ExportAsync(userId, CancellationToken.None))!).Cast<object>().ShouldBeEmpty();
        }

        (await factory.OutboxAsync()).Count.ShouldBe(outbox.Count);
    }

    [Fact]
    public async Task A_staff_new_request_email_still_queued_when_the_account_goes_says_the_request_was_removed()
    {
        await factory.ResetEmailAsync();
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        await F.CreateAsync(parent.Client, mia);

        using (var response = await parent.Client.CallAsync("identity/deleteAccount", new { password = parent.Password }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        await DispatchAllAsync();
        var newRequest = factory.Transport.Sent.Single(x => x.Template == StaffCombineDayNewEmail.TemplateName);
        newRequest.Subject.ShouldBe("New Combine Day request · ZIP — · 1 athlete");
        newRequest.Text.ShouldContain("This request was removed before this email went out");
        newRequest.Text.ShouldNotContain(parent.Email);
        factory.Transport.Sent.ShouldNotContain(x => x.To == parent.Email);
    }
}
