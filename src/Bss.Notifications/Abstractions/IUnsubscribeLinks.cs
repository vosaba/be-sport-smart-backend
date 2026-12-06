using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Notifications.Abstractions;

/// <summary>
/// Unsubscribe links for parent notification emails (README decision 7; G5-C3 adds the <c>UnsubscribeEmail</c>
/// command that reads them). The token is a time-limited Data Protection payload <c>userId|category</c> (purpose
/// <c>Bss.Notifications.Unsubscribe.v1</c>, 180 days); the link is <c>{Frontend:BaseUrl}/unsubscribe#t=&lt;token&gt;</c>,
/// so the token stays out of server logs. Never log a token or a link.
/// </summary>
public interface IUnsubscribeLinks
{
    /// <summary>The link for the footer of a CombineDay or MeasureAgain email.</summary>
    string CreateUrl(Guid parentUserId, EmailCategory category);

    /// <summary>
    /// A token for <paramref name="parentUserId"/> and <paramref name="category"/>; it expires after 180 days, or at
    /// <paramref name="expiresAt"/> (tests protect one with an expiry in the past: the protector reads the system clock).
    /// </summary>
    string CreateToken(Guid parentUserId, EmailCategory category, DateTimeOffset? expiresAt = null);

    /// <summary>False for a tampered, expired or malformed token.</summary>
    bool TryReadToken(string? token, out Guid parentUserId, out EmailCategory category);
}
