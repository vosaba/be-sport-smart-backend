using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Identity.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with email set up as a test needs it (G5-C2): allow-list <c>*.test</c>, links to
/// <see cref="BaseUrl"/>, staff address <see cref="StaffAddress"/>, the test templates and their model builders
/// (<see cref="EmailTestTemplates"/>) and the drafts of the designed emails. The transport is the real SendGrid one
/// with the capturing <c>ISendGridClient</c> (B0), unless <see cref="UseCapturedTransport"/>.
/// </summary>
public class EmailAppFactory : BssAppFactory
{
    public const string BaseUrl = "https://app.bss.test";
    public const string StaffAddress = "staff@bss-staff.test";

    public EmailAppFactory()
        : this("email")
    {
    }

    protected EmailAppFactory(string databaseName)
        : base(databaseName)
    {
    }

    /// <summary>True: <see cref="CapturingEmailTransport"/> replaces every transport (<c>UseCapturedEmail()</c>).</summary>
    protected virtual bool UseCapturedTransport => false;

    /// <summary>The environment the app runs in (Testing unless a factory says otherwise).</summary>
    protected virtual string EnvironmentName => TestingEnvironment;

    protected virtual IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>();

    public CapturingEmailTransport Transport => Services.GetRequiredService<CapturingEmailTransport>();

    /// <summary>Stands in for G5-C3's stored settings: a test turns a parent's category off.</summary>
    public TestEmailPreferences Preferences { get; } = new();

    /// <summary>False: the app's stored settings (G5-C3) decide, not <see cref="Preferences"/>.</summary>
    protected virtual bool UseTestPreferences => true;

    protected sealed override IDictionary<string, string?> ExtraSettings
    {
        get
        {
            var settings = new Dictionary<string, string?>
            {
                ["Email:RecipientAllowList:0"] = "*.test",
                ["Frontend:BaseUrl"] = BaseUrl,
                ["SendGrid:AdminEmail"] = StaffAddress,
                ["SendGrid:FromEmail"] = "no-reply@bss.test",
                ["Logging:LogLevel:Bss.Infrastructure.Email"] = "Information",
                ["Logging:LogLevel:Bss.Notifications"] = "Information",
            };
            foreach (var (key, value) in EmailSettings)
            {
                settings[key] = value;
            }

            return settings;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            EmailTestTemplates.Register(services);
            services.AddSingleton(Preferences);
            if (UseTestPreferences)
            {
                services.AddScoped<IEmailPreferences>(sp => sp.GetRequiredService<TestEmailPreferences>());
            }

            if (UseCapturedTransport)
            {
                services.UseCapturedEmail();
            }
        });
    }

    // The app builds its host from the environment variables (Application.CreateHostBuilder), so the environment is
    // set there while the host is built, then put back for the next factory.
    protected override Task BeforeHostStartAsync()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", EnvironmentName);
        return Task.CompletedTask;
    }

    protected override void AfterHostBuilt() => Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", TestingEnvironment);

    /// <summary>Empties the outbox, the captures and the logs, and puts the clock back (each test starts clean).</summary>
    public async Task ResetEmailAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService<INotificationsDbContext>();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"EmailOutboxItems\"");
        }

        Email.Clear();
        Preferences.Off.Clear();
        if (UseCapturedTransport)
        {
            Transport.Clear();
        }
    }

    /// <summary>A parent account with this address, or none (no password: tests don't sign in as it).</summary>
    public async Task<Guid> CreateParentAsync(string? email)
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = $"u-{Guid.NewGuid():N}", Email = email };
        var result = await users.CreateAsync(user);
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(x => x.Description)));
        return user.Id;
    }

    public async Task<Guid> CreateAthleteAsync(Guid parentUserId, string name)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        var athlete = new Athlete(
            parentUserId,
            new AthleteProfile(name, DateTime.UtcNow.Year - 11, 8, "Female", "red", []),
            "test",
            DateTime.UtcNow);
        db.Push(athlete);
        await db.SaveChangesAsync();
        return athlete.Id;
    }

    public async Task DeleteAthleteAsync(Guid athleteId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        db.Delete(await db.Athletes.SingleAsync(x => x.Id == athleteId));
        await db.SaveChangesAsync();
    }

    /// <summary>Queues and saves one email (in its own scope, like a request would).</summary>
    public async Task<Guid> QueueAsync(Func<IEmailOutbox, EmailOutboxItem?> add)
    {
        using var scope = Services.CreateScope();
        var item = add(scope.ServiceProvider.GetRequiredService<IEmailOutbox>()) ?? throw new InvalidOperationException("Nothing was queued.");
        await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        return item.Id;
    }

    public async Task<EmailOutboxItem> GetOutboxItemAsync(Guid id)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems
            .AsNoTracking()
            .SingleAsync(x => x.Id == id);
    }

    /// <summary>One dispatcher run, in its own scope (as the durable job would).</summary>
    public async Task<int> DispatchAsync()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().DispatchDueAsync(CancellationToken.None);
    }

    /// <summary>Runs SQL on the core database (outside the app).</summary>
    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Database.CoreConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>Email settings per parent and category; everything is on unless a test turns it off.</summary>
public sealed class TestEmailPreferences : IEmailPreferences
{
    public System.Collections.Concurrent.ConcurrentDictionary<(Guid, EmailCategory), bool> Off { get; } = new();

    public Task<bool> AllowsEmailAsync(Guid parentUserId, EmailCategory category, CancellationToken ct)
        => Task.FromResult(!Off.ContainsKey((parentUserId, category)));
}

/// <summary>The email app with <see cref="CapturingEmailTransport"/> in place of the transports.</summary>
public class CapturedEmailAppFactory() : EmailAppFactory("email_captured")
{
    protected override bool UseCapturedTransport => true;
}

/// <summary>Development, with <c>Email:RestrictRecipients=false</c>: the setting must be ignored.</summary>
public class DevelopmentUnrestrictedEmailAppFactory() : EmailAppFactory("email_dev")
{
    protected override bool UseCapturedTransport => true;

    protected override string EnvironmentName => "Development";

    protected override IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>
    {
        ["Email:RestrictRecipients"] = "false",
    };
}

/// <summary>Production, with <c>Email:RestrictRecipients=false</c>: the only way to lift the guard.</summary>
public class ProductionUnrestrictedEmailAppFactory() : EmailAppFactory("email_prod")
{
    protected override bool UseCapturedTransport => true;

    protected override string EnvironmentName => "Production";

    protected override IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>
    {
        ["Email:RestrictRecipients"] = "false",
    };
}

[CollectionDefinition(Name)]
public sealed class EmailCollection : ICollectionFixture<EmailAppFactory>
{
    public const string Name = "Email";
}

[CollectionDefinition(Name)]
public sealed class CapturedEmailCollection : ICollectionFixture<CapturedEmailAppFactory>
{
    public const string Name = "EmailCaptured";
}

[CollectionDefinition(Name)]
public sealed class DevelopmentUnrestrictedEmailCollection : ICollectionFixture<DevelopmentUnrestrictedEmailAppFactory>
{
    public const string Name = "EmailDevelopmentUnrestricted";
}

[CollectionDefinition(Name)]
public sealed class ProductionUnrestrictedEmailCollection : ICollectionFixture<ProductionUnrestrictedEmailAppFactory>
{
    public const string Name = "EmailProductionUnrestricted";
}
