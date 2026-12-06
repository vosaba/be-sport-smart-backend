using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Bss.Infrastructure.Jobs.HangfirePlugin;
using Bss.Infrastructure.Jobs.Services;
using Hangfire;
using Hangfire.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Jobs;

/// <summary>
/// Two job storages (G5-C1):
/// - local: in memory, for work that must run in the process that triggered it (migrations, identity initializer,
///   cache and engine refreshes). During an App Service restart the old and new processes overlap; with a shared
///   storage the old one could take the new one's migration or cache job and leave it with empty caches.
/// - durable: Postgres schema <c>hangfire</c> when <c>Jobs:Durable:Enabled</c> is true (else a second in-memory
///   storage), for scheduled work that must survive restarts and run once (emails, reminders).
/// Every job run gets its own DI scope (<see cref="AspNetCoreJobActivator"/>), so a job's DbContext lives for one run.
/// </summary>
internal class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<IJobRunner, JobRunner>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DurableHeartbeatJob>();

        services.AddSingleton(sp =>
        {
            // Hangfire's global configuration (log provider, activator, local storage) first: Hangfire objects
            // created before it would log through a stale or missing provider.
            sp.GetRequiredService<IGlobalConfiguration>();

            return DurableJobStorage.Create(
                sp.GetRequiredService<IOptions<JobsConfiguration>>().Value.Durable,
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger("Bss.Infrastructure.Jobs"));
        });
        services.AddSingleton<IDurableRecurringJobManager, DurableRecurringJobManager>();
        services.AddSingleton<IDurableJobs, DurableJobs>();

        services.AddHangfire((serviceProvider, config) => {
            config.UseInMemoryStorage();
            config.UseActivator(new AspNetCoreJobActivator(serviceProvider.GetRequiredService<IServiceScopeFactory>()));
        });

        // The local server (Hangfire's hosted service for the global storage).
        services.AddHangfireServer(options =>
        {
            options.WorkerCount = 1;
        });

        // The durable server, owned by a hosted service that stops and disposes it with the host.
        services.AddHangfireServer(serviceProvider =>
        {
            var durable = serviceProvider.GetRequiredService<DurableJobStorage>();
            var config = serviceProvider.GetRequiredService<IOptions<JobsConfiguration>>().Value.Durable;

            return new BackgroundJobServer(
                new BackgroundJobServerOptions
                {
                    ServerName = $"durable-{Environment.MachineName}",
                    Queues = ["default"],
                    WorkerCount = config.WorkerCount,
                    SchedulePollingInterval = TimeSpan.FromSeconds(config.SchedulePollingIntervalSeconds),
                    Activator = new AspNetCoreJobActivator(serviceProvider.GetRequiredService<IServiceScopeFactory>()),
                    FilterProvider = durable.FilterProvider,
                },
                durable.Storage);
        });
    }

    public void Configure(
        IApplicationBuilder app,
        IOptions<JobsConfiguration> jobsConfiguration,
        IRecurringJobManager recurringJobs,
        IDurableRecurringJobManager durableRecurringJobs,
        DurableJobStorage durableStorage,
        ILoggerFactory loggerFactory)
    {
        var configuration = jobsConfiguration.Value;

        if (configuration.Dashboard.Enabled)
        {
            app.UseHangfireDashboard(configuration.Dashboard.Path, new DashboardOptions
            {
                Authorization = new[]
                {
                    new RoleDashboardAuthorizationFilter()
                },
                IsReadOnlyFunc = context => configuration.Dashboard.ReadOnly
            });

            app.UseHangfireDashboard(configuration.Dashboard.DurablePath, new DashboardOptions
            {
                DashboardTitle = durableStorage.IsPersistent ? "Durable jobs" : "Durable jobs (in memory)",
                Authorization = new[]
                {
                    new RoleDashboardAuthorizationFilter()
                },
                IsReadOnlyFunc = context => configuration.Dashboard.ReadOnly
            }, durableStorage.Storage);
        }

        ConfiguredJobs.Configure(
            configuration,
            recurringJobs,
            durableRecurringJobs,
            loggerFactory.CreateLogger("Bss.Infrastructure.Jobs"));
    }
}
