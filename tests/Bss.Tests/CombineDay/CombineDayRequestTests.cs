using System.Net;
using Bss.Athletes.Data;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using F = Bss.Tests.Infrastructure.CombineDayAppFactory;

namespace Bss.Tests.CombineDay;

/// <summary>
/// G5-C5: CreateCombineDayRequest and GetCombineDayRequests: one request for several athletes, input checks that never
/// echo a value, ownership (404), one open ticket per athlete, the 24-hour limit, roles.
/// </summary>
[Collection(CombineDayCollection.Name)]
public class CombineDayRequestTests(CombineDayAppFactory factory)
{
    [Fact]
    public async Task Create_for_Leo_and_Mia_makes_one_request_with_two_tickets()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");

        var answer = (JObject)(await parent.Client.CallForJsonAsync(F.Create, new
        {
            athleteIds = new[] { leo, mia },
            zip = "  ab1 2cd ",
            preferredDays = new[] { "sun", "Sat", "Sun" },
            phone = " +1 (555) 010-0 ",
        }))!;

        answer.Properties().Select(x => x.Name).ShouldBe(
            ["id", "createdAt", "requestedOn", "status", "zip", "preferredDays", "phone", "contacted", "tickets"], ignoreOrder: true);
        ((string?)answer["status"]).ShouldBe("Requested");
        ((string?)answer["zip"]).ShouldBe("AB1 2CD");
        answer["preferredDays"]!.Select(x => (string)x!).ShouldBe(["Sat", "Sun"]);
        ((string?)answer["phone"]).ShouldBe("+15550100");
        ((bool)answer["contacted"]!).ShouldBeFalse();
        ((string?)answer["requestedOn"]).ShouldBe(Day());

        var tickets = answer["tickets"]!.ToList();
        tickets.Select(x => (Guid)x["athleteId"]!).ShouldBe([leo, mia], ignoreOrder: true);
        foreach (var ticket in tickets)
        {
            ((string?)ticket["status"]).ShouldBe("Requested");
            ticket["scheduledOn"]!.Type.ShouldBe(JTokenType.Null);
            ticket["startsAtUtc"]!.Type.ShouldBe(JTokenType.Null);
            ticket["cancelReason"]!.Type.ShouldBe(JTokenType.Null);
        }

        var stored = (await factory.RequestsOfAsync(userId)).ShouldHaveSingleItem();
        stored.Id.ShouldBe((Guid)answer["id"]!);
        stored.Tickets.Count.ShouldBe(2);
        stored.Phone.ShouldBe("+15550100");
    }

    public static TheoryData<string, object, string> InvalidInputs()
    {
        return new TheoryData<string, object, string>
        {
            { "zip too short", new { zip = "12" }, "ZipInvalid" },
            { "zip with a sign", new { zip = "12#45" }, "ZipInvalid" },
            { "zip too long", new { zip = "12345678901" }, "ZipInvalid" },
            { "no zip", new { zip = (string?)null }, "ZipInvalid" },
            { "no days", new { preferredDays = Array.Empty<string>() }, "PreferredDaysInvalid" },
            { "unknown day", new { preferredDays = new[] { "Sat", "Funday" } }, "PreferredDaysInvalid" },
            { "phone too short", new { phone = "555 01" }, "PhoneInvalid" },
            { "phone with letters", new { phone = "+1 555 CALL ME" }, "PhoneInvalid" },
            { "phone with 6 digits", new { phone = "(55) 50-10 --" }, "PhoneInvalid" },
            { "phone too long", new { phone = "+1 555 0100 0100 0100 0" }, "PhoneInvalid" },
            { "no athletes", new { athleteIds = Array.Empty<Guid>() }, "CombineDayAthletesInvalid" },
            { "eleven athletes", new { athleteIds = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray() }, "CombineDayAthletesInvalid" },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public async Task Invalid_input_answers_400_naming_the_field_and_stores_nothing(string _, object change, string code)
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var body = JObject.FromObject(F.NewRequest([mia]));
        body.Merge(JObject.FromObject(change), new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace, MergeNullValueHandling = MergeNullValueHandling.Merge });

        var error = await parent.Client.CallForErrorAsync(F.Create, body, code);

        ((string?)error["errorData"]!["field"]).ShouldNotBeNullOrEmpty();
        (await factory.RequestsOfAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_parents_athlete_or_an_unknown_id_answers_404_and_stores_nothing()
    {
        var (a, aId) = await factory.NewParentAsync();
        var (_, bId) = await factory.NewParentAsync();
        var mine = await factory.AddAthleteAsync(aId, "Mia");
        var theirs = await factory.AddAthleteAsync(bId, "Leo");

        foreach (var ids in new[] { new[] { mine, theirs }, new[] { Guid.NewGuid() } })
        {
            using var response = await a.Client.CallAsync(F.Create, F.NewRequest(ids));
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, await response.Content.ReadAsStringAsync());
        }

        (await factory.RequestsOfAsync(aId)).ShouldBeEmpty();
        (await factory.RequestsOfAsync(bId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_second_open_request_for_Mia_answers_CombineDayAlreadyRequested_with_her_id_and_date()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        await F.CreateAsync(parent.Client, mia);

        var error = await parent.Client.CallForErrorAsync(F.Create, F.NewRequest([leo, mia]), "CombineDayAlreadyRequested");

        ((string?)error["errorData"]!["athleteIds"]).ShouldBe(mia.ToString("D"));
        ((string?)error["errorData"]!["requestedOn"]).ShouldBe(Day());
        error.ToString().ShouldNotContain("Mia");
        (await factory.RequestsOfAsync(userId)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_open_ticket_for_an_athlete()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, mia);

        var error = await Should.ThrowAsync<Npgsql.PostgresException>(() => factory.ExecuteSqlAsync($"""
            INSERT INTO "CombineDayTickets" ("Id", "RequestId", "AthleteId", "Status", "CreatedAt", "UpdatedAt")
            VALUES ('{Guid.NewGuid()}', '{(Guid)request["id"]!}', '{mia}', 'Confirmed', now(), now())
            """));

        error.SqlState.ShouldBe("23505");
        error.ConstraintName.ShouldBe("IX_CombineDayTickets_AthleteId_Open");
    }

    [Fact]
    public async Task After_Mias_ticket_is_cancelled_a_new_request_for_her_works()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var first = await F.CreateAsync(parent.Client, mia);
        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)first["id"]! });

        var second = await F.CreateAsync(parent.Client, mia);

        ((Guid)second["id"]!).ShouldNotBe((Guid)first["id"]!);
        (await factory.RequestsOfAsync(userId)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_sixth_request_in_24_hours_answers_CombineDayRequestLimit_and_a_day_later_it_works()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        for (var i = 0; i < 5; i++)
        {
            var request = await F.CreateAsync(parent.Client, mia);
            await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)request["id"]! });
        }

        var error = await parent.Client.CallForErrorAsync(F.Create, F.NewRequest([mia]), "CombineDayRequestLimit");
        ((string?)error["errorData"]!["max"]).ShouldBe("5");
        (await factory.RequestsOfAsync(userId)).Count.ShouldBe(5);

        using (factory.Clock.Set(DateTimeOffset.UtcNow.AddHours(24).AddMinutes(1)))
        {
            await F.CreateAsync(parent.Client, mia);
        }

        (await factory.RequestsOfAsync(userId)).Count.ShouldBe(6);
    }

    [Fact]
    public async Task A_bad_phone_or_zip_never_reaches_the_answer_or_the_log()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        const string phone = "+1 555 0199 x77";
        const string zip = "QZ#9813";

        using (var response = await parent.Client.CallAsync(F.Create, F.NewRequest([mia], phone: phone)))
        {
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
            text.ShouldContain("PhoneInvalid");
            text.ShouldNotContain("0199 x77");
            text.ShouldNotContain("5550199");
        }

        using (var response = await parent.Client.CallAsync(F.Create, F.NewRequest([mia], zip: zip)))
        {
            var text = await response.Content.ReadAsStringAsync();
            text.ShouldContain("ZipInvalid");
            text.ShouldNotContain("QZ#");
        }

        factory.Logs.Lines.ShouldContain(x => x.Contains("PhoneInvalid") || x.Contains("phone number"));
        factory.Logs.Lines.ShouldNotContain(x => x.Contains("0199 x77") || x.Contains("5550199") || x.Contains("QZ#9813"));
    }

    [Fact]
    public async Task Get_lists_only_the_parents_own_requests_newest_first_and_never_the_staff_note()
    {
        var (a, aId) = await factory.NewParentAsync();
        var (b, bId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(aId, "Mia");
        var leo = await factory.AddAthleteAsync(aId, "Leo", "Male", 14);
        var theirs = await factory.AddAthleteAsync(bId, "Ava");
        var older = await F.CreateAsync(a.Client, mia);
        var newer = await F.CreateAsync(a.Client, leo);
        var other = await F.CreateAsync(b.Client, theirs);
        const string note = "StaffNoteMarker-Prefers-mornings";
        await factory.ExecuteSqlAsync($"""UPDATE "CombineDayRequests" SET "StaffNote" = '{note}', "ContactedAt" = now() WHERE "Id" = '{(Guid)older["id"]!}'""");

        var list = (JObject)(await a.Client.CallForJsonAsync(F.List))!;
        var text = list.ToString();

        list["requests"]!.Select(x => (Guid)x["id"]!).ShouldBe([(Guid)newer["id"]!, (Guid)older["id"]!]);
        ((string?)list["requests"]![1]!["status"]).ShouldBe("InTouch");
        ((bool)list["requests"]![1]!["contacted"]!).ShouldBeTrue();
        text.ShouldNotContain(note);
        text.ShouldNotContain("staffNote", Case.Insensitive);
        text.ShouldNotContain((string)other["id"]!);
        text.ShouldNotContain("Mia");
    }

    [Fact]
    public async Task Get_keeps_12_months_and_any_older_request_with_an_open_ticket()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var oldClosed = await F.CreateAsync(parent.Client, mia);
        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)oldClosed["id"]! });
        var oldOpen = await F.CreateAsync(parent.Client, leo);
        await factory.ExecuteSqlAsync($"""
            UPDATE "CombineDayRequests" SET "CreatedAt" = now() - interval '13 months'
            WHERE "Id" IN ('{(Guid)oldClosed["id"]!}', '{(Guid)oldOpen["id"]!}')
            """);

        var list = (JObject)(await parent.Client.CallForJsonAsync(F.List))!;

        list["requests"]!.Select(x => (Guid)x["id"]!).ShouldBe([(Guid)oldOpen["id"]!]);
    }

    [Fact]
    public async Task The_request_status_follows_the_tickets()
    {
        var (parent, userId) = await factory.NewParentAsync();
        var leo = await factory.AddAthleteAsync(userId, "Leo", "Male", 14);
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        var request = await F.CreateAsync(parent.Client, leo, mia);
        var requestId = (Guid)request["id"]!;
        var leoTicket = F.TicketOf(request, leo);
        var miaTicket = F.TicketOf(request, mia);

        async Task<string> StatusAsync() => (string)(await parent.Client.CallForJsonAsync(F.List))!["requests"]![0]!["status"]!;

        await factory.SetTicketAsync(miaTicket, CombineDayTicketStatus.Confirmed, new DateOnly(2030, 3, 13), new TimeOnly(10, 30), "America/New_York", "Northside Sports Lab");
        (await StatusAsync()).ShouldBe("Confirmed");

        await factory.SetTicketAsync(miaTicket, CombineDayTicketStatus.Completed, new DateOnly(2030, 3, 13), new TimeOnly(10, 30), "America/New_York");
        (await StatusAsync()).ShouldBe("Requested");

        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId, ticketIds = new[] { leoTicket } });
        (await StatusAsync()).ShouldBe("Completed");

        var only = await F.CreateAsync(parent.Client, leo);
        await parent.Client.CallForJsonAsync(F.Cancel, new { requestId = (Guid)only["id"]! });
        (await StatusAsync()).ShouldBe("Cancelled");
    }

    [Theory]
    [InlineData(F.Create)]
    [InlineData(F.List)]
    [InlineData(F.Ask)]
    [InlineData(F.Cancel)]
    public async Task Signed_out_calls_answer_401(string route)
    {
        using var response = await factory.CreateHttpsClient().CallAsync(route, new { requestId = Guid.NewGuid() });
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(F.Create)]
    [InlineData(F.List)]
    [InlineData(F.Ask)]
    [InlineData(F.Cancel)]
    public async Task Admin_only_staff_accounts_get_403(string route)
    {
        var admin = await factory.CreateHttpsClient().SignInAsNewAdminAsync(factory);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(admin.Email))!;
            (await users.RemoveFromRoleAsync(user, "User")).Succeeded.ShouldBeTrue();
        }

        await admin.Client.SignInAsync(admin.Email, admin.Password);
        using var response = await admin.Client.CallAsync(route, new { requestId = Guid.NewGuid() });
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void The_Combine_Day_context_is_the_one_scoped_core_context()
    {
        using var scope = factory.Services.CreateScope();
        var combineDay = scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>();
        combineDay.ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<IAthletesDbContext>());
        combineDay.ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<Bss.Notifications.Data.INotificationsDbContext>());
    }

    [Fact]
    public async Task Swagger_lists_the_four_commands_for_the_frontends_generated_types()
    {
        using var response = await factory.CreateHttpsClient().GetAsync("/swagger/v1/swagger.json");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);

        var json = JObject.Parse(text);
        var paths = ((JObject)json["paths"]!).Properties().Select(x => x.Name).ToList();
        foreach (var command in new[] { "createCombineDayRequest", "getCombineDayRequests", "askCombineDayReschedule", "cancelCombineDayTickets" })
        {
            paths.ShouldContain($"/api/v1/combineDay/{command}");
        }

        var schemas = ((JObject)json["components"]!["schemas"]!).Properties().Select(x => x.Name).ToList();
        foreach (var schema in new[] { "CombineDayRequestDto", "CombineDayTicketDto", "GetCombineDayRequestsResponse", "CreateCombineDayRequestRequest", "AskCombineDayRescheduleRequest", "CancelCombineDayTicketsRequest" })
        {
            schemas.ShouldContain(schema);
        }
    }
}
