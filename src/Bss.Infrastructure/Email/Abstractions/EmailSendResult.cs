namespace Bss.Infrastructure.Email.Abstractions;

public enum EmailSendStatus
{
    /// <summary>Handed to the transport, which accepted it.</summary>
    Sent,

    /// <summary>Not sent, on purpose (see <see cref="EmailSendResult.Reason"/>); the transport was not called.</summary>
    Skipped,
}

/// <summary>What <see cref="IEmailSender"/> did. A blocked recipient is a result, not an exception.</summary>
public sealed record EmailSendResult(EmailSendStatus Status, string? Reason)
{
    /// <summary>Skip reason: the recipient is not on the allow-list (or is not exactly one valid address).</summary>
    public const string NotAllowedReason = "NotAllowed";

    public static EmailSendResult Sent { get; } = new(EmailSendStatus.Sent, null);

    public static EmailSendResult NotAllowed { get; } = new(EmailSendStatus.Skipped, NotAllowedReason);

    public bool IsSent => Status == EmailSendStatus.Sent;
}
