using Bss.Infrastructure.Identity.Abstractions;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Authorization;

namespace Bss.Notifications.Commands.GetNotificationPreferences;

/// <summary>
/// The signed-in parent's notification settings; without stored settings the defaults (in app: both on; email: Combine
/// Day on, "time to measure again" off).
/// </summary>
[Authorize(Roles = "User")]
public class GetNotificationPreferencesHandler(NotificationSettings settings, IUserContext userContext)
{
    public async Task<NotificationPreferencesDto> Handle(GetNotificationPreferencesRequest _)
        => NotificationPreferencesDto.From(await settings.GetAsync(userContext.UserId, CancellationToken.None));
}
