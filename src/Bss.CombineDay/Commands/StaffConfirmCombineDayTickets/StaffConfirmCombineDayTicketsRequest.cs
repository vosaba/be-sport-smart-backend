namespace Bss.CombineDay.Commands.StaffConfirmCombineDayTickets;

public class StaffConfirmCombineDayTicketsRequest
{
    public Guid RequestId { get; set; }

    /// <summary>The tickets to confirm or move; empty = every open ticket of the request.</summary>
    public Guid[]? TicketIds { get; set; }

    /// <summary>YYYY-MM-DD, today or later in the place's time zone.</summary>
    public string? ScheduledOn { get; set; }

    /// <summary>HH:mm, local to the place.</summary>
    public string? StartTime { get; set; }

    /// <summary>IANA id, e.g. America/New_York; default <c>CombineDay:DefaultTimeZone</c>.</summary>
    public string? TimeZoneId { get; set; }

    /// <summary>1 to 100 characters.</summary>
    public string? PlaceName { get; set; }

    /// <summary>1 to 200 characters.</summary>
    public string? PlaceAddress { get; set; }
}
