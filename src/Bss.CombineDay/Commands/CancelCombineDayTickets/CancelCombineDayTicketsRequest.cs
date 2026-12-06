namespace Bss.CombineDay.Commands.CancelCombineDayTickets;

public class CancelCombineDayTicketsRequest
{
    public Guid RequestId { get; set; }

    /// <summary>The tickets to cancel; empty = every open ticket of the request that hasn't started.</summary>
    public Guid[]? TicketIds { get; set; }

    /// <summary>Optional: DateDoesntWork, NoLongerNeeded or Other; staff see it.</summary>
    public string? Reason { get; set; }
}
