namespace Bss.CombineDay.Models;

/// <summary>
/// A parent's Combine Day request (G5-C5): one per "Send request", covering one or several athletes (one
/// <see cref="CombineDayTicket"/> each). Version 1 is a request, not a booking: staff call the parent at
/// <see cref="Phone"/>, agree a date and a place, and confirm each ticket (G5-C6).
/// <see cref="Zip"/>, <see cref="Phone"/> and <see cref="StaffNote"/> are personal: never logged, never in an address or
/// an email subject (the staff subject's ZIP is the one exception the scope makes), and <see cref="StaffNote"/> is never
/// returned to parents.
/// </summary>
public class CombineDayRequest
{
    public const int ZipMaxLength = 10;
    public const int PhoneMaxLength = 21;
    public const int StaffNoteMaxLength = 500;

    // For EF Core.
    private CombineDayRequest()
    {
    }

    /// <param name="zip">Checked and normalised (<c>CombineDayInputRules</c>).</param>
    /// <param name="preferredDays">Checked and in week order.</param>
    /// <param name="phone">Checked and normalised: '+' and digits only.</param>
    public CombineDayRequest(
        Guid parentUserId,
        string zip,
        IReadOnlyList<string> preferredDays,
        string phone,
        IEnumerable<Guid> athleteIds,
        DateTime now)
    {
        now = CombineDayTime.Stored(now);
        Id = Guid.NewGuid();
        ParentUserId = parentUserId;
        Zip = zip;
        PreferredDays = preferredDays.ToList();
        Phone = phone;
        CreatedAt = now;
        UpdatedAt = now;
        // One microsecond apart (the database keeps microseconds), so ordering by CreatedAt gives the order chosen.
        Tickets = athleteIds.Select((x, i) => new CombineDayTicket(Id, x, now.AddTicks(i * 10))).ToList();
    }

    public Guid Id { get; private set; }

    /// <summary>The parent (Identity user id) who owns the request; every parent command loads it with this id.</summary>
    public Guid ParentUserId { get; private set; }

    /// <summary>3 to 10 letters, digits, spaces or hyphens; trimmed and upper-cased (not US-only).</summary>
    public string Zip { get; private set; } = string.Empty;

    /// <summary>1 to 7 of Mon Tue Wed Thu Fri Sat Sun, in week order (jsonb).</summary>
    public List<string> PreferredDays { get; private set; } = [];

    /// <summary>'+' (when typed first) and digits only, e.g. <c>+15550100</c>.</summary>
    public string Phone { get; private set; } = string.Empty;

    /// <summary>When staff first reached the parent (G5-C6).</summary>
    public DateTime? ContactedAt { get; private set; }

    /// <summary>Staff only (G5-C6), up to 500 characters; never returned to parents, never exported.</summary>
    public string? StaffNote { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    /// <summary>One per athlete in the request.</summary>
    public List<CombineDayTicket> Tickets { get; private set; } = [];

    /// <summary>The request date (UTC date of <see cref="CreatedAt"/>): "requested 5 Dec", <c>openCombineDayRequestOn</c>.</summary>
    public DateOnly RequestedOn => DateOnly.FromDateTime(CreatedAt);

    /// <summary>Computed from the tickets, never stored (see <see cref="CombineDayRequestStatus"/>).</summary>
    public CombineDayRequestStatus Status
    {
        get
        {
            if (Tickets.Count > 0 && Tickets.All(x => x.Status == CombineDayTicketStatus.Cancelled))
            {
                return CombineDayRequestStatus.Cancelled;
            }

            if (!Tickets.Any(x => x.IsOpen) && Tickets.Any(x => x.Status == CombineDayTicketStatus.Completed))
            {
                return CombineDayRequestStatus.Completed;
            }

            if (Tickets.Any(x => x.Status == CombineDayTicketStatus.Confirmed))
            {
                return CombineDayRequestStatus.Confirmed;
            }

            return ContactedAt is null ? CombineDayRequestStatus.Requested : CombineDayRequestStatus.InTouch;
        }
    }

    /// <summary>The parent's new preferred days (ask to move), already checked.</summary>
    public void ChangePreferredDays(IReadOnlyList<string> preferredDays, DateTime now)
    {
        PreferredDays = preferredDays.ToList();
        Touch(now);
    }

    /// <summary>
    /// Staff reached the parent (G5-C6): <see cref="ContactedAt"/> keeps the first time. A note, when given, replaces the
    /// staff note (checked by the caller; empty clears it); null keeps it.
    /// </summary>
    public void MarkContacted(string? staffNote, DateTime now)
    {
        now = CombineDayTime.Stored(now);
        ContactedAt ??= now;
        if (staffNote is not null)
        {
            StaffNote = staffNote.Length == 0 ? null : staffNote;
        }

        UpdatedAt = now;
    }

    public void Touch(DateTime now) => UpdatedAt = CombineDayTime.Stored(now);
}

/// <summary>
/// A request's status, computed from its tickets: Cancelled when every ticket is cancelled; Completed when none is open
/// and one is completed; Confirmed when any ticket is Confirmed; InTouch when staff marked it contacted; else Requested.
/// </summary>
public enum CombineDayRequestStatus
{
    Requested,
    InTouch,
    Confirmed,
    Completed,
    Cancelled,
}

/// <summary>The preferred days, in week order, as stored and returned.</summary>
public static class CombineDayDays
{
    public static readonly IReadOnlyList<string> All = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
}

/// <summary>Time helpers shared by the module.</summary>
public static class CombineDayTime
{
    /// <summary>Postgres keeps microseconds, .NET 100 ns: trimmed so a create answers what a later read returns.</summary>
    public static DateTime Stored(DateTime value) => new(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
}
