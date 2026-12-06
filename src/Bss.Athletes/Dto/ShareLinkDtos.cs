using Bss.Core.Engine.Dto;
using Newtonsoft.Json;

namespace Bss.Athletes.Dto;

/// <summary>Whether the athlete's read-only link is on. The code is never shown again after it is created.</summary>
public sealed record AthleteShareLinkStatusDto
{
    public required bool Active { get; init; }

    /// <summary>When the working link was created (UTC); null when no link is on.</summary>
    public required DateTime? CreatedAt { get; init; }
}

/// <summary>A link just created: the only answer that ever carries the code.</summary>
public sealed record CreatedAthleteShareLinkDto
{
    /// <summary>22 base64url characters; the page is <c>/shared/{code}</c>.</summary>
    public required string Code { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>
/// What the read-only link shows (G6-C5), and nothing more: no athlete id, no birth month or year, nothing about the
/// parent, no growth metrics (BMI, projections), no history, no Combine Day data, no other athlete.
/// </summary>
public sealed record SharedAthleteResponse
{
    public required SharedAthleteProfileDto Athlete { get; init; }

    /// <summary>The measure list as the owner gets it from GetAvailableMeasures with includeFacility.</summary>
    public required AvailableMeasureDto[] Measures { get; init; }

    /// <summary>Latest entry per measure (age and gender from the profile); hidden measures as { measure, hidden }.</summary>
    public required SharedValueDto[] Values { get; init; }

    /// <summary>Every sport entry, raw, as EvaluateAthlete answers them for the owner.</summary>
    public required ComputationResultDto[] Sports { get; init; }

    /// <summary>0 to 100, as the owner's.</summary>
    public required int Sharpness { get; init; }

    /// <summary>e.g. "ageOutOfRange", as the owner's.</summary>
    public required string[] ProfileWarnings { get; init; }
}

public sealed record SharedAthleteProfileDto
{
    /// <summary>First name or nickname.</summary>
    public required string Name { get; init; }

    /// <summary>Whole years (what pages show, "14 yrs").</summary>
    public required int Age { get; init; }

    /// <summary>"Male" or "Female".</summary>
    public required string Gender { get; init; }

    public required string Colour { get; init; }

    public required AthletePlayDto[] Plays { get; init; }
}

/// <summary>
/// A latest entry as the link shows it. Shown: <c>{ measure, value | notation, source, measuredOn }</c> (profile values
/// have no measuredOn). Private (SharedLink:HiddenMeasures): exactly <c>{ measure, hidden: true }</c>. Missing keys are
/// left out, never null.
/// </summary>
public sealed record SharedValueDto
{
    public required string Measure { get; init; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Value { get; init; }

    /// <summary>"NotSure" or "DidntTest".</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Notation { get; init; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public LatestValueSource? Source { get; init; }

    /// <summary>YYYY-MM-DD.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public DateOnly? MeasuredOn { get; init; }

    /// <summary>True for a value the parent keeps private; left out otherwise.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public bool? Hidden { get; init; }
}
