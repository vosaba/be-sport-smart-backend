using System.Data.Common;
using Bss.Notifications.Models;

namespace Bss.Notifications.Abstractions;

/// <summary>
/// Adds in-app notifications and their parent email (G5-C3), for G5-C5 to C7 and <c>MeasureAgainJob</c>. Everything is
/// staged on the shared <c>CoreDbContext</c>: <b>nothing is saved until the caller saves</b> its own change, so the
/// change, its notifications and its email are saved together or not at all.
/// <list type="bullet">
/// <item>One <see cref="Notification"/> row per athlete, <b>always</b>, whatever the parent's in-app setting: the row is
/// also the event's dedupe anchor, and <c>GetNotifications</c> leaves out a category whose in-app setting is off at
/// read time (so the switch works at once, both ways).</item>
/// <item>One outbox email for the whole event, only when that category's email setting is on now (the dispatcher checks
/// again at send time). Staff emails don't go through here: use <see cref="IEmailOutbox.AddForStaff"/>, which ignores
/// the parents' settings.</item>
/// <item>Dedupe: a row whose key already exists (saved, or staged on this context) is not added again; the email is
/// added only when at least one row is new. Keys written by a request should be unique by construction (they hold the
/// id of the row the request creates); a job that races another run gets a unique violation on save: treat
/// <see cref="IsDuplicateKey"/> as "already done".</item>
/// <item>Data: a flat object of string values (or null) under the keys in <see cref="NotificationDataKeys"/>: ids,
/// dates (YYYY-MM-DD), times, the place. Never a name, an email address or a phone number (a value with '@' throws).
/// Pass DateOnly and Guid values as is (they become strings).</item>
/// <item>While the dev seed runs (<c>NotificationSuppression</c>) the rows are still added (they are the seed
/// accounts' own items), and the email is not (the outbox stages nothing).</item>
/// </list>
/// </summary>
public interface INotificationWriter
{
    /// <summary>The unique index on <c>Notifications.DedupKey</c>.</summary>
    const string DedupKeyIndexName = "IX_Notifications_DedupKey";

    /// <summary>
    /// One event for several athletes, each with its own key and data (e.g. a ticket id per athlete), and optionally the
    /// event's email.
    /// </summary>
    Task<NotificationWriteResult> AddAsync(
        Guid parentUserId,
        NotificationType type,
        IReadOnlyCollection<AthleteNotification> athletes,
        NotificationEmail? email,
        CancellationToken ct);

    /// <summary>
    /// One event for several athletes with the same data: row keys are <c>{dedupKey}:{athleteId}</c>, and the email's
    /// key is <paramref name="dedupKey"/> (e.g. <c>combine-day-requested:{requestId}</c>).
    /// </summary>
    Task<NotificationWriteResult> AddAsync(
        Guid parentUserId,
        IReadOnlyCollection<Guid> athleteIds,
        NotificationType type,
        object data,
        string dedupKey,
        string? emailTemplate,
        object? emailData,
        CancellationToken ct);

    /// <summary>True when a save failed because a notification's or an outbox email's DedupKey already exists.</summary>
    static bool IsDuplicateKey(Exception exception)
    {
        if (IEmailOutbox.IsDuplicateKey(exception))
        {
            return true;
        }

        for (var e = exception; e != null; e = e.InnerException)
        {
            if (e is DbException { SqlState: "23505" } db && db.Message.Contains(DedupKeyIndexName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>One athlete's row of an event: its key (unique, ids and dates only) and data.</summary>
public sealed record AthleteNotification(Guid AthleteId, string DedupKey, object Data);

/// <summary>The event's parent email: an outbox template (category CombineDay or MeasureAgain), its data and key.</summary>
public sealed record NotificationEmail(string Template, object Data, string DedupKey);

/// <summary>What was staged: the new rows (existing keys left out) and the email (null when off, suppressed or no new row).</summary>
public sealed record NotificationWriteResult(IReadOnlyList<Notification> Added, EmailOutboxItemRef? Email)
{
    public static readonly NotificationWriteResult Nothing = new([], null);
}

/// <summary>The staged outbox email's id and key.</summary>
public sealed record EmailOutboxItemRef(Guid Id, string DedupKey);

/// <summary>
/// The keys a notification's data may use: ids, dates, times and the place, never a name (names come from the client's
/// athlete list). Add a key here when a later chunk needs one.
/// </summary>
public static class NotificationDataKeys
{
    public const string RequestId = "requestId";
    public const string TicketId = "ticketId";
    public const string ScheduledOn = "scheduledOn";
    public const string StartTime = "startTime";
    public const string TimeZoneId = "timeZoneId";
    public const string StartsAtUtc = "startsAtUtc";
    public const string PlaceName = "placeName";
    public const string PreviousScheduledOn = "previousScheduledOn";
    public const string PreviousStartTime = "previousStartTime";
    public const string Reason = "reason";

    /// <summary>CombineDayResultsIn: the day the coach measured (YYYY-MM-DD; G5-C7).</summary>
    public const string MeasuredOn = "measuredOn";

    /// <summary>MeasureAgain: the date of the height that is due again (YYYY-MM-DD).</summary>
    public const string LastMeasuredOn = "lastMeasuredOn";

    /// <summary>MeasureAgain: the day it became due (lastMeasuredOn + RemeasureAfterDays), the item's date in G1's panel.</summary>
    public const string DueOn = "dueOn";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        RequestId, TicketId, ScheduledOn, StartTime, TimeZoneId, StartsAtUtc, PlaceName, PreviousScheduledOn,
        PreviousStartTime, Reason, MeasuredOn, LastMeasuredOn, DueOn,
    };
}
