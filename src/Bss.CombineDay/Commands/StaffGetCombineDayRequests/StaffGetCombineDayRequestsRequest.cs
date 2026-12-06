using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;

namespace Bss.CombineDay.Commands.StaffGetCombineDayRequests;

public class StaffGetCombineDayRequestsRequest
{
    /// <summary>Open (default), Upcoming, AwaitingResults, Completed, Cancelled or All.</summary>
    public string? Filter { get; set; }

    /// <summary>Rows to skip (requests, or tickets for Upcoming and AwaitingResults); default 0.</summary>
    public int? Skip { get; set; }

    /// <summary>Rows per page: default 50, at most 100 (a larger value is capped).</summary>
    public int? Take { get; set; }
}

public sealed record StaffGetCombineDayRequestsResponse
{
    /// <summary>The filter applied (Open when none was given).</summary>
    public required string Filter { get; init; }

    public required int Skip { get; init; }

    /// <summary>The page size used (capped at 100).</summary>
    public required int Take { get; init; }

    /// <summary>Rows in this filter: requests, or tickets for Upcoming and AwaitingResults.</summary>
    public required int Total { get; init; }

    /// <summary>Every filter tab's count (requests; tickets for Upcoming and AwaitingResults).</summary>
    public required StaffCombineDayCounts Counts { get; init; }

    /// <summary>The time zone the confirm form starts with (<c>CombineDay:DefaultTimeZone</c>).</summary>
    public required string DefaultTimeZoneId { get; init; }

    /// <summary>
    /// The requests of this page, each with all its tickets. Open: oldest first; Completed, Cancelled, All: newest first;
    /// Upcoming and AwaitingResults: in the order of their first row in <see cref="TicketRows"/>.
    /// </summary>
    public required StaffCombineDayRequestDto[] Requests { get; init; }

    /// <summary>
    /// Upcoming and AwaitingResults only (empty otherwise): the page's ticket rows in order (by date, start time and
    /// place), each pointing at its request in <see cref="Requests"/>. Upcoming is the "bookings by day" view.
    /// </summary>
    public required StaffCombineDayTicketRow[] TicketRows { get; init; }
}
