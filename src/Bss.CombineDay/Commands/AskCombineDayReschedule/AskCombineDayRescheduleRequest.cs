namespace Bss.CombineDay.Commands.AskCombineDayReschedule;

public class AskCombineDayRescheduleRequest
{
    public Guid RequestId { get; set; }

    /// <summary>The tickets to move; empty = every open ticket of the request that hasn't started.</summary>
    public Guid[]? TicketIds { get; set; }

    /// <summary>Optional: replaces the request's preferred days (1 to 7 of Mon … Sun).</summary>
    public string[]? PreferredDays { get; set; }
}
