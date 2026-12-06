namespace Bss.CombineDay.Commands.StaffCancelCombineDayTickets;

public class StaffCancelCombineDayTicketsRequest
{
    public Guid RequestId { get; set; }

    /// <summary>The tickets to cancel; empty = every open ticket of the request.</summary>
    public Guid[]? TicketIds { get; set; }

    /// <summary>Required: NotInArea, CouldNotReach or Other (the parent's email gets the matching kind line).</summary>
    public string? Reason { get; set; }
}
