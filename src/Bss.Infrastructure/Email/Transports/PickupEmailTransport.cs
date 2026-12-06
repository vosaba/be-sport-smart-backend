using System.Security.Cryptography;
using System.Text;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Email.Transports;

/// <summary>
/// <c>Email:Mode=Pickup</c>: writes each allowed email to <c>Email:PickupDirectory</c> as
/// <c>&lt;utc&gt;-&lt;template&gt;.eml</c> (multipart: text and HTML, UTF-8, mode 0600). Nothing leaves the machine.
/// Read them with <c>docker compose exec -T api ls -t /tmp/bss-mail</c>.
/// </summary>
internal sealed class PickupEmailTransport(IOptions<EmailConfiguration> options, TimeProvider timeProvider) : IEmailTransport
{
    public const string FromAddress = "no-reply@pickup.invalid";

    public EmailMode Mode => EmailMode.Pickup;

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var directory = options.Value.PickupDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("Email:Mode is Pickup, but Email:PickupDirectory is not set.");
        }

        var now = timeProvider.GetUtcNow();
        PickupFolder.Write(directory, message.Template, now, ToEml(message, now));
        return Task.CompletedTask;
    }

    /// <summary>A MIME message (multipart/alternative: text, then HTML), 8-bit UTF-8 so it reads as is.</summary>
    internal static string ToEml(EmailMessage message, DateTimeOffset now)
    {
        var boundary = "bss-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var eml = new StringBuilder();

        void Line(string text = "") => eml.Append(text).Append("\r\n");

        Line($"From: Be Sport Smart <{FromAddress}>");
        Line($"To: {message.To}");
        Line($"Subject: {EncodeHeader(message.Subject)}");
        Line($"Date: {now:r}");
        Line($"Message-ID: <{Guid.NewGuid():N}@pickup.invalid>");
        Line($"X-Bss-Template: {message.Template}");
        Line($"X-Bss-Category: {message.Category}");
        Line("MIME-Version: 1.0");
        Line($"Content-Type: multipart/alternative; boundary=\"{boundary}\"");
        Line();
        Line($"--{boundary}");
        Line("Content-Type: text/plain; charset=utf-8");
        Line("Content-Transfer-Encoding: 8bit");
        Line();
        Line(NormalizeNewLines(message.Text));
        Line($"--{boundary}");
        Line("Content-Type: text/html; charset=utf-8");
        Line("Content-Transfer-Encoding: 8bit");
        Line();
        Line(NormalizeNewLines(message.Html));
        Line($"--{boundary}--");

        return eml.ToString();
    }

    /// <summary>RFC 2047 for a subject that isn't plain ASCII.</summary>
    private static string EncodeHeader(string value)
        => value.All(c => c is >= ' ' and <= '~')
            ? value
            : $"=?utf-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}?=";

    private static string NormalizeNewLines(string value)
        => value.Replace("\r\n", "\n").Replace("\n", "\r\n");
}
