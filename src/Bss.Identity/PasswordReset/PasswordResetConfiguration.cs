using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Identity.PasswordReset;

/// <summary>Section <c>PasswordReset</c> (G6-C1). The defaults are the scope's; tests shorten the lifespan.</summary>
[Configuration]
public class PasswordResetConfiguration
{
    /// <summary>
    /// How long a reset link works (Identity's <c>DataProtectionTokenProviderOptions.TokenLifespan</c>). Default 1 hour.
    /// The same lifespan bounds the protected address in the queued job.
    /// </summary>
    public TimeSpan TokenLifespan { get; set; } = TimeSpan.FromHours(1);

    /// <summary>At most this many reset emails per address per hour (in memory, per app instance). Default 3.</summary>
    public int MaxEmailsPerAddressPerHour { get; set; } = 3;
}
