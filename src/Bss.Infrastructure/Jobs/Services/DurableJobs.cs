using System.Linq.Expressions;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.HangfirePlugin;
using Hangfire;

namespace Bss.Infrastructure.Jobs.Services;

internal sealed class DurableJobs(DurableJobStorage durableStorage) : IDurableJobs
{
    private readonly BackgroundJobClient _client = new(durableStorage.Storage, durableStorage.FilterProvider);

    public string Enqueue<TJob>(Expression<Func<TJob, Task>> methodCall) => _client.Enqueue(methodCall);
}
