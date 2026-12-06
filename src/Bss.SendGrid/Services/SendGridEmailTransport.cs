using Bss.Infrastructure.Email.Abstractions;
using Bss.SendGrid.Configurations;
using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Bss.SendGrid.Services;

/// <summary>
/// <c>Email:Mode=SendGrid</c>: plain text and HTML in one message (<c>MailHelper.CreateSingleEmail</c>, no dynamic
/// template), from <c>SendGrid:FromEmail</c> / <c>FromName</c>. Called only by the guarded <c>IEmailSender</c>.
/// The SDK doesn't throw on 4xx or 5xx, so any answer that isn't 2xx throws <see cref="EmailTransportException"/>
/// (status code only): a 401 (the local placeholder key), 403 or 429 is a failure the outbox retries, never "sent".
/// </summary>
internal sealed class SendGridEmailTransport(ISendGridClient client, IOptions<SendGridConfiguration> options) : IEmailTransport
{
    public EmailMode Mode => EmailMode.SendGrid;

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var config = options.Value;
        var from = new EmailAddress(config.FromEmail, config.FromName);
        var to = new EmailAddress(message.To);
        var mail = MailHelper.CreateSingleEmail(from, to, message.Subject, message.Text, message.Html);

        // No click tracking (SendGrid would rewrite every link, unsubscribe and reset links included, through its own
        // domain) and no open-tracking pixel.
        mail.SetClickTracking(false, false);
        mail.SetOpenTracking(false);

        var response = await client.SendEmailAsync(mail, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new EmailTransportException("SendGrid", (int)response.StatusCode);
        }
    }
}
