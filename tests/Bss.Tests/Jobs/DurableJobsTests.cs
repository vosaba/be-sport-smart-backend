using Bss.Infrastructure.Jobs;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Bss.Tests.Infrastructure;
using Hangfire;
using Hangfire.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Bss.Tests.Jobs;

/// <summary>G5-C1: the durable job storage (Postgres), its server, retries and expiry, and scoped job runs.</summary>
[Collection(DurableJobsCollection.Name)]
public class DurableJobsTests(DurableJobsAppFactory factory)
{
    [Fact]
    public async Task Hangfire_schema_exists_in_the_core_database()
    {
        (await SchemaExistsAsync(factory.Database.CoreConnectionString, DurableJobsAppFactory.SchemaName)).ShouldBeTrue();
    }

    [Fact]
    public void Local_jobs_are_not_in_the_durable_storage()
    {
        var config = factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value;
        var durableIds = factory.Services.GetRequiredService<IDurableRecurringJobManager>().GetRecurringJobIds();

        durableIds.ShouldContain(nameof(DurableProbeCronJob));
        durableIds.ShouldContain(nameof(DurableHeartbeatJob));
        foreach (var localJob in config.OnDemandJobs.Where(x => x.Storage == JobStorageKind.Local))
        {
            durableIds.ShouldNotContain(localJob.Name);
        }

        durableIds.ShouldNotContain("RunMigrationsJob");
        durableIds.ShouldNotContain("MeasuresCacheRefreshJob");
        durableIds.ShouldNotContain("ComputationsCacheRefreshJob");
        durableIds.ShouldNotContain("ComputationEnginesRefreshJob");
    }

    [Fact]
    public async Task Caches_are_filled_after_start()
    {
        var measures = await factory.CreateHttpsClient().CallForJsonAsync("core/getAvailableMeasures");

        measures.ShouldNotBeNull();
        measures.Select(x => (string?)x["name"]).ShouldContain(TestCatalogue.Height);
    }

    [Fact]
    public async Task Durable_cron_job_from_config_runs_when_triggered()
    {
        var before = factory.Probe.CronRuns.Count;

        using (var scope = factory.Services.CreateScope())
        {
            // IJobRunner picks the job's storage from config (Durable here).
            scope.ServiceProvider.GetRequiredService<IJobRunner>().Trigger<DurableProbeCronJob>();
        }

        await DurableJobsAppFactory.EventuallyAsync(
            () => Task.FromResult(factory.Probe.CronRuns.Count > before),
            "the durable cron job to run");
    }

    [Fact]
    public async Task Enqueued_job_is_stored_in_Postgres_runs_and_expires_within_an_hour()
    {
        var marker = Guid.NewGuid().ToString("N");

        var jobId = factory.Services.GetRequiredService<IDurableJobs>()
            .Enqueue<DurableProbeJob>(x => x.RecordScopeAsync(marker));

        (await factory.ReadJobAsync(jobId)).State.ShouldNotBeNull();

        await DurableJobsAppFactory.EventuallyAsync(
            async () => (await factory.ReadJobAsync(jobId)).State == "Succeeded",
            "the job to succeed");

        factory.Probe.ScopeIds.ShouldContainKey(marker);
        var (_, expireAt) = await factory.ReadJobAsync(jobId);
        expireAt.ShouldNotBeNull();
        (expireAt.Value - DateTime.UtcNow).ShouldBeLessThanOrEqualTo(TimeSpan.FromHours(1));
        (expireAt.Value - DateTime.UtcNow).ShouldBeGreaterThan(TimeSpan.FromMinutes(55));
    }

    [Fact]
    public async Task Job_that_keeps_failing_is_deleted_after_3_retries_and_expires_within_an_hour()
    {
        var marker = Guid.NewGuid().ToString("N");

        var jobId = factory.Services.GetRequiredService<IDurableJobs>()
            .Enqueue<DurableProbeJob>(x => x.FailAsync(marker));

        await DurableJobsAppFactory.EventuallyAsync(
            async () => (await factory.ReadJobAsync(jobId)).State == "Deleted",
            "the failing job to be deleted",
            timeoutSeconds: 60);

        // The first run and 3 retries.
        factory.Probe.Attempts[marker].ShouldBe(1 + 3);
        var (_, expireAt) = await factory.ReadJobAsync(jobId);
        expireAt.ShouldNotBeNull();
        (expireAt.Value - DateTime.UtcNow).ShouldBeLessThanOrEqualTo(TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task Each_run_of_a_job_gets_its_own_scope()
    {
        var first = Guid.NewGuid().ToString("N");
        var second = Guid.NewGuid().ToString("N");
        var durableJobs = factory.Services.GetRequiredService<IDurableJobs>();

        durableJobs.Enqueue<DurableProbeJob>(x => x.RecordScopeAsync(first));
        durableJobs.Enqueue<DurableProbeJob>(x => x.RecordScopeAsync(second));

        await DurableJobsAppFactory.EventuallyAsync(
            () => Task.FromResult(factory.Probe.ScopeIds.ContainsKey(first) && factory.Probe.ScopeIds.ContainsKey(second)),
            "both runs");

        factory.Probe.ScopeIds[first].ShouldNotBe(factory.Probe.ScopeIds[second]);
    }

    [Fact]
    public void Local_server_activates_each_job_in_its_own_scope()
    {
        // The local storage's server uses the global activator.
        var activator = JobActivator.Current.ShouldBeOfType<AspNetCoreJobActivator>();

        using var firstScope = activator.BeginScope((JobActivatorContext)null!);
        using var secondScope = activator.BeginScope((JobActivatorContext)null!);
        var first = (DurableProbeJob)firstScope.Resolve(typeof(DurableProbeJob));
        var again = (DurableProbeJob)firstScope.Resolve(typeof(DurableProbeJob));
        var second = (DurableProbeJob)secondScope.Resolve(typeof(DurableProbeJob));

        first.ShouldBeSameAs(again);
        first.ShouldNotBeSameAs(second);
    }

    internal static async Task<bool> SchemaExistsAsync(string connectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.schemata WHERE schema_name = @schema", connection);
        command.Parameters.AddWithValue("schema", schema);
        return (long)(await command.ExecuteScalarAsync())! > 0;
    }
}

/// <summary>With <c>Jobs:Durable:Enabled</c> off (the default, as in production today) nothing is created.</summary>
[Collection(AppCollection.Name)]
public class DurableJobsOffTests(BssAppFactory factory)
{
    [Fact]
    public async Task No_hangfire_schema_is_created()
    {
        (await DurableJobsTests.SchemaExistsAsync(factory.Database.CoreConnectionString, "hangfire")).ShouldBeFalse();
    }

    [Fact]
    public void Durable_storage_is_off_by_default()
    {
        factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value.Durable.Enabled.ShouldBeFalse();
    }

    [Fact]
    public void App_config_puts_startup_jobs_in_local_storage_and_the_heartbeat_in_durable()
    {
        var config = factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value;

        config.GetStorage("RunMigrationsJob").ShouldBe(JobStorageKind.Local);
        config.GetStorage("IdentityInitializerJob").ShouldBe(JobStorageKind.Local);
        config.GetStorage("MeasuresCacheRefreshJob").ShouldBe(JobStorageKind.Local);
        config.GetStorage("ComputationsCacheRefreshJob").ShouldBe(JobStorageKind.Local);
        config.GetStorage(nameof(DurableHeartbeatJob)).ShouldBe(JobStorageKind.Durable);
        config.Durable.EffectiveRetryDelaysInSeconds.ShouldBe([60, 300, 1800]);
    }
}
