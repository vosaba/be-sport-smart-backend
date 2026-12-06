using Bss.Core.Engine.Services.SportProfiles;
using Bss.Dal.Migrations.Jobs;
using Bss.Infrastructure.Jobs;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The whole backend (Program and every module) in memory, against its own databases on `db-test`.
///
/// Traps it handles:
/// - Application.Run calls Environment.Exit on a startup error; under ASPNETCORE_ENVIRONMENT=Testing it
///   rethrows instead (set here too, for runs outside the compose service).
/// - Startup work (migrations, super admin, caches, engine refresh) runs as Hangfire jobs in the background.
///   Here Hangfire triggers nothing; <see cref="InitializeAsync"/> runs the same startup jobs in the same order,
///   and jobs triggered later by events run inline (<see cref="InlineJobRunner"/>). Durable jobs too: by default
///   <see cref="IDurableJobs"/> runs inline (<see cref="InlineDurableJobs"/>) and no durable recurring job is
///   registered; <see cref="DurableJobsAppFactory"/> uses the real durable storage and server instead.
/// - Rate limits are off by default (all test clients share one address); <see cref="RateLimitAppFactory"/> turns
///   them on.
/// - Hangfire keeps global static state: one factory per test collection, and collections never run in
///   parallel (see AssemblyInfo.cs).
/// - The Identity cookie is Secure: clients use https://localhost (<see cref="CreateHttpsClient"/>).
/// - Test settings live here, in memory: never in a *.config.json file (the app loads every one it finds).
/// </summary>
public class BssAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestingEnvironment = "Testing";

    /// <summary>An origin the tests add to the CORS allow-list.</summary>
    public const string AllowedTestOrigin = "https://app.bss.test";

    static BssAppFactory()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", TestingEnvironment);
    }

    public BssAppFactory()
        : this("app")
    {
    }

    protected BssAppFactory(string databaseName)
    {
        Database = new TestDatabase(databaseName);
    }

    public TestDatabase Database { get; }

    public InlineJobRunner Jobs => Services.GetRequiredService<InlineJobRunner>();

    /// <summary>Durable jobs run inline (unless <see cref="UseRealDurableJobs"/>).</summary>
    public InlineDurableJobs DurableJobs => Services.GetRequiredService<InlineDurableJobs>();

    /// <summary>True: the app's own durable job storage, server and recurring jobs (no inline replacement).</summary>
    protected virtual bool UseRealDurableJobs => false;

    public CapturingSendGridClient Email => Services.GetRequiredService<CapturingSendGridClient>();

    /// <summary>The sport profiles job's retries: recorded, never fired (a test runs the job itself).</summary>
    public RecordingRetryScheduler ProfileRetries => Services.GetRequiredService<RecordingRetryScheduler>();

    /// <summary>The app's clock (real time unless a test moves it).</summary>
    public TestClock Clock { get; } = new();

    /// <summary>Every log line the app wrote.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>Extra settings a derived factory adds (in memory, like every test setting).</summary>
    protected virtual IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>();

    /// <summary>A client with its own cookies, talking to the in-memory server over https.</summary>
    public HttpClient CreateHttpsClient()
        => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(TestingEnvironment);

        // The app takes its content root (where it looks for *.config.json) from the current directory,
        // the test output folder; keep it there.
        builder.UseContentRoot(Directory.GetCurrentDirectory());

        // Later sources win, so a derived factory's ExtraSettings override these defaults.
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BssDal:ConnectionStrings:BssCore"] = Database.CoreConnectionString,
            ["BssDal:ConnectionStrings:BssIdentity"] = Database.IdentityConnectionString,
            ["Security:AllowedOrigins:9"] = AllowedTestOrigin,
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Bss"] = "Warning",
            ["Logging:LogLevel:Microsoft"] = "Warning",
            ["RateLimiting:Enabled"] = "false",
        }).AddInMemoryCollection(ExtraSettings));

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<InlineJobRunner>();
            services.RemoveAll<IJobRunner>();
            services.AddSingleton<IJobRunner>(sp => sp.GetRequiredService<InlineJobRunner>());

            services.RemoveAll<IRecurringJobManager>();
            services.AddSingleton<IRecurringJobManager, NoBackgroundJobsRecurringJobManager>();

            services.AddSingleton<InlineDurableJobs>();
            if (!UseRealDurableJobs)
            {
                services.RemoveAll<IDurableJobs>();
                services.AddSingleton<IDurableJobs>(sp => sp.GetRequiredService<InlineDurableJobs>());

                services.RemoveAll<IDurableRecurringJobManager>();
                services.AddSingleton<IDurableRecurringJobManager, NoBackgroundJobsRecurringJobManager>();
            }

            services.AddSingleton<RecordingRetryScheduler>();
            services.RemoveAll<ISportProfilesRetryScheduler>();
            services.AddSingleton<ISportProfilesRetryScheduler>(sp => sp.GetRequiredService<RecordingRetryScheduler>());

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.AddSingleton<ILoggerProvider>(Logs);

            // No test can reach SendGrid: every email is captured in memory.
            services.AddSingleton<CapturingSendGridClient>();
            services.RemoveAll<ISendGridClient>();
            services.AddSingleton(sp => sp.GetRequiredService<CapturingSendGridClient>().Client);
        });
    }

    public async Task InitializeAsync()
    {
        await Database.ResetAsync();
        await BeforeHostStartAsync();

        try
        {
            // Builds and starts the host (the app's own Program.Main runs it).
            _ = Server;
        }
        finally
        {
            AfterHostBuilt();
        }

        await RunStartupJobsAsync();
    }

    /// <summary>Runs after the databases are dropped and before the host is built.</summary>
    protected virtual Task BeforeHostStartAsync() => Task.CompletedTask;

    /// <summary>Runs right after the host is built and started (also when that failed).</summary>
    protected virtual void AfterHostBuilt()
    {
    }

    /// <summary>
    /// Fills the core database after the migrations and before the caches are loaded.
    /// The default is the made-up <see cref="TestCatalogue"/>.
    /// </summary>
    protected virtual Task SeedCoreAsync() => TestCatalogue.SeedAsync(Services);

    private async Task RunStartupJobsAsync()
    {
        var jobsConfiguration = Services.GetRequiredService<IOptions<JobsConfiguration>>().Value;
        var jobTypes = JobFinder.GetJobTypes(jobsConfiguration).ToList();

        foreach (var startupJob in jobsConfiguration.OnDemandJobs.Where(x => x.TriggerOnStartup))
        {
            var jobType = jobTypes.Single(t =>
                t.GetCustomAttributes(typeof(JobAttribute), false).Cast<JobAttribute>().Single().Name == startupJob.Name);

            await Jobs.RunAsync(jobType);

            if (jobType == typeof(RunMigrationsJob))
            {
                ThrowOnJobFailures();
                await SeedCoreAsync();
            }
        }

        ThrowOnJobFailures();
    }

    private void ThrowOnJobFailures()
    {
        if (Jobs.Failures.Count > 0)
        {
            throw new InvalidOperationException(
                "Startup jobs failed: " + string.Join("; ", Jobs.Failures),
                Jobs.Failures.First().Error);
        }
    }

    async Task IAsyncLifetime.DisposeAsync() => await base.DisposeAsync();
}
