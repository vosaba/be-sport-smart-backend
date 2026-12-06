using Bss.Infrastructure.Jobs.Abstractions;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;

namespace Bss.Infrastructure.Jobs.HangfirePlugin;

internal sealed class DurableRecurringJobManager(DurableJobStorage durableStorage) : IDurableRecurringJobManager
{
    private readonly RecurringJobManager _manager = new(durableStorage.Storage, durableStorage.FilterProvider);

    public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        => _manager.AddOrUpdate(recurringJobId, job, cronExpression, options);

    public void Trigger(string recurringJobId) => _manager.Trigger(recurringJobId);

    public void RemoveIfExists(string recurringJobId) => _manager.RemoveIfExists(recurringJobId);

    public IReadOnlyCollection<string> GetRecurringJobIds()
    {
        using var connection = durableStorage.Storage.GetConnection();
        return connection.GetRecurringJobs().Select(x => x.Id).ToList();
    }
}
