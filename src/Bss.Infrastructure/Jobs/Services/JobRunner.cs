using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Hangfire;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Jobs.Services;

/// <summary>Triggers a configured job now, in the storage it is configured for (local or durable).</summary>
internal class JobRunner(
    IRecurringJobManager localJobs,
    IDurableRecurringJobManager durableJobs,
    IOptions<JobsConfiguration> jobsConfiguration) : IJobRunner
{
    public void Trigger<TJob>() where TJob : IJob
    {
        var jobType = typeof(TJob);

        var jobAttribute = Attribute.GetCustomAttribute(jobType, typeof(JobAttribute)) as JobAttribute 
            ?? throw new InvalidOperationException($"JobAttribute is not defined on {jobType.Name}");

        var manager = jobsConfiguration.Value.GetStorage(jobAttribute.Name) == JobStorageKind.Durable
            ? durableJobs
            : localJobs;

        manager.Trigger(jobAttribute.Name);
    }
}
