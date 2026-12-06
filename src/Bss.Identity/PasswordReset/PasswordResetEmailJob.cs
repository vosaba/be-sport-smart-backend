using Bss.Identity.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Identity.PasswordReset;

/// <summary>
/// The durable job behind <c>RequestPasswordReset</c> (G6-C1). Runs on the durable job server with one argument, the
/// protected normalized address (<see cref="PasswordResetJobArgument"/>):
/// <list type="number">
/// <item>expired or unreadable argument: stop;</item>
/// <item>no account with that address: stop; more than one (sign-up allows a user name different from the email, so
/// two accounts can share one): send nothing, log the count only;</item>
/// <item>more than <see cref="PasswordResetConfiguration.MaxEmailsPerAddressPerHour"/> for the address in the hour:
/// stop silently;</item>
/// <item>otherwise a reset token (Identity's Data Protection token, bound to the security stamp) and the
/// <c>password-reset</c> email, sent <b>directly through <see cref="IEmailSender"/></b>, never through the outbox,
/// so the token is never stored.</item>
/// </list>
/// <see cref="EmailSendStatus.Sent"/> ends the job; Skipped/NotAllowed (the recipient guard) ends it quietly, without a
/// retry; a transport failure throws and the durable server retries (G5-C1).
/// Logs never carry the address, the user id, the token or the link.
/// </summary>
public sealed class PasswordResetEmailJob(
    PasswordResetJobArgument argument,
    PasswordResetThrottle throttle,
    UserManager<ApplicationUser> users,
    IEmailRenderer renderer,
    IEmailSender sender,
    IOptions<FrontendConfiguration> frontend,
    ILogger<PasswordResetEmailJob> logger)
{
    public async Task SendAsync(string protectedEmail, CancellationToken ct)
    {
        if (!argument.TryUnprotect(protectedEmail, out var normalizedEmail))
        {
            logger.LogInformation("Password reset: the request expired before the job ran; nothing sent.");
            return;
        }

        var matches = await users.Users
            .Where(x => x.NormalizedEmail == normalizedEmail)
            .Select(x => x.Id)
            .Take(10)
            .ToListAsync(ct);

        if (matches.Count == 0)
        {
            logger.LogInformation("Password reset: no account for the address; nothing sent.");
            return;
        }

        if (matches.Count > 1)
        {
            logger.LogWarning("Password reset: {Count} accounts share the address; nothing sent.", matches.Count);
            return;
        }

        var user = await users.FindByIdAsync(matches[0].ToString());
        if (user?.Email is not { Length: > 0 } address)
        {
            logger.LogInformation("Password reset: the account is gone; nothing sent.");
            return;
        }

        if (!throttle.TryAcquire(normalizedEmail, out var slot))
        {
            logger.LogInformation("Password reset: hourly limit for the address reached; nothing sent.");
            return;
        }

        try
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var link = PasswordResetEmail.Link(frontend.Value.BaseUrl, user.Id, token);
            var email = renderer.Render(PasswordResetEmail.TemplateName, PasswordResetEmail.Model(link));

            var result = await sender.SendAsync(EmailMessage.From(email, address), ct);
            if (!result.IsSent)
            {
                // The guard already logged the template and the recipient's domain. No retry: it would be refused again.
                logger.LogInformation("Password reset: email not sent ({Reason}).", result.Reason);
            }
        }
        catch
        {
            // Not handed over: the retry (or a new request) may use the slot.
            throttle.Release(normalizedEmail, slot);
            throw;
        }
    }
}
