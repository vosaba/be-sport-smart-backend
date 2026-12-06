using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Athletes.Configuration;

/// <summary>Section <c>SharedLink</c>: what the read-only link (G6-C5) keeps private.</summary>
[Configuration]
public class SharedLinkConfiguration
{
    /// <summary>
    /// Measures whose latest entry the link answers as <c>{ measure, hidden: true }</c> (the box reads "Private"),
    /// comma-separated (README open question 9; default <c>weight</c>; e.g. <c>weight,blood_type</c>; empty: none).
    /// A string rather than a list, so an environment variable can replace the default, or empty it. Age and gender
    /// come from the profile and are always shown (the card's header shows them anyway).
    /// </summary>
    public string HiddenMeasures { get; set; } = "weight";

    public IReadOnlySet<string> HiddenMeasureNames
        => HiddenMeasures
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
}
