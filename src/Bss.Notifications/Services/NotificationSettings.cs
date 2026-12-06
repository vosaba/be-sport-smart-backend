using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;

namespace Bss.Notifications.Services;

/// <summary>
/// The parents' stored notification settings (G5-C3). Without a row the defaults hold
/// (<see cref="NotificationPreference.Defaults"/>). Also the app's <see cref="IEmailPreferences"/>: the dispatcher asks
/// it at send time, so an email turned off after it was queued is skipped (PreferenceOff).
/// </summary>
public sealed class NotificationSettings(INotificationsDbContext db, TimeProvider timeProvider) : IEmailPreferences
{
    /// <summary>The parent's settings (a tracked row, or the defaults when there is none).</summary>
    public async Task<NotificationPreference> GetAsync(Guid parentUserId, CancellationToken ct)
        => await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(x => x.ParentUserId == parentUserId, ct)
            ?? NotificationPreference.Defaults(parentUserId);

    /// <summary>The categories whose in-app setting is off now (GetNotifications leaves them out).</summary>
    public async Task<IReadOnlyList<NotificationCategory>> HiddenInAppAsync(Guid parentUserId, CancellationToken ct)
    {
        var settings = await GetAsync(parentUserId, ct);
        return Enum.GetValues<NotificationCategory>().Where(x => !settings.InApp(x)).ToList();
    }

    /// <summary>
    /// Changes the given settings (null keeps a value), creating the row the first time, and saves (with whatever else is
    /// staged on the shared context). Two first saves at once: the second finds the row and saves again.
    /// </summary>
    public async Task<NotificationPreference> UpdateAsync(
        Guid parentUserId,
        IReadOnlyList<(NotificationCategory Category, bool? InApp, bool? Email)> changes,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var row = await db.NotificationPreferences.AsTracking().SingleOrDefaultAsync(x => x.ParentUserId == parentUserId, ct);
            var isNew = row is null;
            row ??= new NotificationPreference(parentUserId);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            foreach (var (category, inApp, email) in changes)
            {
                row.Set(category, inApp, email, now);
            }

            if (isNew)
            {
                db.Push(row);
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return row;
            }
            catch (DbUpdateException) when (isNew && attempt == 1)
            {
                // Another request created the row first: start again from it.
                db.ClearTracked();
            }
        }
    }

    public async Task<bool> AllowsEmailAsync(Guid parentUserId, EmailCategory category, CancellationToken ct)
    {
        if (ToNotificationCategory(category) is not { } notificationCategory)
        {
            // Staff and account emails don't follow the parents' settings.
            return true;
        }

        return (await GetAsync(parentUserId, ct)).Email(notificationCategory);
    }

    public static NotificationCategory? ToNotificationCategory(EmailCategory category) => category switch
    {
        EmailCategory.CombineDay => NotificationCategory.CombineDay,
        EmailCategory.MeasureAgain => NotificationCategory.MeasureAgain,
        _ => null,
    };
}
