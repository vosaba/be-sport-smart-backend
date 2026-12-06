namespace Bss.Core.Engine.Services.SportCatalog;

/// <summary>
/// The sport catalogue: one row per sport (standalone sports and groups of positions), sorted by key. Keys are
/// computation names (or the group key); slugs replace <c>_</c> with <c>-</c>.
/// </summary>
public sealed class Catalog(IReadOnlyList<CatalogSport> sports)
{
    private readonly Dictionary<string, CatalogSport> _byKey = sports.ToDictionary(x => x.Key, StringComparer.Ordinal);

    public IReadOnlyList<CatalogSport> Sports { get; } = sports;

    /// <summary>The number of rows ("of 33"); pages never hard-code it.</summary>
    public int Total => Sports.Count;

    public CatalogSport? FindSport(string key) => _byKey.GetValueOrDefault(key);
}

/// <param name="Key">The standalone computation name, or the group key (<c>football</c>).</param>
/// <param name="Computation">The sport's own computation; null for a group that has only positions.</param>
/// <param name="Requires">
/// Measures without which the sport gets no score (see <see cref="SportCatalogBuilder"/>); names, sorted.
/// </param>
public sealed record CatalogSport(
    string Key,
    string Slug,
    string? Computation,
    IReadOnlyList<string> Requires,
    IReadOnlyList<CatalogPosition> Positions)
{
    public CatalogPosition? FindPosition(string key) => Positions.FirstOrDefault(x => x.Key == key);
}

/// <param name="Key">The position entry's computation name, never a short form (<c>volleyball_setter</c>, <c>libero</c>).</param>
public sealed record CatalogPosition(string Key, string Slug, IReadOnlyList<string> Requires);
