namespace Bss.CombineDay.Models;

/// <summary>
/// One athlete's place in a <see cref="CombineDayRequest"/> (G5-C5). Parents ask to move or cancel it (C5); staff
/// confirm, move, cancel it and enter its results (C6, C7). <see cref="AthleteId"/> becomes null when the athlete is
/// deleted (FK, ON DELETE SET NULL), so staff keep the history.
/// <para>
/// <b>Open</b> = Requested, RescheduleRequested or Confirmed (<see cref="IsOpen"/>). At most one open ticket per athlete
/// (a partial unique index on <see cref="AthleteId"/>).
/// </para>
/// </summary>
public class CombineDayTicket
{
    public const int TimeZoneIdMaxLength = 64;
    public const int PlaceNameMaxLength = 100;
    public const int PlaceAddressMaxLength = 200;

    /// <summary>The ticket states that count as open.</summary>
    public static readonly IReadOnlyList<CombineDayTicketStatus> OpenStatuses =
        [CombineDayTicketStatus.Requested, CombineDayTicketStatus.RescheduleRequested, CombineDayTicketStatus.Confirmed];

    // For EF Core.
    private CombineDayTicket()
    {
    }

    internal CombineDayTicket(Guid requestId, Guid athleteId, DateTime now)
    {
        now = CombineDayTime.Stored(now);
        Id = Guid.NewGuid();
        RequestId = requestId;
        AthleteId = athleteId;
        Status = CombineDayTicketStatus.Requested;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid RequestId { get; private set; }

    /// <summary>Null once the athlete is deleted (the ticket is cancelled first, with AthleteDeleted).</summary>
    public Guid? AthleteId { get; private set; }

    public CombineDayTicketStatus Status { get; private set; }

    /// <summary>The visit's date in the place's time zone (set when staff confirm, G5-C6).</summary>
    public DateOnly? ScheduledOn { get; private set; }

    /// <summary>The visit's start, local to the place (G5-C6).</summary>
    public TimeOnly? StartTime { get; private set; }

    /// <summary>IANA id of the place's time zone, e.g. <c>America/New_York</c> (G5-C6).</summary>
    public string? TimeZoneId { get; private set; }

    /// <summary>Up to 100 characters (G5-C6).</summary>
    public string? PlaceName { get; private set; }

    /// <summary>Up to 200 characters (G5-C6).</summary>
    public string? PlaceAddress { get; private set; }

    /// <summary>When the "Combine Day is tomorrow" reminder went out (G5-C6; a move resets it).</summary>
    public DateTime? ReminderSentAt { get; private set; }

    /// <summary>When the last of the three results was entered (G5-C7).</summary>
    public DateTime? ResultsEnteredAt { get; private set; }

    public DateTime? CancelledAt { get; private set; }

    public CombineDayCancelReason? CancelReason { get; private set; }

    /// <summary>The parent's optional reason when they cancelled; shown to staff.</summary>
    public CombineDayParentReason? ParentReason { get; private set; }

    /// <summary>Staff user ids, for audit (never exported to the parent).</summary>
    public Guid? ConfirmedBy { get; private set; }

    public Guid? ResultsEnteredBy { get; private set; }

    /// <summary>Who cancelled: the parent, staff, or null (account closed).</summary>
    public Guid? CancelledBy { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public bool IsOpen => OpenStatuses.Contains(Status);

    /// <summary>The visit's start as a UTC instant; null until a date, a time and a known time zone are set.</summary>
    public DateTime? StartsAtUtc => CombineDayTimes.StartsAtUtc(ScheduledOn, StartTime, TimeZoneId);

    /// <summary>True once the visit's start time has passed: the parent can no longer change the ticket.</summary>
    public bool HasStarted(DateTime nowUtc) => StartsAtUtc is { } start && nowUtc >= start;

    /// <summary>
    /// The parent asks to move: Requested and Confirmed become RescheduleRequested (a confirmed date is kept and shown as
    /// "asked to move" until staff move it); RescheduleRequested stays. Only for open tickets.
    /// </summary>
    public void AskToMove(DateTime now)
    {
        EnsureOpen();
        Status = CombineDayTicketStatus.RescheduleRequested;
        Touch(now);
    }

    /// <summary>Cancels an open ticket. <paramref name="cancelledBy"/>: the parent or staff user id; null when no one did (account closed).</summary>
    public void Cancel(CombineDayCancelReason reason, CombineDayParentReason? parentReason, Guid? cancelledBy, DateTime now)
    {
        EnsureOpen();
        now = CombineDayTime.Stored(now);
        Status = CombineDayTicketStatus.Cancelled;
        CancelReason = reason;
        ParentReason = parentReason;
        CancelledBy = cancelledBy;
        CancelledAt = now;
        UpdatedAt = now;
    }

    private void Touch(DateTime now) => UpdatedAt = CombineDayTime.Stored(now);

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"Combine Day ticket {Id} is {Status}, not open.");
        }
    }
}

public enum CombineDayTicketStatus
{
    Requested,

    /// <summary>The parent asked to move (or changed the preferred days); a confirmed date is kept until staff move it.</summary>
    RescheduleRequested,

    Confirmed,
    Completed,
    Cancelled,
}

/// <summary>Why a ticket was cancelled.</summary>
public enum CombineDayCancelReason
{
    /// <summary>The parent cancelled (their optional reason is <see cref="CombineDayTicket.ParentReason"/>).</summary>
    ParentCancelled,

    /// <summary>Staff (G5-C6): no Combine Day in the parent's area yet.</summary>
    NotInArea,

    /// <summary>Staff (G5-C6): couldn't reach the parent.</summary>
    CouldNotReach,

    /// <summary>The parent deleted the athlete (with <c>cancelOpenCombineDay</c>).</summary>
    AthleteDeleted,

    /// <summary>The parent deleted the account.</summary>
    AccountClosed,

    /// <summary>Staff (G5-C6): another reason.</summary>
    Other,
}

/// <summary>The parent's optional reason when they cancel ("The date doesn't work", "We don't need it now", "Something else").</summary>
public enum CombineDayParentReason
{
    DateDoesntWork,
    NoLongerNeeded,
    Other,
}

/// <summary>Ticket times. A ticket's date and start are local to the place; clients get the UTC instant only.</summary>
public static class CombineDayTimes
{
    /// <summary>
    /// The start as a UTC instant, or null when the date, the time or the zone is missing, or the zone is unknown.
    /// A local time skipped by a daylight-saving change counts as one hour later.
    /// </summary>
    public static DateTime? StartsAtUtc(DateOnly? scheduledOn, TimeOnly? startTime, string? timeZoneId)
    {
        if (scheduledOn is not { } date || startTime is not { } time || string.IsNullOrWhiteSpace(timeZoneId)
            || !TryFindZone(timeZoneId, out var zone))
        {
            return null;
        }

        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>True when <paramref name="timeZoneId"/> is a time zone this server knows (IANA ids on Linux).</summary>
    public static bool TryFindZone(string timeZoneId, out TimeZoneInfo zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            zone = TimeZoneInfo.Utc;
            return false;
        }
    }
}
