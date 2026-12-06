namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// The one way to send an email (G5-C2, 01-base B0.2). It is the recipient guard in front of every transport:
/// unless the environment is Production <b>and</b> <c>Email:RestrictRecipients</c> is false, only recipients on
/// <c>Email:RecipientAllowList</c> are sent; anything else returns <see cref="EmailSendResult.NotAllowed"/> and no
/// transport is called. A transport failure (e.g. a non-2xx answer from SendGrid) throws
/// <see cref="EmailTransportException"/>: it is never reported as sent.
/// <para>
/// Transports (<see cref="IEmailTransport"/>) are never registered as this interface, and no other code takes a
/// transport, so no code path can reach one past the guard (a test checks every type in the app).
/// </para>
/// </summary>
public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default);
}
