using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Bss.Infrastructure.Email.Rendering;
using Bss.Infrastructure.Email.Transports;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Email;

/// <summary>
/// Email (G5-C2): the one <see cref="IEmailSender"/> (the recipient guard in front of the transport chosen by
/// <c>Email:Mode</c>), the Pickup and Off transports (SendGrid's is in Bss.SendGrid), and the renderer with the shared
/// layout. The outbox and its dispatcher are in Bss.Notifications.
/// </summary>
internal class Module
{
    public void ConfigureServices(IServiceCollection services) => services.AddEmailSender();

    public void Configure(
        IApplicationBuilder app,
        EmailRecipientPolicy policy,
        IOptions<EmailConfiguration> options,
        IHostEnvironment environment,
        IEmailRenderer renderer,
        ILoggerFactory loggerFactory)
        => EmailStartup.Check(policy, options.Value, environment.EnvironmentName, renderer, loggerFactory.CreateLogger("Bss.Infrastructure.Email"));
}

public static class EmailServiceCollectionExtensions
{
    /// <summary>The guarded sender, the Pickup and Off transports, and the renderer (the app's Email module calls it).</summary>
    public static IServiceCollection AddEmailSender(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        // The guard's rules, decided once from the configuration and the environment name.
        services.AddSingleton(sp => EmailRecipientPolicy.Create(
            sp.GetRequiredService<IOptions<EmailConfiguration>>().Value,
            sp.GetRequiredService<IHostEnvironment>().EnvironmentName));

        // The only IEmailSender. Transports are registered as IEmailTransport only, and only the sender takes them.
        services.AddScoped<IEmailSender, GuardedEmailSender>();
        services.AddSingleton<IEmailTransport, PickupEmailTransport>();
        services.AddSingleton<IEmailTransport, NullEmailTransport>();

        services.AddSingleton<EmailTemplateStore>();
        services.AddSingleton<IEmailRenderer, EmailRenderer>();
        return services;
    }
}

/// <summary>What the app checks and logs about email once, at startup.</summary>
public static class EmailStartup
{
    public static void Check(
        EmailRecipientPolicy policy,
        EmailConfiguration config,
        string environmentName,
        IEmailRenderer renderer,
        ILogger logger)
    {
        if (config.Mode == EmailMode.Pickup && string.IsNullOrWhiteSpace(config.PickupDirectory))
        {
            throw new InvalidOperationException("Email:Mode is Pickup, but Email:PickupDirectory is not set.");
        }

        if (policy.RestrictionOffIgnored)
        {
            logger.LogWarning(
                "Email:RestrictRecipients=false is ignored: the environment is {Environment}, not Production. " +
                "Recipients stay restricted to the allow-list.",
                environmentName);
        }

        if (policy.IgnoredEntries > 0)
        {
            logger.LogWarning(
                "Email:RecipientAllowList: {Count} entries ignored (not one plain address, or a domain pattern for a domain " +
                "that isn't reserved for tests).",
                policy.IgnoredEntries);
        }

        if (policy.Restricted)
        {
            logger.LogInformation(
                "Email: mode {Mode}; recipients restricted to an allow-list of {Count} entries{Empty}.",
                config.Mode, policy.AllowListSize, policy.AllowListSize == 0 ? " (nothing is sent)" : string.Empty);
        }
        else
        {
            logger.LogWarning(
                "Email: mode {Mode}; recipients NOT restricted (environment Production and Email:RestrictRecipients=false).",
                config.Mode);
        }

        // Loads and checks every registered template now, so a broken one stops the start, not a send.
        logger.LogInformation("Email: {Count} templates registered.", renderer.Templates.Count);
    }
}
