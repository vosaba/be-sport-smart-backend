namespace Bss.Core.Engine.Dto;

/// <summary>The sport catalogue: 33 rows today (30 sports, and the Football, Softball and Stunt Cheer groups).</summary>
public sealed record SportCatalogDto
{
    /// <summary>The number of rows ("No. 5 of 33"): pages use it, never a hard-coded count.</summary>
    public required int Total { get; init; }

    /// <summary>Sorted by key.</summary>
    public required SportCatalogSportDto[] Sports { get; init; }
}

public sealed record SportCatalogSportDto
{
    /// <summary>
    /// The sport key used everywhere (Plays, addresses through the slug): the standalone computation name
    /// (<c>team_handball</c>) or the group key (<c>football</c>).
    /// </summary>
    public required string Key { get; init; }

    /// <summary>The key with <c>-</c> for <c>_</c> (<c>team-handball</c>, <c>stunt-cheer</c>).</summary>
    public required string Slug { get; init; }

    /// <summary>The computation whose result is the sport's score; null for Football, Softball and Stunt Cheer (they rank by their best position).</summary>
    public required string? Computation { get; init; }

    /// <summary>
    /// Measures without which the sport gets no score (the evaluation's requirement check, configured mode). A group
    /// without its own computation requires what every one of its positions requires. Empty when nothing is required.
    /// </summary>
    public required string[] Requires { get; init; }

    /// <summary>Empty for sports without positions.</summary>
    public required SportCatalogPositionDto[] Positions { get; init; }
}

public sealed record SportCatalogPositionDto
{
    /// <summary>The position entry's computation name (<c>volleyball_setter</c>, <c>libero</c>), never a short form.</summary>
    public required string Key { get; init; }

    /// <summary><c>volleyball-setter</c>, <c>libero</c>.</summary>
    public required string Slug { get; init; }

    public required string[] Requires { get; init; }
}
