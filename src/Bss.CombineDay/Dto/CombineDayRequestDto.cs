using Bss.CombineDay.Models;

namespace Bss.CombineDay.Dto;

/// <summary>
/// A request as the parent sees it (G5-C8 builds every state and the per-athlete status from it). Never the staff
/// note or staff ids. Dates are YYYY-MM-DD; times HH:mm, local to the place; <see cref="CombineDayTicketDto.StartsAtUtc"/>
/// is the instant, so the client never converts time zones.
/// </summary>
public sealed record CombineDayRequestDto
{
    public required Guid Id { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>The request date (UTC date of <see cref="CreatedAt"/>), as in <c>openCombineDayRequestOn</c>: "requested 5 Dec".</summary>
    public required DateOnly RequestedOn { get; init; }

    /// <summary>Requested, InTouch, Confirmed, Completed or Cancelled (computed from the tickets).</summary>
    public required string Status { get; init; }

    public required string Zip { get; init; }

    /// <summary>In week order: Mon Tue Wed Thu Fri Sat Sun.</summary>
    public required string[] PreferredDays { get; init; }

    /// <summary>As stored: '+' and digits.</summary>
    public required string Phone { get; init; }

    /// <summary>Staff have been in touch ("We've been in touch. We'll confirm a date and a place.").</summary>
    public required bool Contacted { get; init; }

    /// <summary>One per athlete, in the order they were added.</summary>
    public required CombineDayTicketDto[] Tickets { get; init; }

    /// <param name="results">
    /// The coach results of the request's Completed tickets (<c>CombineDayResults.ForParentAsync</c>); a ticket not in it
    /// gets null.
    /// </param>
    public static CombineDayRequestDto From(CombineDayRequest request, IReadOnlyDictionary<Guid, CombineDayTicketResultsDto>? results = null) => new()
    {
        Id = request.Id,
        CreatedAt = request.CreatedAt,
        RequestedOn = request.RequestedOn,
        Status = request.Status.ToString(),
        Zip = request.Zip,
        PreferredDays = request.PreferredDays.ToArray(),
        Phone = request.Phone,
        Contacted = request.ContactedAt != null,
        Tickets = request.Tickets.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => CombineDayTicketDto.From(x, results?.GetValueOrDefault(x.Id)))
            .ToArray(),
    };
}

public sealed record CombineDayTicketDto
{
    public required Guid Id { get; init; }

    /// <summary>Null once the athlete was deleted.</summary>
    public required Guid? AthleteId { get; init; }

    /// <summary>Requested, RescheduleRequested (asked to move; a confirmed date is kept), Confirmed, Completed or Cancelled.</summary>
    public required string Status { get; init; }

    public required DateOnly? ScheduledOn { get; init; }

    /// <summary>"10:30", local to the place.</summary>
    public required string? StartTime { get; init; }

    /// <summary>IANA id of the place's zone.</summary>
    public required string? TimeZoneId { get; init; }

    /// <summary>The visit's start as a UTC instant (from date, time and zone); null until confirmed.</summary>
    public required DateTime? StartsAtUtc { get; init; }

    public required string? PlaceName { get; init; }

    public required string? PlaceAddress { get; init; }

    /// <summary>When the coach's results were complete (G5-C7).</summary>
    public required DateTime? ResultsEnteredAt { get; init; }

    /// <summary>
    /// The coach's results once the ticket is Completed ("Mia's results are in": shuttle run, throw, kick with the day
    /// measured); null before (partial results stay "on their way") and for other states (G5-C7).
    /// </summary>
    public required CombineDayTicketResultsDto? Results { get; init; }

    public required DateTime? CancelledAt { get; init; }

    /// <summary>ParentCancelled, NotInArea, CouldNotReach, AthleteDeleted, AccountClosed or Other.</summary>
    public required string? CancelReason { get; init; }

    /// <summary>The parent's own reason when they cancelled: DateDoesntWork, NoLongerNeeded or Other.</summary>
    public required string? ParentReason { get; init; }

    public static CombineDayTicketDto From(CombineDayTicket ticket, CombineDayTicketResultsDto? results) => new()
    {
        Id = ticket.Id,
        AthleteId = ticket.AthleteId,
        Status = ticket.Status.ToString(),
        ScheduledOn = ticket.ScheduledOn,
        StartTime = ticket.StartTime?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        TimeZoneId = ticket.TimeZoneId,
        StartsAtUtc = ticket.StartsAtUtc,
        PlaceName = ticket.PlaceName,
        PlaceAddress = ticket.PlaceAddress,
        ResultsEnteredAt = ticket.ResultsEnteredAt,
        Results = ticket.Status == CombineDayTicketStatus.Completed ? results : null,
        CancelledAt = ticket.CancelledAt,
        CancelReason = ticket.CancelReason?.ToString(),
        ParentReason = ticket.ParentReason?.ToString(),
    };
}
