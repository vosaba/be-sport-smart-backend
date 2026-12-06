namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// Email addresses of accounts, by user id (implemented in Bss.Identity). Used at send time, so an address is never
/// stored with an email that waits in the outbox. Never log what it returns.
/// </summary>
public interface IUserDirectory
{
    /// <summary>The address of each user that has one; users without an address (or unknown ids) are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
