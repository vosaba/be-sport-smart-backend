using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Infrastructure.Email.Transports;

/// <summary><c>Email:Mode=Off</c>: drops every email the guard allowed. Nothing is written or sent.</summary>
internal sealed class NullEmailTransport : IEmailTransport
{
    public EmailMode Mode => EmailMode.Off;

    public Task SendAsync(EmailMessage message, CancellationToken ct) => Task.CompletedTask;
}
