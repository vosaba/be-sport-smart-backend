using Bss.Core.Engine.Dto;

namespace Bss.Athletes.Commands.EvaluateAthlete;

public class EvaluateAthleteRequest
{
    public Guid AthleteId { get; set; }
}

public sealed record EvaluateAthleteResponse
{
    public required Guid AthleteId { get; init; }

    /// <summary>
    /// Every sport entry, raw (not grouped), as the stateless evaluation answers them: { name, result }, sorted by
    /// result; result is "NaN" when the entry can't be placed yet (a required measure missing).
    /// </summary>
    public required ComputationResultDto[] Sports { get; init; }

    /// <summary>The metrics (bmi, bmi_at_18, height_at_18), same shape.</summary>
    public required ComputationResultDto[] Metrics { get; init; }

    /// <summary>0 to 100.</summary>
    public required int Sharpness { get; init; }

    /// <summary>e.g. "ageOutOfRange": the profile's age isn't one the formulas cover, so age was left out.</summary>
    public required string[] ProfileWarnings { get; init; }
}
