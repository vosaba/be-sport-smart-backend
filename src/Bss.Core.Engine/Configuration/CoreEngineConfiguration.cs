using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Core.Engine.Configuration;

public enum MeasureRequirementsCheckMode
{
    Direct,
    Inherited,
    None
}

[Configuration]
public class CoreEngineConfiguration
{
    public MeasureRequirementsCheckMode MeasureRequirementsCheckMode { get; set; } = MeasureRequirementsCheckMode.Direct;

    /// <summary>What each sport uses (G2-C2): level thresholds and the refresh job's retries.</summary>
    public SportProfileConfiguration SportProfile { get; set; } = new();
}

/// <summary>
/// Section <c>CoreEngine:SportProfile</c>. A measure's level comes from its sensitivity relative to the sport's most
/// sensitive measure (<c>ratio</c>): at least <see cref="ALotRatio"/> is 3 ("a lot"), at least
/// <see cref="SomeRatio"/> is 2 ("some"), at least <see cref="ALittleRatio"/> is 1 ("a little"), else 0.
/// </summary>
public class SportProfileConfiguration
{
    public double ALotRatio { get; set; } = 0.50;

    public double SomeRatio { get; set; } = 0.20;

    public double ALittleRatio { get; set; } = 0.02;

    public static readonly int[] DefaultRetryDelaysInSeconds = [30, 120, 600];

    /// <summary>
    /// Waits before the refresh job's retries when a run can't publish (the engine isn't loaded yet, or a sport fails
    /// every reference athlete). After the last retry a run publishes the sports that profiled. Empty means
    /// <see cref="DefaultRetryDelaysInSeconds"/> (an array default would be appended to by the configuration binder).
    /// </summary>
    public int[] RetryDelaysInSeconds { get; set; } = [];

    public TimeSpan[] EffectiveRetryDelays
        => [.. (RetryDelaysInSeconds.Length > 0 ? RetryDelaysInSeconds : DefaultRetryDelaysInSeconds).Select(x => TimeSpan.FromSeconds(x))];

    public static readonly string[] DefaultProfileMeasures = ["age", "gender"];

    /// <summary>
    /// Measures filled in from the athlete's profile rather than measured in a box (age and gender). Their level stays
    /// what the formula gives, but "what counts most" names the top two measured boxes, which a parent can act on
    /// (architect decision 17). Empty means <see cref="DefaultProfileMeasures"/>.
    /// </summary>
    public string[] ProfileMeasures { get; set; } = [];

    public IReadOnlySet<string> EffectiveProfileMeasures
        => new HashSet<string>(ProfileMeasures.Length > 0 ? ProfileMeasures : DefaultProfileMeasures, StringComparer.Ordinal);
}
