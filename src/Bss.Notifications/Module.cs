using Bss.Athletes.Abstractions;
using Bss.Infrastructure.Commands;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Emails;
using Bss.Notifications.Jobs;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bss.Notifications;

/// <summary>
/// Notifications and email (G5). G5-C2: the email outbox (<see cref="IEmailOutbox"/>), its dispatcher and cleanup
/// jobs, unsubscribe links. G5-C3: in-app notifications (<see cref="INotificationWriter"/>), the parents' settings
/// (also the dispatcher's <see cref="IEmailPreferences"/>), "time to measure again" (<see cref="MeasureAgainJob"/>,
/// email <c>measure-again</c>), the notification cleanup, the commands under /api/v1/notifications/ and the
/// "notifications" section of the account data. The tables live in CoreDbContext (Bss.Dal registers
/// INotificationsDbContext as the same scoped instance).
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

        services.AddScoped<NotificationSettings>();
        services.AddScoped<IEmailPreferences>(sp => sp.GetRequiredService<NotificationSettings>());
        services.AddScoped<INotificationWriter, NotificationWriter>();
        services.AddScoped<MeasureAgainScan>();
        services.AddScoped<IAccountDataContributor, NotificationsAccountDataContributor>();
        services.AddMeasureAgainEmail();

        services.AddScoped<EmailDispatchJob>();
        services.AddScoped<EmailOutboxCleanupJob>();
        services.AddScoped<MeasureAgainJob>();
        services.AddScoped<NotificationCleanupJob>();

        services.AddCommands<Module>(nameof(Notifications));
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
