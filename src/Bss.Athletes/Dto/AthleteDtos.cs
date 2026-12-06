using Bss.Athletes.Models;

namespace Bss.Athletes.Dto;

/// <summary>A sport the athlete plays: catalogue keys, e.g. { sport: "volleyball", position: "volleyball_setter" }.</summary>
public sealed record AthletePlayDto
{
    public string Sport { get; init; } = string.Empty;

    public string? Position { get; init; }
}

public sealed record AthleteDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required int BirthYear { get; init; }

    public required int BirthMonth { get; init; }

    /// <summary>"Male" or "Female" (the gender measure's options; pages show "Boy" / "Girl").</summary>
    public required string Gender { get; init; }

    /// <summary>blue, red, green, purple, orange or teal.</summary>
    public required string Colour { get; init; }

    public required AthletePlayDto[] Plays { get; init; }

    public required DateTime ConsentGivenAt { get; init; }

    public required string ConsentVersion { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required DateTime UpdatedAt { get; init; }

    public static AthleteDto From(Athlete athlete) => new()
    {
        Id = athlete.Id,
        Name = athlete.Name,
        BirthYear = athlete.BirthYear,
        BirthMonth = athlete.BirthMonth,
        Gender = athlete.Gender,
        Colour = athlete.Colour,
        Plays = athlete.Plays.Select(x => new AthletePlayDto { Sport = x.Sport, Position = x.Position }).ToArray(),
        ConsentGivenAt = athlete.ConsentGivenAt,
        ConsentVersion = athlete.ConsentVersion,
        CreatedAt = athlete.CreatedAt,
        UpdatedAt = athlete.UpdatedAt,
    };
}

/// <summary>Where a latest value comes from. Profile values (age, gender) are computed, never stored.</summary>
public enum LatestValueSource
{
    Home,
    Coach,
    Profile,
}

/// <summary>The latest entry of one measure.</summary>
public sealed record LatestValueDto
{
    public required string Measure { get; init; }

    /// <summary>The value as typed; null when <see cref="Notation"/> is set.</summary>
    public string? Value { get; init; }

    /// <summary>null, "NotSure" or "DidntTest".</summary>
    public string? Notation { get; init; }

    /// <summary>YYYY-MM-DD; null for profile values (age, gender), which are computed today.</summary>
    public DateOnly? MeasuredOn { get; init; }

    public required LatestValueSource Source { get; init; }
}

/// <summary>One stored entry (every day of every measure).</summary>
public sealed record HistoryValueDto
{
    public required string Measure { get; init; }

    public string? Value { get; init; }

    public string? Notation { get; init; }

    public required DateOnly MeasuredOn { get; init; }

    /// <summary>"Home" or "Coach".</summary>
    public required ValueSource Source { get; init; }

    public required DateTime CreatedAt { get; init; }
}

public sealed record AthleteValuesResponse
{
    public required Guid AthleteId { get; init; }

    /// <summary>The latest entry per measure, in measure order, with age and gender from the profile.</summary>
    public required LatestValueDto[] Latest { get; init; }

    /// <summary>Every stored entry (by measure order, then date); null unless includeHistory was true.</summary>
    public HistoryValueDto[]? History { get; init; }
}
