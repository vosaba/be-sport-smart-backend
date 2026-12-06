namespace Bss.Infrastructure.Jobs.Abstractions;

/// <summary>Where a job's schedule and runs are kept (<c>Jobs:CronJobs[].Storage</c>, <c>Jobs:OnDemandJobs[].Storage</c>).</summary>
public enum JobStorageKind
{
    /// <summary>
    /// In memory, in this process only (the default). For work that must run in the process that asked for it:
    /// migrations, the identity initializer, the cache and engine refreshes. A restart forgets these jobs.
    /// </summary>
    Local,

    /// <summary>
    /// The durable storage (Postgres schema <c>hangfire</c> in the core database when <c>Jobs:Durable:Enabled</c> is
    /// true): schedules and runs survive restarts, and a run is taken by one server only. For emails, reminders and
    /// other scheduled work.
    /// </summary>
    Durable,
}
