namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>Which transport <see cref="IEmailSender"/> hands allowed emails to (<c>Email:Mode</c>).</summary>
public enum EmailMode
{
    /// <summary>SendGrid (the default, so production keeps working). Locally the API key is a placeholder that fails.</summary>
    SendGrid,

    /// <summary>Writes each allowed email as a .eml file (mode 0600) to <c>Email:PickupDirectory</c>. Nothing leaves the machine.</summary>
    Pickup,

    /// <summary>Drops every allowed email. Nothing is written or sent.</summary>
    Off,
}

/// <summary>
/// Delivers an email the guard has allowed. <b>Only <see cref="IEmailSender"/> may call a transport</b>: never
/// register one as <see cref="IEmailSender"/> and never take one as a dependency (a test checks every type).
/// Throws <see cref="EmailTransportException"/> (or any other exception) when delivery fails.
/// </summary>
public interface IEmailTransport
{
    EmailMode Mode { get; }

    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>
/// A transport did not deliver (e.g. SendGrid answered 401, 403, 429 or 5xx). Carries the status code only: no
/// address, no response body. The outbox retries it.
/// </summary>
public sealed class EmailTransportException(string transport, int? statusCode)
    : Exception($"{transport} did not accept the email{(statusCode is { } code ? $" (HTTP {code})" : string.Empty)}.")
{
    public string Transport { get; } = transport;

    public int? StatusCode { get; } = statusCode;
}
