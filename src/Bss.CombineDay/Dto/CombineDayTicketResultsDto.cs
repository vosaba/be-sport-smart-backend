namespace Bss.CombineDay.Dto;

/// <summary>
/// A ticket's coach results (G5-C7): the athlete's Coach rows of the facility measures (shuttle run, throw, kick) on the
/// ticket's <see cref="MeasuredOn"/>. Staff see them on every ticket ("1 of 3 results", the results form); parents see
/// them once the ticket is Completed ("Mia's results are in").
/// </summary>
public sealed record CombineDayTicketResultsDto
{
    /// <summary>The day the coach measured (YYYY-MM-DD); null until the first results are saved.</summary>
    public required DateOnly? MeasuredOn { get; init; }

    /// <summary>How many facility measures have a value or Didn't test.</summary>
    public required int Entered { get; init; }

    /// <summary>How many facility measures there are (3: shuttle run, throw, kick). Entered = Needed completes the ticket.</summary>
    public required int Needed { get; init; }

    /// <summary>One per entered measure, in the measures' order.</summary>
    public required CombineDayResultValueDto[] Values { get; init; }

    public static CombineDayTicketResultsDto None(int needed) => new()
    {
        MeasuredOn = null,
        Entered = 0,
        Needed = needed,
        Values = [],
    };
}

/// <summary>One coach result: a value (as typed, in the measure's unit) or the notation DidntTest.</summary>
public sealed record CombineDayResultValueDto
{
    /// <summary>The measure's name: shuttle_run, throw or kick.</summary>
    public required string Measure { get; init; }

    /// <summary>Null when <see cref="Notation"/> is set.</summary>
    public required string? Value { get; init; }

    /// <summary>Null or DidntTest.</summary>
    public required string? Notation { get; init; }

    public required DateOnly MeasuredOn { get; init; }
}
