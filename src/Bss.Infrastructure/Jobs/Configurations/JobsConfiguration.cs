using Bss.Infrastructure.Configuration.Abstractions;
using Bss.Infrastructure.Jobs.Abstractions;

namespace Bss.Infrastructure.Jobs.Configurations;

[Configuration]
public class JobsConfiguration
{
    public DashboardConfiguration Dashboard { get; set; } = new();

    public DurableConfiguration Durable { get; set; } = new();

    public CronJob[] CronJobs { get; set; } = [];

    public OnDemandJob[] OnDemandJobs { get; set; } = [];

    /// <summary>The storage configured for a job name (<see cref="JobStorageKind.Local"/> when it isn't configured).</summary>
    public JobStorageKind GetStorage(string jobName)
        => CronJobs.FirstOrDefault(x => x.Name == jobName)?.Storage
            ?? OnDemandJobs.FirstOrDefault(x => x.Name == jobName)?.Storage
            ?? JobStorageKind.Local;

    public class CronJob
    {
        public string Name { get; set; } = string.Empty;

        public string CronExpression { get; set; } = string.Empty;

        /// <summary><c>Local</c> (default) or <c>Durable</c>.</summary>
        public JobStorageKind Storage { get; set; } = JobStorageKind.Local;
    }

    public class OnDemandJob
    {
        public string Name { get; set; } = string.Empty;

        public bool TriggerOnStartup { get; set; }

        /// <summary><c>Local</c> (default) or <c>Durable</c>.</summary>
        public JobStorageKind Storage { get; set; } = JobStorageKind.Local;
    }

    public class DashboardConfiguration
    {
        public bool Enabled { get; set; }

        public bool ReadOnly { get; set; }

        /// <summary>The local (in-memory) jobs' dashboard.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// The durable jobs' dashboard. Not under <see cref="Path"/>: the first dashboard maps its whole branch, so a
        /// path below it would never reach this one.
        /// </summary>
        public string DurablePath { get; set; } = "/JobsDashboardDurable";

        public string[] Roles { get; set; } = [];
    }

    public class DurableConfiguration
    {
        public static readonly int[] DefaultRetryDelaysInSeconds = [60, 300, 1800];

        /// <summary>
        /// True: the durable storage is Postgres, schema <see cref="SchemaName"/> in the core database
        /// (<c>BssDal:ConnectionStrings:BssCore</c>); the schema and its tables are created at startup when missing.
        /// False (the default): durable jobs run in a second in-memory storage, with the same server, retries and expiry,
        /// but nothing survives a restart and nothing is created in the database. Production turns it on with the
        /// release that needs it (App Service setting <c>Jobs__Durable__Enabled=true</c>, with Leonid's yes).
        /// </summary>
        public bool Enabled { get; set; }

        public string SchemaName { get; set; } = "hangfire";

        public int WorkerCount { get; set; } = 2;

        /// <summary>How often the durable server looks for queued jobs (Postgres storage only).</summary>
        public int QueuePollIntervalSeconds { get; set; } = 15;

        /// <summary>How often the durable server looks for scheduled and recurring jobs that are due.</summary>
        public int SchedulePollingIntervalSeconds { get; set; } = 15;

        /// <summary>Delays between the 3 retries; empty means <see cref="DefaultRetryDelaysInSeconds"/>.</summary>
        public int[] RetryDelaysInSeconds { get; set; } = [];

        public int[] EffectiveRetryDelaysInSeconds
            => RetryDelaysInSeconds.Length > 0 ? RetryDelaysInSeconds : DefaultRetryDelaysInSeconds;
    }
}
