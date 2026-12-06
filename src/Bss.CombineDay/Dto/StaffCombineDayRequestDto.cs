using System.Globalization;
using Bss.CombineDay.Models;

namespace Bss.CombineDay.Dto;

/// <summary>
/// A request as staff see it (G5-C6; the staff page G5-C9, both designs): everything the parent's view has, plus the
/// parent's email address, the staff note, when staff were in touch and each ticket's athlete (name, age, gender,
/// colour) and history timestamps. Admin only: it carries children's names and parents' phone numbers. Dates are
/// YYYY-MM-DD; times HH:mm, local to the place; <see cref="StaffCombineDayTicketDto.StartsAtUtc"/> is the instant.
/// </summary>
public sealed record StaffCombineDayRequestDto
{
    public required Guid Id { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>"Requested 5 Dec" (UTC date of <see cref="CreatedAt"/>).</summary>
    public required DateOnly RequestedOn { get; init; }

    public required DateTime UpdatedAt { get; init; }

    /// <summary>Requested, InTouch, Confirmed, Completed or Cancelled (computed from the tickets).</summary>
    public required string Status { get; init; }

    public required Guid ParentUserId { get; init; }

    /// <summary>The parent's sign-in address; null when the account has none.</summary>
    public required string? ParentEmail { get; init; }

    /// <summary>As stored: '+' and digits (a <c>tel:</c> link).</summary>
    public required string Phone { get; init; }

    public required string Zip { get; init; }

    /// <summary>In week order: Mon Tue Wed Thu Fri Sat Sun.</summary>
    public required string[] PreferredDays { get; init; }

    /// <summary>When staff first marked the request contacted; null until then.</summary>
    public required DateTime? ContactedAt { get; init; }

    /// <summary>Staff only, never shown to parents.</summary>
    public required string? StaffNote { get; init; }

    /// <summary>One per athlete, in the order the parent chose them.</summary>
    public required StaffCombineDayTicketDto[] Tickets { get; init; }

    public static StaffCombineDayRequestDto From(
        CombineDayRequest request,
        string? parentEmail,
        IReadOnlyDictionary<Guid, StaffCombineDayAthleteDto> athletes,
        IReadOnlyDictionary<Guid, CombineDayTicketResultsDto> results,
        DateTime nowUtc) => new()
    {
        Id = request.Id,
        CreatedAt = request.CreatedAt,
        RequestedOn = request.RequestedOn,
        UpdatedAt = request.UpdatedAt,
        Status = request.Status.ToString(),
        ParentUserId = request.ParentUserId,
        ParentEmail = parentEmail,
        Phone = request.Phone,
        Zip = request.Zip,
        PreferredDays = request.PreferredDays.ToArray(),
        ContactedAt = request.ContactedAt,
        StaffNote = request.StaffNote,
        Tickets = request.Tickets
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => StaffCombineDayTicketDto.From(
                x, x.AthleteId is { } id ? athletes.GetValueOrDefault(id) : null, results[x.Id], nowUtc))
            .ToArray(),
    };
}

public sealed record StaffCombineDayTicketDto
{
    public required Guid Id { get; init; }

    /// <summary>Null once the athlete was deleted ("athlete removed", no name).</summary>
    public required StaffCombineDayAthleteDto? Athlete { get; init; }

    /// <summary>Requested, RescheduleRequested (asked to move; a confirmed date is kept), Confirmed, Completed or Cancelled.</summary>
    public required string Status { get; init; }

    /// <summary>The visit's date, local to the place (kept while the parent asks to move: "was Sat 13 Mar").</summary>
    public required DateOnly? ScheduledOn { get; init; }

    /// <summary>"10:30", local to the place.</summary>
    public required string? StartTime { get; init; }

    public required string? TimeZoneId { get; init; }

    /// <summary>The visit's start as a UTC instant; null until confirmed.</summary>
    public required DateTime? StartsAtUtc { get; init; }

    /// <summary>The start time has passed (a Confirmed ticket then waits for results).</summary>
    public required bool HasStarted { get; init; }

    public required string? PlaceName { get; init; }

    public required string? PlaceAddress { get; init; }

    /// <summary>When staff first set a date and a place ("Booked 9 Dec").</summary>
    public required DateTime? ConfirmedAt { get; init; }

    /// <summary>When staff last moved the date, time or place.</summary>
    public required DateTime? MovedAt { get; init; }

    /// <summary>When "Combine Day is tomorrow" went out for the current date; a move resets it.</summary>
    public required DateTime? ReminderSentAt { get; init; }

    /// <summary>When the coach's results were complete and the ticket became Completed (G5-C7; "Completed · 21 Nov").</summary>
    public required DateTime? ResultsEnteredAt { get; init; }

    /// <summary>
    /// The coach's results so far (G5-C7), on every ticket: "1 of 3 results" (<c>entered</c> of <c>needed</c>), the values
    /// and the day measured. The results form defaults "Measured on" to <c>results.measuredOn</c>, else
    /// <see cref="ScheduledOn"/>.
    /// </summary>
    public required CombineDayTicketResultsDto Results { get; init; }

    public required DateTime? CancelledAt { get; init; }

    /// <summary>ParentCancelled, NotInArea, CouldNotReach, AthleteDeleted, AccountClosed or Other.</summary>
    public required string? CancelReason { get; init; }

    /// <summary>The parent's own reason when they cancelled: DateDoesntWork, NoLongerNeeded or Other.</summary>
    public required string? ParentReason { get; init; }

    public required DateTime CreatedAt { get; init; }

    public static StaffCombineDayTicketDto From(
        CombineDayTicket ticket, StaffCombineDayAthleteDto? athlete, CombineDayTicketResultsDto results, DateTime nowUtc) => new()
    {
        Id = ticket.Id,
        Athlete = athlete,
        Status = ticket.Status.ToString(),
        ScheduledOn = ticket.ScheduledOn,
        StartTime = ticket.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
        TimeZoneId = ticket.TimeZoneId,
        StartsAtUtc = ticket.StartsAtUtc,
        HasStarted = ticket.HasStarted(nowUtc),
        PlaceName = ticket.PlaceName,
        PlaceAddress = ticket.PlaceAddress,
        ConfirmedAt = ticket.ConfirmedAt,
        MovedAt = ticket.MovedAt,
        ReminderSentAt = ticket.ReminderSentAt,
        ResultsEnteredAt = ticket.ResultsEnteredAt,
        Results = results,
        CancelledAt = ticket.CancelledAt,
        CancelReason = ticket.CancelReason?.ToString(),
        ParentReason = ticket.ParentReason?.ToString(),
        CreatedAt = ticket.CreatedAt,
    };
}

/// <summary>The athlete on a ticket: "Mia · 11 · girl" with her colour.</summary>
public sealed record StaffCombineDayAthleteDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Whole years today.</summary>
    public required int Age { get; init; }

    /// <summary>The gender measure's option: Male or Female.</summary>
    public required string Gender { get; init; }

    /// <summary>The athlete colour token (blue, red, green, purple, orange, teal).</summary>
    public required string Colour { get; init; }
}
