using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Notifications.Data;
using Bss.Notifications.Jobs;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app for G5-C3 (notifications): <see cref="AthletesTestCatalogue"/> (with <c>height</c>), the parents' stored
/// settings (not <see cref="TestEmailPreferences"/>), captured email with allow-list <c>*.test</c>, rate limits on with
/// forwarded headers (each client gets its own address: <see cref="CreateClientFrom"/>).
/// </summary>
public class NotificationsAppFactory() : EmailAppFactory("notifications")
{
    private const string ForwardedHeadersVariable = "ASPNETCORE_FORWARDEDHEADERS_ENABLED";

    protected override bool UseCapturedTransport => true;

    protected override bool UseTestPreferences => false;

    protected override IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>
    {
        ["RateLimiting:Enabled"] = "true",
        ["Logging:LogLevel:Default"] = "Information",
        ["Logging:LogLevel:Bss"] = "Debug",
    };

    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services);

    /// <summary>A client with its own cookies and its own client address, so rate limits don't mix between tests.</summary>
    public HttpClient CreateClientFrom(string? address = null)
    {
        var client = CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", address ?? PasswordResetAppFactory.NewAddress());
        return client;
    }

    /// <summary>A new signed-in parent (role User) with its own client address, and its user id.</summary>
    public async Task<(TestParent Parent, Guid UserId)> NewParentAsync()
    {
        var parent = await CreateClientFrom().SignInAsNewParentAsync();
        var userId = (Guid)(await parent.Client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;
        return (parent, userId);
    }

    /// <summary>An athlete of the parent, written straight to the database (made-up profile).</summary>
    public async Task<Guid> AddAthleteAsync(Guid parentUserId, string name)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        var athlete = new Athlete(
            parentUserId,
            new AthleteProfile(name, DateTime.UtcNow.Year - 10, 1, "Female", "green", []),
            "test",
            DateTime.UtcNow);
        db.Push(athlete);
        await db.SaveChangesAsync();
        return athlete.Id;
    }

    /// <summary>A value (or a notation) of an athlete on a day, written straight to the database.</summary>
    public async Task AddValueAsync(Guid athleteId, string measure, DateOnly on, string? value = "150", string? notation = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        db.Push(new AthleteMeasureValue(athleteId, measure, on, value, notation, ValueSource.Home, DateTime.UtcNow));
        await db.SaveChangesAsync();
    }

    /// <summary>Runs MeasureAgainJob once in its own scope, as the durable server would, with the clock at <paramref name="today"/>.</summary>
    public async Task RunMeasureAgainAsync(DateOnly today)
    {
        using var _ = Clock.Set(today);
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MeasureAgainJob>().ExecuteAsync(CancellationToken.None);
    }

    public async Task<List<Notification>> NotificationsOfAsync(Guid parentUserId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().Notifications
            .AsNoTracking()
            .Where(x => x.ParentUserId == parentUserId)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.DedupKey)
            .ToListAsync();
    }

    public async Task<List<EmailOutboxItem>> OutboxOfAsync(Guid parentUserId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems
            .AsNoTracking()
            .Where(x => x.ParentUserId == parentUserId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();
    }

    protected override async Task BeforeHostStartAsync()
    {
        await base.BeforeHostStartAsync();
        Environment.SetEnvironmentVariable(ForwardedHeadersVariable, "true");
    }

    protected override void AfterHostBuilt()
    {
        base.AfterHostBuilt();
        Environment.SetEnvironmentVariable(ForwardedHeadersVariable, null);
    }
}

[CollectionDefinition(Name)]
public sealed class NotificationsCollection : ICollectionFixture<NotificationsAppFactory>
{
    public const string Name = "Notifications";
}
