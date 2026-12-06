namespace Bss.Notifications.Models;

/// <summary>
/// A parent's notification settings (G5-C3): in app and email, for Combine Day and "time to measure again". One row
/// per parent, written the first time they change a setting (or unsubscribe); without a row the defaults hold
/// (p02 option A: "In app: all · Email: Combine Day").
/// </summary>
public class NotificationPreference
{
    public const bool DefaultCombineDayInApp = true;
    public const bool DefaultCombineDayEmail = true;
    public const bool DefaultMeasureAgainInApp = true;
    public const bool DefaultMeasureAgainEmail = false;

    // For EF Core.
    private NotificationPreference()
    {
    }

    internal NotificationPreference(Guid parentUserId)
    {
        ParentUserId = parentUserId;
        CombineDayInApp = DefaultCombineDayInApp;
        CombineDayEmail = DefaultCombineDayEmail;
        MeasureAgainInApp = DefaultMeasureAgainInApp;
        MeasureAgainEmail = DefaultMeasureAgainEmail;
    }

    public Guid ParentUserId { get; private set; }

    public bool CombineDayInApp { get; private set; }

    public bool CombineDayEmail { get; private set; }

    public bool MeasureAgainInApp { get; private set; }

    public bool MeasureAgainEmail { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public bool InApp(NotificationCategory category)
        => category == NotificationCategory.CombineDay ? CombineDayInApp : MeasureAgainInApp;

    public bool Email(NotificationCategory category)
        => category == NotificationCategory.CombineDay ? CombineDayEmail : MeasureAgainEmail;

    /// <summary>Sets what is given (null keeps the value).</summary>
    internal void Set(NotificationCategory category, bool? inApp, bool? email, DateTime now)
    {
        if (category == NotificationCategory.CombineDay)
        {
            CombineDayInApp = inApp ?? CombineDayInApp;
            CombineDayEmail = email ?? CombineDayEmail;
        }
        else
        {
            MeasureAgainInApp = inApp ?? MeasureAgainInApp;
            MeasureAgainEmail = email ?? MeasureAgainEmail;
        }

        UpdatedAt = Notification.StoredTime(now);
    }

    /// <summary>The defaults, for a parent without a row (not tracked, never saved).</summary>
    public static NotificationPreference Defaults(Guid parentUserId) => new(parentUserId);
}
