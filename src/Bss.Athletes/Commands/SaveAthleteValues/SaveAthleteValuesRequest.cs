namespace Bss.Athletes.Commands.SaveAthleteValues;

public class SaveAthleteValuesRequest
{
    public Guid AthleteId { get; set; }

    /// <summary>At most 40. Same measure and day as a stored entry: that entry is replaced.</summary>
    public SaveAthleteValueDto[] Values { get; set; } = [];
}

/// <summary>A value or a notation, with the parent's local date. A blank value without a notation is ignored.</summary>
public class SaveAthleteValueDto
{
    public string? Measure { get; set; }

    public string? Value { get; set; }

    /// <summary>"NotSure" or "DidntTest".</summary>
    public string? Notation { get; set; }

    /// <summary>YYYY-MM-DD, the parent's local date: from the birth month to UTC today + 1 day.</summary>
    public DateOnly MeasuredOn { get; set; }
}
