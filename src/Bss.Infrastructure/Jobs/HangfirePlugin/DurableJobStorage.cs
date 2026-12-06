using Bss.Infrastructure.Jobs.Configurations;
using Hangfire;
using Hangfire.Common;
using Hangfire.InMemory;
using Hangfire.PostgreSql;
using Hangfire.PostgreSql.Factories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Bss.Infrastructure.Jobs.HangfirePlugin;

/// <summary>
/// The second job storage (G5-C1): Postgres when <c>Jobs:Durable:Enabled</c> is true, else a second in-memory
/// storage. Never registered as <see cref="JobStorage"/> in DI, so Hangfire's own services keep the local storage.
/// </summary>
internal sealed class DurableJobStorage
{
    public const string ConnectionStringKey = "BssDal:ConnectionStrings:BssCore";

    private DurableJobStorage(JobStorage storage, bool isPersistent, IJobFilterProvider filterProvider, string description)
    {
        Storage = storage;
        IsPersistent = isPersistent;
        FilterProvider = filterProvider;
        Description = description;
    }

    public JobStorage Storage { get; }

    /// <summary>True for Postgres; false for the in-memory fallback.</summary>
    public bool IsPersistent { get; }

    public IJobFilterProvider FilterProvider { get; }

    /// <summary>For the startup log line (no connection details).</summary>
    public string Description { get; }

    public static DurableJobStorage Create(JobsConfiguration.DurableConfiguration config, IConfiguration configuration, ILogger logger)
    {
        var filterProvider = DurableJobFilters.Create(config.EffectiveRetryDelaysInSeconds);

        if (!config.Enabled)
        {
            var inMemory = new DurableJobStorage(
                new InMemoryStorage(),
                isPersistent: false,
                filterProvider,
                "in memory (Jobs:Durable:Enabled is false): durable jobs run, but nothing survives a restart");
            logger.LogInformation("Durable jobs: {Storage}.", inMemory.Description);
            return inMemory;
        }

        var connectionString = configuration[ConnectionStringKey];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Jobs:Durable:Enabled is true, but {ConnectionStringKey} is not set.");
        }

        var options = new PostgreSqlStorageOptions
        {
            SchemaName = config.SchemaName,
            // Creates the schema and its tables when missing, and upgrades them on a new package version.
            PrepareSchemaIfNecessary = true,
            QueuePollInterval = TimeSpan.FromSeconds(config.QueuePollIntervalSeconds),
            // If the database can't be reached at startup, try twice more, then start anyway and set the schema up
            // on first use, instead of keeping the whole app from starting.
            StartupConnectionMaxRetries = 2,
            StartupConnectionBaseDelay = TimeSpan.FromSeconds(1),
            AllowDegradedModeWithoutStorage = true,
        };

        var storage = new PostgreSqlStorage(new NpgsqlConnectionFactory(connectionString, options), options);
        var persistent = new DurableJobStorage(
            storage,
            isPersistent: true,
            filterProvider,
            $"Postgres, schema '{config.SchemaName}' in the core database");
        logger.LogInformation("Durable jobs: {Storage}.", persistent.Description);
        return persistent;
    }
}
