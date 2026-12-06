using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Bss.Identity.PasswordReset;

/// <summary>
/// The queued reset job's only argument: the normalized email address, protected with a time-limited Data Protection
/// protector (purpose <see cref="Purpose"/>), so no address is readable in the durable job tables or the dashboard.
/// It expires with the reset link's lifespan: a job that runs later than that sends nothing.
/// </summary>
public sealed class PasswordResetJobArgument(IDataProtectionProvider dataProtection, IOptions<PasswordResetConfiguration> options)
{
    public const string Purpose = "Bss.Identity.PasswordResetJob.v1";

    private readonly ITimeLimitedDataProtector _protector = dataProtection.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    /// <summary>Protects a normalized address until now + the token lifespan (or <paramref name="expiresAt"/>, for tests).</summary>
    public string Protect(string normalizedEmail, DateTimeOffset? expiresAt = null)
        => _protector.Protect(normalizedEmail, expiresAt ?? DateTimeOffset.UtcNow.Add(options.Value.TokenLifespan));

    /// <summary>False when the value is malformed, from another key ring or expired.</summary>
    public bool TryUnprotect(string? value, out string normalizedEmail)
    {
        normalizedEmail = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096)
        {
            return false;
        }

        try
        {
            normalizedEmail = _protector.Unprotect(value, out _);
            return normalizedEmail.Length > 0;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
