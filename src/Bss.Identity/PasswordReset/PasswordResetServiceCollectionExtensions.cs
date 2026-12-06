using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Bss.Identity.PasswordReset;

internal static class PasswordResetServiceCollectionExtensions
{
    /// <summary>
    /// Password reset (G6-C1). Needs <c>AddDefaultTokenProviders()</c> on the Identity builder: reset tokens are
    /// Identity's Data Protection tokens, bound to the user's security stamp, so a successful reset (which changes the
    /// stamp) makes the link single-use and kills every older link. Nothing new is stored.
    /// </summary>
    public static IServiceCollection AddPasswordReset(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        // Every Data Protection token of Identity gets this lifespan; the app issues no other kind today.
        services.AddOptions<DataProtectionTokenProviderOptions>()
            .Configure<IOptions<PasswordResetConfiguration>>((options, config) => options.TokenLifespan = config.Value.TokenLifespan);

        services.AddSingleton<PasswordResetJobArgument>();
        services.AddSingleton<PasswordResetThrottle>();
        services.AddScoped<PasswordResetEmailJob>();
        services.AddPasswordResetTemplate();

        return services;
    }
}
