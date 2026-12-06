using Bss.Notifications.Abstractions;
using Bss.Notifications.Jobs;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bss.Notifications;

/// <summary>
/// Notifications and email (G5). G5-C2: the email outbox (<see cref="IEmailOutbox"/>), its dispatcher and cleanup
/// jobs, unsubscribe links, and the default email settings (G5-C3 replaces them). The tables live in CoreDbContext
/// (Bss.Dal registers INotificationsDbContext as the same scoped instance).
/// </summary>
public class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDataProtection();

        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddScoped<EmailDispatcher>();
        services.AddSingleton<IUnsubscribeLinks, UnsubscribeLinks>();

        // G5-C3 replaces it with the parents' stored settings.
        services.TryAddScoped<IEmailPreferences, AllowAllEmailPreferences>();

        services.AddScoped<EmailDispatchJob>();
        services.AddScoped<EmailOutboxCleanupJob>();
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
