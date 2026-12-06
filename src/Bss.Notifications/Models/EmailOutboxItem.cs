using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Notifications.Models;

/// <summary>
/// One email waiting to be sent, or the record that it was (G5-C2 outbox). Added in the same SaveChanges as the change
/// that causes it; sent by <c>EmailDispatchJob</c>, which builds the model and looks up the address at send time.
/// <see cref="Data"/> holds ids and non-personal values only (dates, place, ZIP, counts): never a name, an email
/// address or a phone number.
/// </summary>
public class EmailOutboxItem
{
    // For EF Core.
    private EmailOutboxItem()
    {
    }

    internal EmailOutboxItem(Guid? parentUserId, bool toStaff, string template, EmailCategory category, string data, string dedupKey, DateTime now)
    {
        now = Trim(now);
        Id = Guid.NewGuid();
        ParentUserId = parentUserId;
        ToStaff = toStaff;
        Template = template;
        Category = category;
        Data = data;
        DedupKey = dedupKey;
        Status = EmailOutboxStatus.Pending;
        NextAttemptAt = now;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    /// <summary>The parent the email goes to; null for staff emails.</summary>
    public Guid? ParentUserId { get; private set; }

    /// <summary>True: sent to <c>SendGrid:AdminEmail</c>.</summary>
    public bool ToStaff { get; private set; }

    public string Template { get; private set; } = string.Empty;

    /// <summary>CombineDay, MeasureAgain or Staff (from the template's registration).</summary>
    public EmailCategory Category { get; private set; }

    /// <summary>JSON: ids and non-personal values only.</summary>
    public string Data { get; private set; } = "{}";

    public EmailOutboxStatus Status { get; private set; }

    /// <summary>Why it was skipped (<see cref="EmailSkipReasons"/>).</summary>
    public string? SkipReason { get; private set; }

    /// <summary>Send attempts made so far.</summary>
    public int Attempts { get; private set; }

    public DateTime NextAttemptAt { get; private set; }

    public DateTime? SentAt { get; private set; }

    /// <summary>The last failure: an exception type or "SendGrid HTTP 401". Never a message with personal data.</summary>
    public string? LastError { get; private set; }

    /// <summary>Unique: the same key is never added twice (see <c>IEmailOutbox</c>).</summary>
    public string DedupKey { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    internal void StartAttempt() => Attempts++;

    internal void MarkSent(DateTime now)
    {
        Status = EmailOutboxStatus.Sent;
        SentAt = FinishedAt = Trim(now);
        LastError = null;
    }

    internal void MarkSkipped(string reason, DateTime now)
    {
        Status = EmailOutboxStatus.Skipped;
        SkipReason = reason;
        FinishedAt = Trim(now);
    }

    /// <summary>After a failed attempt: wait the next delay, or Failed once every delay is used.</summary>
    internal void MarkAttemptFailed(string error, DateTime now, IReadOnlyList<TimeSpan> retryDelays)
    {
        LastError = error.Length > 200 ? error[..200] : error;
        if (Attempts > retryDelays.Count)
        {
            Status = EmailOutboxStatus.Failed;
            FinishedAt = Trim(now);
        }
        else
        {
            NextAttemptAt = Trim(now + retryDelays[Attempts - 1]);
        }
    }

    // Postgres keeps microseconds; .NET 100 ns.
    private static DateTime Trim(DateTime value) => new(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
}

public enum EmailOutboxStatus
{
    Pending,
    Sent,
    Skipped,
    Failed,
}

/// <summary>Why an outbox email was not sent.</summary>
public static class EmailSkipReasons
{
    /// <summary>The parent has no email address (or the account is gone); the staff address isn't set.</summary>
    public const string NoEmail = "NoEmail";

    /// <summary>Every athlete the parent email was about has been deleted (decided by the template's model builder).</summary>
    public const string AthleteDeleted = "AthleteDeleted";

    /// <summary>The parent turned this category's email off (G5-C3 settings, checked at send time).</summary>
    public const string PreferenceOff = "PreferenceOff";

    /// <summary>The recipient guard refused the address (<c>Email:RestrictRecipients</c>, allow-list).</summary>
    public const string NotAllowed = EmailSendResult.NotAllowedReason;
}
