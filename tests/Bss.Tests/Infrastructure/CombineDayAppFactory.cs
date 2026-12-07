using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app for G5-C5 (Combine Day, parent side): <see cref="AthletesTestCatalogue"/>, the parents' stored notification
/// settings, captured email with allow-list <c>*.test</c> and the staff address <see cref="EmailAppFactory.StaffAddress"/>,
/// every log line captured (Information and up). A test deletion guard (<see cref="FailingSave"/>) can make
/// DeleteAthlete's one SaveChanges fail.
/// </summary>
public class CombineDayAppFactory : EmailAppFactory
{
    public CombineDayAppFactory()
        : this("combine_day")
    {
    }

    protected CombineDayAppFactory(string databaseName)
        : base(databaseName)
    {
    }

    public const string Create = "combineDay/createCombineDayRequest";
    public const string List = "combineDay/getCombineDayRequests";
    public const string Ask = "combineDay/askCombineDayReschedule";
    public const string Cancel = "combineDay/cancelCombineDayTickets";

    protected override bool UseCapturedTransport => true;

    protected override bool UseTestPreferences => false;

    protected override IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>
    {
        ["Logging:LogLevel:Default"] = "Information",
        ["Logging:LogLevel:Bss"] = "Debug",
        ["Logging:LogLevel:Microsoft"] = "Information",
    };

    /// <summary>When armed, a deletion guard after Combine Day's stages a duplicate outbox key, so the save fails.</summary>
    public FailingSaveSwitch FailingSave { get; } = new();

    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(FailingSave);
            services.AddScoped<IAthleteDeletionGuard, FailingSaveGuard>();
        });
    }

    /// <summary>A new signed-in parent (role User) and its user id.</summary>
    public async Task<(TestParent Parent, Guid UserId)> NewParentAsync()
    {
        var parent = await CreateHttpsClient().SignInAsNewParentAsync();
        var userId = (Guid)(await parent.Client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;
        return (parent, userId);
    }

    /// <summary>An athlete of the parent, written straight to the database (made-up profile; 11, girl by default).</summary>
    public async Task<Guid> AddAthleteAsync(Guid parentUserId, string name, string gender = "Female", int age = 11)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        var athlete = new Athlete(
            parentUserId,
            new AthleteProfile(name, DateTime.UtcNow.Year - age, 1, gender, "red", []), // born in January: exactly `age` years
            "test",
            DateTime.UtcNow);
        db.Push(athlete);
        await db.SaveChangesAsync();
        return athlete.Id;
    }

    public static object NewRequest(Guid[] athleteIds, string zip = "12345", string[]? days = null, string phone = "+1 555 0100")
        => new { athleteIds, zip, preferredDays = days ?? ["Sat", "Sun"], phone };

    /// <summary>Creates a request through the API and returns the answer.</summary>
    public static async Task<JObject> CreateAsync(HttpClient client, params Guid[] athleteIds)
        => (JObject)(await client.CallForJsonAsync(Create, NewRequest(athleteIds)))!;

    public static Guid TicketOf(JObject request, Guid athleteId)
        => (Guid)request["tickets"]!.Single(x => (Guid?)x["athleteId"] == athleteId)["id"]!;

    public async Task<CombineDayRequest?> RequestAsync(Guid requestId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>().CombineDayRequests
            .AsNoTracking().Include(x => x.Tickets).SingleOrDefaultAsync(x => x.Id == requestId);
    }

    public async Task<List<CombineDayRequest>> RequestsOfAsync(Guid parentUserId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>().CombineDayRequests
            .AsNoTracking().Include(x => x.Tickets).Where(x => x.ParentUserId == parentUserId).ToListAsync();
    }

    public async Task<CombineDayTicket?> TicketAsync(Guid ticketId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>().CombineDayTickets
            .AsNoTracking().SingleOrDefaultAsync(x => x.Id == ticketId);
    }

    /// <summary>Puts a ticket in a state only staff can make (G5-C6, C7), straight in the database.</summary>
    public Task SetTicketAsync(
        Guid ticketId,
        CombineDayTicketStatus status,
        DateOnly? scheduledOn = null,
        TimeOnly? startTime = null,
        string? timeZoneId = null,
        string? placeName = null,
        string? placeAddress = null)
        => ExecuteSqlAsync($"""
            UPDATE "CombineDayTickets" SET "Status" = '{status}',
              "ScheduledOn" = {Sql(scheduledOn?.ToString("yyyy-MM-dd"))}, "StartTime" = {Sql(startTime?.ToString("HH:mm"))},
              "TimeZoneId" = {Sql(timeZoneId)}, "PlaceName" = {Sql(placeName)}, "PlaceAddress" = {Sql(placeAddress)}
            WHERE "Id" = '{ticketId}'
            """);

    private static string Sql(string? value) => value is null ? "NULL" : $"'{value.Replace("'", "''")}'";

    public async Task<List<EmailOutboxItem>> OutboxAsync()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems
            .AsNoTracking().OrderBy(x => x.CreatedAt).ToListAsync();
    }

    public async Task<List<Notification>> NotificationsOfAsync(Guid parentUserId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().Notifications
            .AsNoTracking().Where(x => x.ParentUserId == parentUserId).OrderBy(x => x.DedupKey).ToListAsync();
    }
}

public sealed class FailingSaveSwitch
{
    /// <summary>An outbox key already saved: staging it again makes the save fail.</summary>
    public string? DuplicateKey { get; set; }
}

/// <summary>Registered after Combine Day's guard; when armed it stages an outbox row whose key already exists.</summary>
public sealed class FailingSaveGuard(FailingSaveSwitch @switch, IEmailOutbox outbox) : IAthleteDeletionGuard
{
    public Task<AthleteDeletionRefusal?> BeforeDeleteAsync(Athlete athlete, bool cancelOpenCombineDay, CancellationToken ct)
    {
        if (@switch.DuplicateKey is { } key)
        {
            outbox.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("00000", 1, []), key);
        }

        return Task.FromResult<AthleteDeletionRefusal?>(null);
    }
}

[CollectionDefinition(Name)]
public sealed class CombineDayCollection : ICollectionFixture<CombineDayAppFactory>
{
    public const string Name = "CombineDay";
}

/// <summary>The dev seed app (<see cref="DevSeedAppFactory"/>) on a database of its own, for the Combine Day seed.</summary>
public class CombineDaySeedAppFactory() : DevSeedAppFactory("combine_day_seed")
{
    /// <summary>Runs SQL on the core database (outside the app).</summary>
    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(Database.CoreConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class CombineDaySeedCollection : ICollectionFixture<CombineDaySeedAppFactory>
{
    public const string Name = "CombineDaySeed";
}

/// <summary>
/// The Combine Day app for G5-C6 (staff side and reminder) on a database of its own, so a test can empty the Combine Day
/// tables first (<see cref="ClearCombineDayAsync"/>) and check the staff list's order and counts exactly.
/// </summary>
public class CombineDayStaffAppFactory() : CombineDayAppFactory("combine_day_staff")
{
    public const string StaffList = "combineDay/staffGetCombineDayRequests";
    public const string StaffGet = "combineDay/staffGetCombineDayRequest";
    public const string StaffContacted = "combineDay/staffMarkCombineDayContacted";
    public const string StaffConfirm = "combineDay/staffConfirmCombineDayTickets";
    public const string StaffCancel = "combineDay/staffCancelCombineDayTickets";
    public const string StaffResults = "combineDay/staffSaveCombineDayResults";

    public static readonly string[] StaffRoutes = [StaffList, StaffGet, StaffContacted, StaffConfirm, StaffCancel, StaffResults];

    /// <summary>
    /// A staff account as the dev seed makes it: Admin only (the User role removed), signed in again so the cookie
    /// carries the roles. Returns the client and the staff user id.
    /// </summary>
    public async Task<(HttpClient Client, Guid UserId)> NewStaffAsync()
    {
        var admin = await CreateHttpsClient().SignInAsNewAdminAsync(this);
        Guid id;
        using (var scope = Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Bss.Identity.Models.ApplicationUser>>();
            var user = (await users.FindByEmailAsync(admin.Email))!;
            (await users.RemoveFromRoleAsync(user, "User")).Succeeded.ShouldBeTrue();
            id = user.Id;
        }

        await admin.Client.SignInAsync(admin.Email, admin.Password);
        return (admin.Client, id);
    }

    /// <summary>Empties the Combine Day tables, the notifications and the outbox (each list test starts from nothing).</summary>
    public async Task ClearCombineDayAsync()
    {
        await ExecuteSqlAsync("""DELETE FROM "CombineDayTickets"; DELETE FROM "CombineDayRequests"; DELETE FROM "Notifications";""");
        await ResetEmailAsync();
    }

    /// <summary>Runs CombineDayReminderJob once in its own scope, as the durable server would, with the clock at <paramref name="nowUtc"/>.</summary>
    public async Task RunReminderAsync(DateTimeOffset nowUtc)
    {
        using var clock = Clock.Set(nowUtc);
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Bss.CombineDay.Jobs.CombineDayReminderJob>().ExecuteAsync(CancellationToken.None);
        }

        while (await DispatchAsync() > 0)
        {
        }
    }

    /// <summary>Sends every queued email (with the clock as it is).</summary>
    public async Task DispatchAllAsync()
    {
        while (await DispatchAsync() > 0)
        {
        }
    }

    /// <summary>Sets a ticket's reminder time straight in the database.</summary>
    public Task SetReminderSentAsync(Guid ticketId, DateTime? at)
        => ExecuteSqlAsync($"""UPDATE "CombineDayTickets" SET "ReminderSentAt" = {(at is null ? "NULL" : $"'{at.Value:yyyy-MM-dd HH:mm:ss}+00'")} WHERE "Id" = '{ticketId}'""");
}

[CollectionDefinition(Name)]
public sealed class CombineDayStaffCollection : ICollectionFixture<CombineDayStaffAppFactory>
{
    public const string Name = "CombineDayStaff";
}
