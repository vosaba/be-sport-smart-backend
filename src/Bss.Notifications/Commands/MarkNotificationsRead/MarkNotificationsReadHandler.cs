using System.Globalization;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Commands.MarkNotificationsRead;

/// <summary>
/// Marks the signed-in parent's items read, by id or key; with neither, every unread item in the categories shown in
/// the app now ("Mark all read"; items hidden by an in-app switch that is off stay as they are). Ids and keys of other
/// parents' items, and unknown ones, are ignored. Answers 204. At most 200 ids and keys together:
/// 400 <c>TooManyNotificationIds</c> (errorData <c>max</c>).
/// </summary>
[Authorize(Roles = "User")]
public class MarkNotificationsReadHandler(
    INotificationsDbContext db,
    IUserContext userContext,
    NotificationSettings settings,
    IOptions<NotificationsConfiguration> options,
    TimeProvider timeProvider)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    public async Task<IActionResult> Handle(MarkNotificationsReadRequest request)
    {
        var parentUserId = userContext.UserId;
        var ids = (request.Ids ?? []).Distinct().ToList();
        var keys = (request.Keys ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToList();

        var max = options.Value.MarkReadMax;
        if (ids.Count + keys.Count > max)
        {
            throw new OperationException(
                $"At most {max} notifications at a time.",
                NotificationErrorCodes.TooManyNotificationIds,
                new Dictionary<string, string> { ["max"] = max.ToString(CultureInfo.InvariantCulture) });
        }

        var unread = db.Notifications.Where(x => x.ParentUserId == parentUserId && x.ReadAt == null);
        if (ids.Count == 0 && keys.Count == 0)
        {
            var hidden = await settings.HiddenInAppAsync(parentUserId, CancellationToken.None);
            unread = unread.Where(x => !hidden.Contains(x.Category));
        }
        else
        {
            unread = unread.Where(x => ids.Contains(x.Id) || keys.Contains(x.DedupKey));
        }

        DateTime? now = Notification.StoredTime(timeProvider.GetUtcNow().UtcDateTime);
        await unread.ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now));

        return new NoContentResult();
    }
}
