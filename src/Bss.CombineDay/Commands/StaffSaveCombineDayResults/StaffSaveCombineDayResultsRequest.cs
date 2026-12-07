namespace Bss.CombineDay.Commands.StaffSaveCombineDayResults;

public class StaffSaveCombineDayResultsRequest
{
    public Guid TicketId { get; set; }

    /// <summary>
    /// The day the coach measured, YYYY-MM-DD, local to the place. Default: the ticket's results day once it has one,
    /// else its date. On or after the ticket's date, not in the future; once a ticket has results, always that day.
    /// </summary>
    public string? MeasuredOn { get; set; }

    /// <summary>1 to 3 results (one per facility measure: shuttle_run, throw, kick), each a value or DidntTest.</summary>
    public StaffCombineDayResultRequest[]? Results { get; set; }
}

/// <summary>One coach result: <c>{ measure, value }</c> or <c>{ measure, notation: "DidntTest" }</c>.</summary>
public class StaffCombineDayResultRequest
{
    /// <summary>shuttle_run, throw or kick (the facility measures).</summary>
    public string? Measure { get; set; }

    /// <summary>As typed, in the measure's unit (invariant culture: "11.8"); within the measure's min and max.</summary>
    public string? Value { get; set; }

    /// <summary>Null or DidntTest.</summary>
    public string? Notation { get; set; }
}
