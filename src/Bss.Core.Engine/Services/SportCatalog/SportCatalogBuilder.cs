using Bss.Core.Bl.Models;

namespace Bss.Core.Engine.Services.SportCatalog;

/// <summary>
/// Builds the catalogue from Sport computations (pure: the service passes the cache and the requirement rule in).
/// - Template computations (<c>CoreSports:SportFormulaTemplateNames</c>) are never sports.
/// - Groups come from <see cref="SportGroups"/>: a mapped position without a computation is skipped, and a group left
///   with no position and no own computation is dropped (one warning each).
/// - Every other Sport computation is a standalone sport keyed by its name.
/// - <c>requires</c>: a computation's own requirements under the configured check mode; a group without its own
///   computation requires the measures every one of its positions requires (without them no position, so not the
///   group, gets a score).
/// </summary>
public static class SportCatalogBuilder
{
    public static Catalog Build(
        IEnumerable<Computation> sportComputations,
        Func<Computation, IEnumerable<string>> requiresOf,
        IReadOnlyCollection<string> templateNames,
        Action<string> warn)
    {
        var byName = sportComputations
            .Where(x => !templateNames.Contains(x.Name))
            .GroupBy(x => x.Name, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);

        var grouped = new HashSet<string>(StringComparer.Ordinal);
        var sports = new List<CatalogSport>();

        foreach (var group in SportGroups.All)
        {
            grouped.Add(group.Key);
            grouped.UnionWith(group.Positions);

            var positions = new List<CatalogPosition>();
            foreach (var positionName in group.Positions)
            {
                if (!byName.TryGetValue(positionName, out var position))
                {
                    warn($"Sport catalogue: position '{positionName}' of '{group.Key}' has no Sport computation; skipped.");
                    continue;
                }

                positions.Add(new CatalogPosition(position.Name, Slug(position.Name), Sorted(requiresOf(position))));
            }

            var own = byName.GetValueOrDefault(group.Key);
            if (own is null && positions.Count == 0)
            {
                warn($"Sport catalogue: '{group.Key}' has no own computation and no position left; dropped.");
                continue;
            }

            var requires = own is not null
                ? Sorted(requiresOf(own))
                : Sorted(positions.Select(x => (IEnumerable<string>)x.Requires).Aggregate((a, b) => a.Intersect(b, StringComparer.Ordinal)));

            sports.Add(new CatalogSport(group.Key, Slug(group.Key), own?.Name, requires, positions));
        }

        foreach (var computation in byName.Values.Where(x => !grouped.Contains(x.Name)))
        {
            sports.Add(new CatalogSport(computation.Name, Slug(computation.Name), computation.Name, Sorted(requiresOf(computation)), []));
        }

        return new Catalog([.. sports.OrderBy(x => x.Key, StringComparer.Ordinal)]);
    }

    public static string Slug(string key) => key.Replace('_', '-');

    private static string[] Sorted(IEnumerable<string> names) => [.. names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
