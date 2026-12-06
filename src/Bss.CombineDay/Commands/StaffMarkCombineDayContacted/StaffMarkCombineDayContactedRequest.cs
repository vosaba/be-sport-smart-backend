namespace Bss.CombineDay.Commands.StaffMarkCombineDayContacted;

public class StaffMarkCombineDayContactedRequest
{
    public Guid RequestId { get; set; }

    /// <summary>Optional staff-only note (up to 500 characters): replaces the note; "" clears it; null keeps it.</summary>
    public string? Note { get; set; }
}
