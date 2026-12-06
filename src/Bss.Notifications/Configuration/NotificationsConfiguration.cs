using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Notifications.Configuration;

/// <summary>Section <c>Notifications</c> (G5-C3). The re-measure interval is <c>Athletes:RemeasureAfterDays</c>.</summary>
[Configuration]
public class NotificationsConfiguration
{
    /// <summary>GetNotifications returns the items of the last this many days.</summary>
    public int ListDays { get; set; } = 90;

    /// <summary>GetNotifications returns at most this many items.</summary>
    public int ListMax { get; set; } = 50;

    /// <summary>The most ids and keys one MarkNotificationsRead call may carry.</summary>
    public int MarkReadMax { get; set; } = 200;

    /// <summary>
    /// NotificationCleanupJob deletes items older than this, except each athlete's newest "time to measure again" item,
    /// which keeps that height from being reminded about twice.
    /// </summary>
    public int KeepDays { get; set; } = 180;
}
