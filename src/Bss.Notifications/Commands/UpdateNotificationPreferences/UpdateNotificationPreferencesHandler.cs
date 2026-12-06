using Bss.Infrastructure.Identity.Abstractions;
using Bss.Notifications.Commands.GetNotificationPreferences;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Authorization;

namespace Bss.Notifications.Commands.UpdateNotificationPreferences;

/// <summary>
/// Changes the signed-in parent's notification settings and answers all four. Only what is sent changes. An email
/// turned off here is not sent even if it was already queued (the dispatcher checks at send time); an in-app switch
/// turned off hides that category in GetNotifications at once.
/// </summary>
[Authorize(Roles = "User")]
public class UpdateNotificationPreferencesHandler(NotificationSettings settings, IUserContext userContext)
{
    public async Task<NotificationPreferencesDto> Handle(UpdateNotificationPreferencesRequest request)
    {
        var changes = new List<(NotificationCategory, bool?, bool?)>();
        if (request.CombineDay is { } combineDay)
        {
            changes.Add((NotificationCategory.CombineDay, combineDay.InApp, combineDay.Email));
        }

        if (request.MeasureAgain is { } measureAgain)
        {
            changes.Add((NotificationCategory.MeasureAgain, measureAgain.InApp, measureAgain.Email));
        }

        var parentUserId = userContext.UserId;
        var preference = changes.Any(x => x.Item2.HasValue || x.Item3.HasValue)
            ? await settings.UpdateAsync(parentUserId, changes, CancellationToken.None)
            : await settings.GetAsync(parentUserId, CancellationToken.None);

        return NotificationPreferencesDto.From(preference);
    }
}
