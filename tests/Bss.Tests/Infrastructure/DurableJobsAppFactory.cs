using System.Collections.Concurrent;
using Bss.Infrastructure.Jobs.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with the real durable job storage (Postgres schema <c>hangfire</c> in its own core database on db-test),
/// the durable server polling every second, retries without delay, and one durable cron job from config
/// (<see cref="DurableProbeCronJob"/>). Local jobs stay as in every factory (startup jobs run by the factory).
/// </summary>
public class DurableJobsAppFactory() : BssAppFactory("durable")
{
    public const string SchemaName = "hangfire";

    public JobProbe Probe { get; } = new();

    protected override bool UseRealDurableJobs => true;

    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["Jobs:Durable:Enabled"] = "true",
        ["Jobs:Durable:QueuePollIntervalSeconds"] = "1",
        ["Jobs:Durable:SchedulePollingIntervalSeconds"] = "1",
        ["Jobs:Durable:RetryDelaysInSeconds:0"] = "0",
        ["Jobs:Durable:RetryDelaysInSeconds:1"] = "0",
        ["Jobs:Durable:RetryDelaysInSeconds:2"] = "0",
        // A high index, so it never replaces a cron job the app's config lists.
        ["Jobs:CronJobs:90:Name"] = nameof(DurableProbeCronJob),
        ["Jobs:CronJobs:90:CronExpression"] = "0 0 1 1 *",
        ["Jobs:CronJobs:90:Storage"] = "Durable",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(Probe);
            services.AddScoped<ScopedProbeService>();
            services.AddScoped<DurableProbeCronJob>();
            services.AddScoped<DurableProbeJob>();
        });
    }

    // The durable storage sets its schema up when the app starts, before the migrations run, so the (empty) core
    // database must exist already. Production and the local copy always have it.
    protected override async Task BeforeHostStartAsync()
    {
        await using var connection = new NpgsqlConnection(Database.ServerConnectionString("postgres"));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{Database.CoreDatabase}\"", connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>One row of the durable storage's job table.</summary>
    public async Task<(string? State, DateTime? ExpireAt)> ReadJobAsync(string jobId)
    {
        await using var connection = new NpgsqlConnection(Database.CoreConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT statename, expireat FROM {SchemaName}.job WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", long.Parse(jobId));
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return (null, null);
        }

        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1));
    }

    /// <summary>Waits until <paramref name="condition"/> holds (the durable server works in the background).</summary>
    public static async Task EventuallyAsync(Func<Task<bool>> condition, string what, int timeoutSeconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Timed out after {timeoutSeconds} s waiting for: {what}");
    }
}

[CollectionDefinition(Name)]
public sealed class DurableJobsCollection : ICollectionFixture<DurableJobsAppFactory>
{
    public const string Name = "DurableJobs";
}

/// <summary>What the probe jobs did (one per factory).</summary>
public sealed class JobProbe
{
    public ConcurrentQueue<string> CronRuns { get; } = new();

    public ConcurrentDictionary<string, Guid> ScopeIds { get; } = new();

    public ConcurrentDictionary<string, int> Attempts { get; } = new();
}

/// <summary>A scoped service: one instance per DI scope.</summary>
public sealed class ScopedProbeService
{
    public Guid Id { get; } = Guid.NewGuid();
}

[Job(nameof(DurableProbeCronJob))]
public sealed class DurableProbeCronJob(JobProbe probe) : IJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken)
    {
        probe.CronRuns.Enqueue(DateTime.UtcNow.ToString("O"));
        return Task.CompletedTask;
    }
}

public sealed class DurableProbeJob(JobProbe probe, ScopedProbeService scoped)
{
    public Task RecordScopeAsync(string marker)
    {
        probe.ScopeIds[marker] = scoped.Id;
        return Task.CompletedTask;
    }

    public Task FailAsync(string marker)
    {
        probe.Attempts.AddOrUpdate(marker, 1, (_, n) => n + 1);
        throw new InvalidOperationException("Probe job failure.");
    }
}
