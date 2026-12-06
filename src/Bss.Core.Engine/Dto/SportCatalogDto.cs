namespace Bss.Core.Engine.Dto;

/// <summary>The sport catalogue: 33 rows today (30 sports, and the Football, Softball and Stunt Cheer groups).</summary>
public sealed record SportCatalogDto
{
    /// <summary>The number of rows ("No. 5 of 33"): pages use it, never a hard-coded count.</summary>
    public required int Total { get; init; }

    /// <summary>Sorted by key.</summary>
    public required SportCatalogSportDto[] Sports { get; init; }

    /// <summary>
    /// True once what each sport uses has been worked out (G2-C2; seconds after a start). While false, every
    /// <c>uses</c> and <c>countsMost</c> is null: pages show their not-ready look and ask again. <c>requires</c> never waits.
    /// </summary>
    public required bool ProfilesReady { get; init; }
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

    /// <summary>
    /// The measures the sport uses, levels 1 to 3 ("a little", "some", "a lot"), by level (highest first), then
    /// measure order; a measure not listed is not used. Worked out from the formula. A group without its own
    /// computation takes, per measure, its positions' highest level. Null while <c>profilesReady</c> is false, or when
    /// the sport couldn't be profiled (pages then show only <c>requires</c>).
    /// </summary>
    public required SportUseDto[]? Uses { get; init; }

    /// <summary>"What counts most": the top two used measures (one, or none, when it uses fewer). Null as <c>uses</c>.</summary>
    public required string[]? CountsMost { get; init; }
}

public sealed record SportCatalogPositionDto
{
    /// <summary>The position entry's computation name (<c>volleyball_setter</c>, <c>libero</c>), never a short form.</summary>
    public required string Key { get; init; }

    /// <summary><c>volleyball-setter</c>, <c>libero</c>.</summary>
    public required string Slug { get; init; }

    public required string[] Requires { get; init; }

    /// <summary>As the sport's <c>uses</c>.</summary>
    public required SportUseDto[]? Uses { get; init; }

    /// <summary>As the sport's <c>countsMost</c>.</summary>
    public required string[]? CountsMost { get; init; }
}

/// <summary>A measure a sport uses, and how much.</summary>
public sealed record SportUseDto
{
    public required string Measure { get; init; }

    /// <summary>1 a little, 2 some, 3 a lot.</summary>
    public required int Level { get; init; }
}
