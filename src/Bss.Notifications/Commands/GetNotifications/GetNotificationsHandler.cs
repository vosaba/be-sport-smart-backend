using Bss.Infrastructure.Identity.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Commands.GetNotifications;

/// <summary>
/// The signed-in parent's notifications for the bell (G5-C4's server source): newest first, the last 90 days, at most
/// 50. A category whose in-app setting is off now is left out, so turning the switch off removes its items (and their
/// badge count) at once; turning it back on brings them back.
/// </summary>
[Authorize(Roles = "User")]
public class GetNotificationsHandler(
    INotificationsDbContext db,
    IUserContext userContext,
    NotificationSettings settings,
    IOptions<NotificationsConfiguration> options,
    TimeProvider timeProvider)
{
    public async Task<GetNotificationsResponse> Handle(GetNotificationsRequest _)
    {
        var parentUserId = userContext.UserId;
        var config = options.Value;
        var since = timeProvider.GetUtcNow().UtcDateTime.AddDays(-config.ListDays);
        var hidden = await settings.HiddenInAppAsync(parentUserId, CancellationToken.None);

        var rows = await db.Notifications
            .AsNoTracking()
            .Where(x => x.ParentUserId == parentUserId && x.CreatedAt >= since && !hidden.Contains(x.Category))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.DedupKey)
            .Take(config.ListMax)
            .ToListAsync();

        var items = rows.Select(x => new NotificationDto
        {
            Id = x.Id,
            Key = x.DedupKey,
            Type = x.Type.ToString(),
            Kind = x.Type.Kind(),
            Category = x.Category.ToString(),
            AthleteId = x.AthleteId,
            CreatedAt = x.CreatedAt,
            Read = x.ReadAt != null,
            Data = NotificationWriter.ReadData(x.Data),
        }).ToArray();

        return new GetNotificationsResponse
        {
            UnreadCount = items.Count(x => !x.Read),
            Items = items,
        };
    }
}
