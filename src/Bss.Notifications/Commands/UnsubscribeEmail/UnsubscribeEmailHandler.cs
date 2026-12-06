using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Bss.Notifications.Commands.UnsubscribeEmail;

/// <summary>
/// The unsubscribe link of a notification email (README decision 7), without signing in: turns the token's category
/// email off for the token's parent and answers the category. Doing it twice answers the same. A tampered, expired
/// (180 days) or malformed token, or one whose account no longer exists: 400 <c>UnsubscribeLinkInvalid</c>. 10 requests
/// a minute per client address (<c>unsubscribe</c>). Neither the token nor the address is logged.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Unsubscribe)]
public class UnsubscribeEmailHandler(
    IUnsubscribeLinks links,
    IUserDirectory users,
    NotificationSettings settings,
    ILogger<UnsubscribeEmailHandler> logger)
{
    [ProducesResponseType(typeof(UnsubscribeEmailResponse), 200)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(429)]
    public async Task<UnsubscribeEmailResponse> Handle(UnsubscribeEmailRequest request)
    {
        if (!links.TryReadToken(request.Token, out var parentUserId, out var emailCategory)
            || NotificationSettings.ToNotificationCategory(emailCategory) is not { } category)
        {
            throw LinkInvalid();
        }

        // No settings row for an account that is gone (it would outlive the account's deletion).
        var exists = (await users.GetEmailsAsync([parentUserId], CancellationToken.None)).ContainsKey(parentUserId);
        if (!exists)
        {
            throw LinkInvalid();
        }

        await settings.UpdateAsync(parentUserId, [(category, null, false)], CancellationToken.None);
        logger.LogInformation("Unsubscribe: user {UserId} turned {Category} emails off.", parentUserId, category);

        return new UnsubscribeEmailResponse { Category = category.ToString() };
    }

    private static OperationException LinkInvalid()
        => new("This unsubscribe link has expired or isn't valid.", NotificationErrorCodes.UnsubscribeLinkInvalid);
}
