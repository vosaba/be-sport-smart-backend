using Bss.Athletes.Dto;

namespace Bss.Athletes.Commands.GetAthletes;

public class GetAthletesRequest;

public sealed record GetAthletesResponse
{
    /// <summary>A height is due again this many days after the last one (one value for every page; today 90).</summary>
    public required int RemeasureAfterDays { get; init; }

    /// <summary>In family order (by createdAt).</summary>
    public required AthleteSummaryDto[] Athletes { get; init; }
}

public sealed record AthleteSummaryDto
{
    public required AthleteDto Athlete { get; init; }

    public required AthleteLatestSummaryDto Latest { get; init; }
}

public sealed record AthleteLatestSummaryDto
{
    /// <summary>Measures whose latest stored entry is a value (home or coach; age and gender not counted).</summary>
    public required int ValuesCount { get; init; }

    /// <summary>Measures whose latest stored entry is Not sure or Didn't test.</summary>
    public required int NotationsCount { get; init; }

    /// <summary>0 to 100: the points of the measures with a value, age and gender included.</summary>
    public required int Sharpness { get; init; }

    /// <summary>YYYY-MM-DD of the newest height with a value (Not sure / Didn't test rows ignored); null without one.</summary>
    public DateOnly? LastHeightOn { get; init; }

    /// <summary>YYYY-MM-DD of the athlete's open Combine Day request (the request date, G5-C5); null without one.</summary>
    public DateOnly? OpenCombineDayRequestOn { get; init; }
}
