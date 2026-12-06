using Bss.Athletes.Abstractions;
using Bss.Notifications.Data;
using Microsoft.EntityFrameworkCore;

namespace Bss.Notifications.Services;

/// <summary>
/// Section "notifications" of "download my data" and account deletion (G5-C3). Export: the settings (stored, or the
/// defaults with <c>changedAt</c> null) and every notification (type, athlete id, created, read). Delete: the settings
/// row, the notifications and the parent's outbox emails (sent, waiting or failed). Runs at the default order 0, before
/// the athletes section. Idempotent: a second run finds nothing.
/// </summary>
internal sealed class NotificationsAccountDataContributor(INotificationsDbContext db, NotificationSettings settings) : IAccountDataContributor
{
    public string Section => "notifications";

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct)
    {
        var preferences = await settings.GetAsync(userId, ct);
        var items = await db.Notifications
            .AsNoTracking()
            .Where(x => x.ParentUserId == userId)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new { x.Type, x.AthleteId, x.CreatedAt, x.ReadAt })
            .ToListAsync(ct);

        return new
        {
            settings = new
            {
                combineDay = new { inApp = preferences.CombineDayInApp, email = preferences.CombineDayEmail },
                measureAgain = new { inApp = preferences.MeasureAgainInApp, email = preferences.MeasureAgainEmail },
                changedAt = preferences.UpdatedAt == default ? (DateTime?)null : preferences.UpdatedAt,
            },
            items = items.Select(x => new
            {
                type = x.Type.ToString(),
                athleteId = x.AthleteId,
                createdAt = x.CreatedAt,
                read = x.ReadAt != null,
                readAt = x.ReadAt,
            }).ToArray(),
        };
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        await db.Notifications.Where(x => x.ParentUserId == userId).ExecuteDeleteAsync(ct);
        await db.NotificationPreferences.Where(x => x.ParentUserId == userId).ExecuteDeleteAsync(ct);
        await db.EmailOutboxItems.Where(x => x.ParentUserId == userId).ExecuteDeleteAsync(ct);

        // A parent email staged earlier in this deletion would otherwise be saved after the rows are gone.
        foreach (var staged in db.Staged<Models.EmailOutboxItem>().Where(x => x.ParentUserId == userId).ToList())
        {
            db.Delete(staged);
        }

        foreach (var staged in db.Staged<Models.Notification>().Where(x => x.ParentUserId == userId).ToList())
        {
            db.Delete(staged);
        }
    }
}
