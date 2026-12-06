using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Hangfire;
using Microsoft.Extensions.Logging;
using System.Reflection;

namespace Bss.Infrastructure.Jobs.HangfirePlugin;

internal static class ConfiguredJobs
{
    private const string NeverCronExpression = "0 0 31 2 *";

    /// <summary>
    /// Registers every configured job with the recurring job manager of its storage (<see cref="JobStorageKind"/>),
    /// triggers the startup jobs, and removes recurring jobs that the durable storage still keeps but the
    /// configuration no longer lists as durable (the local storage starts empty with each process).
    /// </summary>
    public static void Configure(
        JobsConfiguration jobsConfig,
        IRecurringJobManager localJobs,
        IDurableRecurringJobManager durableJobs,
        ILogger logger)
    {
        IRecurringJobManager ManagerFor(JobStorageKind storage)
            => storage == JobStorageKind.Durable ? durableJobs : localJobs;

        var durableNames = new HashSet<string>();
        var jobTypes = JobFinder.GetJobTypes(jobsConfig);

        foreach (var jobType in jobTypes)
        {
            var jobName = jobType.GetCustomAttribute<JobAttribute>()?.Name;

            var cronJobConfig = jobsConfig.CronJobs.FirstOrDefault(j => j.Name == jobName);
            var startupJobConfig = jobsConfig.OnDemandJobs.FirstOrDefault(j => j.Name == jobName);

            var executeAsyncMethodInfo = jobType.GetMethod(nameof(IJob.ExecuteAsync));
            if (executeAsyncMethodInfo == null)
            {
                continue;
            }

            if (cronJobConfig != null)
            {
                ManagerFor(cronJobConfig.Storage).AddOrUpdate(
                    cronJobConfig.Name,
                    new Hangfire.Common.Job(jobType, executeAsyncMethodInfo, CancellationToken.None),
                    cronJobConfig.CronExpression);

                if (cronJobConfig.Storage == JobStorageKind.Durable)
                {
                    durableNames.Add(cronJobConfig.Name);
                }
            }
            else if (startupJobConfig != null)
            {
                var manager = ManagerFor(startupJobConfig.Storage);
                manager.AddOrUpdate(
                    startupJobConfig.Name,
                    new Hangfire.Common.Job(jobType, executeAsyncMethodInfo, CancellationToken.None),
                    NeverCronExpression);

                if (startupJobConfig.Storage == JobStorageKind.Durable)
                {
                    durableNames.Add(startupJobConfig.Name);
                }

                if (startupJobConfig.TriggerOnStartup)
                {
                    manager.Trigger(startupJobConfig.Name);
                }
            }
        }

        foreach (var staleId in durableJobs.GetRecurringJobIds().Where(id => !durableNames.Contains(id)))
        {
            durableJobs.RemoveIfExists(staleId);
            logger.LogInformation("Removed the durable recurring job {Job}: it is no longer configured as durable.", staleId);
        }
    }
}
