using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Bss.Infrastructure.Email.Transports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Email;

/// <summary>
/// The one <see cref="IEmailSender"/>: the recipient guard (<see cref="EmailRecipientPolicy"/>) in front of the
/// transport picked by <c>Email:Mode</c>. A blocked recipient returns <see cref="EmailSendResult.NotAllowed"/>
/// without calling the transport, and leaves only a redacted marker in the pickup folder (no address, no content).
/// Logs carry the template, the category and the recipient's domain: never the address, a name or a link.
/// </summary>
internal sealed class GuardedEmailSender(
    EmailRecipientPolicy policy,
    IEnumerable<IEmailTransport> transports,
    IOptions<EmailConfiguration> options,
    TimeProvider timeProvider,
    ILogger<GuardedEmailSender> logger) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        EmailMessageRules.Validate(message);

        var check = policy.Check(message.To);
        if (!check.Allowed)
        {
            logger.LogInformation(
                "Email {Template} ({Category}) not sent: recipient not allowed (domain {Domain}).",
                message.Template, message.Category, check.Domain);

            var pickupDirectory = options.Value.PickupDirectory;
            if (!string.IsNullOrWhiteSpace(pickupDirectory))
            {
                PickupFolder.WriteBlockedMarker(pickupDirectory, message, timeProvider.GetUtcNow());
            }

            return EmailSendResult.NotAllowed;
        }

        var mode = options.Value.Mode;
        var transport = transports.LastOrDefault(x => x.Mode == mode)
            ?? throw new InvalidOperationException($"No email transport is registered for Email:Mode {mode}.");

        // The transport gets the address the guard parsed and checked, never the raw value.
        await transport.SendAsync(message with { To = check.Address! }, ct);

        logger.LogInformation(
            "Email {Template} ({Category}) handed to {Mode} (domain {Domain}).",
            message.Template, message.Category, mode, check.Domain);

        return EmailSendResult.Sent;
    }
}

/// <summary>Checks every message before the guard looks at it.</summary>
internal static class EmailMessageRules
{
    public static void Validate(EmailMessage message)
    {
        if (!EmailTemplateNames.IsValid(message.Template))
        {
            throw new ArgumentException("The message's template name is missing or invalid.", nameof(message));
        }

        if (string.IsNullOrWhiteSpace(message.Subject) || message.Subject.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"Email {message.Template}: the subject is empty or holds a line break or control character.", nameof(message));
        }

        if (string.IsNullOrEmpty(message.Html) || string.IsNullOrEmpty(message.Text))
        {
            throw new ArgumentException($"Email {message.Template}: both the HTML and the text part are needed.", nameof(message));
        }
    }
}

/// <summary>Template names: lower-case words joined by hyphens (also used in pickup file names).</summary>
public static class EmailTemplateNames
{
    public static bool IsValid(string? name)
        => !string.IsNullOrEmpty(name)
            && name.Length <= 64
            && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            && !name.StartsWith('-') && !name.EndsWith('-') && !name.Contains("--");
}
