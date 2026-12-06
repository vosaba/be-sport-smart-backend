using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Jobs;

/// <summary>
/// Durable, daily: deletes notifications older than <c>Notifications:KeepDays</c> (180). Each athlete's newest
/// MeasureAgain item stays, whatever its age: it is what keeps <see cref="MeasureAgainJob"/> from reminding about the
/// same height again (one row per athlete at most; it is outside GetNotifications' 90 days anyway).
/// </summary>
[Job(nameof(NotificationCleanupJob))]
public sealed class NotificationCleanupJob(
    INotificationsDbContext db,
    IOptions<NotificationsConfiguration> options,
    TimeProvider timeProvider,
    ILogger<NotificationCleanupJob> logger) : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.Value.KeepDays);
        var deleted = await db.Notifications
            .Where(x => x.CreatedAt < before
                && (x.Type != NotificationType.MeasureAgain
                    || db.Notifications.Any(newer => newer.AthleteId == x.AthleteId
                        && newer.Type == NotificationType.MeasureAgain
                        && newer.CreatedAt > x.CreatedAt)))
            .ExecuteDeleteAsync(cancellationToken);

        logger.LogInformation("Notification cleanup: {Count} old notifications deleted.", deleted);
    }
}
