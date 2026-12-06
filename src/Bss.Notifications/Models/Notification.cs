namespace Bss.Notifications.Models;

/// <summary>
/// One in-app notification: one per athlete per event (G5-C3). Written only by <c>INotificationWriter</c>, always,
/// whatever the parent's in-app setting: it is also the dedupe anchor of the event (its <see cref="DedupKey"/> is
/// unique), and <c>GetNotifications</c> leaves out a category whose in-app setting is off at read time.
/// <see cref="Data"/> holds ids, dates and place only, as strings: never a name, an email address or a phone number.
/// Deleting the athlete deletes its notifications (FK, cascade).
/// </summary>
public class Notification
{
    // For EF Core.
    private Notification()
    {
    }

    internal Notification(Guid parentUserId, Guid athleteId, NotificationType type, string data, string dedupKey, DateTime now)
    {
        Id = Guid.NewGuid();
        ParentUserId = parentUserId;
        AthleteId = athleteId;
        Type = type;
        Category = type.Category();
        Data = data;
        DedupKey = dedupKey;
        CreatedAt = StoredTime(now);
    }

    public Guid Id { get; private set; }

    public Guid ParentUserId { get; private set; }

    public Guid AthleteId { get; private set; }

    public NotificationType Type { get; private set; }

    /// <summary>From <see cref="Type"/>; the settings work per category.</summary>
    public NotificationCategory Category { get; private set; }

    /// <summary>JSON object of string values (ids, dates as YYYY-MM-DD, place). See <c>NotificationDataKeys</c>.</summary>
    public string Data { get; private set; } = "{}";

    /// <summary>Unique. Ids and dates only, e.g. <c>measure-again:{athleteId}:{yyyy-MM-dd}</c>; returned as the item's key.</summary>
    public string DedupKey { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public DateTime? ReadAt { get; private set; }

    // Postgres keeps microseconds; .NET 100 ns.
    internal static DateTime StoredTime(DateTime value) => new(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
}

/// <summary>What happened. Stored and returned by name (<c>"MeasureAgain"</c>).</summary>
public enum NotificationType
{
    CombineDayRequested,
    CombineDayConfirmed,
    CombineDayMoved,
    CombineDayCancelled,
    CombineDayReminder,
    CombineDayResultsIn,
    MeasureAgain,
}

/// <summary>The settings' categories (in app and email for each).</summary>
public enum NotificationCategory
{
    CombineDay,
    MeasureAgain,
}

public static class NotificationTypes
{
    public static readonly IReadOnlyList<NotificationType> All = Enum.GetValues<NotificationType>();

    public static NotificationCategory Category(this NotificationType type)
        => type == NotificationType.MeasureAgain ? NotificationCategory.MeasureAgain : NotificationCategory.CombineDay;

    /// <summary>The frontend's <c>NotificationKind</c> (G1-C7 <c>types.ts</c>): the type's name in lower camel case.</summary>
    public static string Kind(this NotificationType type)
    {
        var name = type.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
