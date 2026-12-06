using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Athletes.Configuration;

/// <summary>Section <c>Athletes</c>. Defaults are the agreed values; config can override them.</summary>
[Configuration]
public class AthletesConfiguration
{
    /// <summary>
    /// The one re-measure interval (README open question 3): a height is due again this many days after the last one.
    /// Sent to the frontend by GetAthletes; G1, G3 and G5 use it.
    /// </summary>
    public int RemeasureAfterDays { get; set; } = 90;

    public int MaxAthletesPerParent { get; set; } = 10;

    /// <summary>The most values one SaveAthleteValues call (or one writer call) may carry.</summary>
    public int MaxValuesPerSave { get; set; } = 40;

    /// <summary>The measure filled from the profile's birth year and month.</summary>
    public string AgeMeasure { get; set; } = "age";

    /// <summary>The measure filled from the profile's gender.</summary>
    public string GenderMeasure { get; set; } = "gender";

    /// <summary>The measure behind "time to measure again" (<c>lastHeightOn</c>).</summary>
    public string HeightMeasure { get; set; } = "height";

    /// <summary>The metrics EvaluateAthlete returns (Growth). Other metrics are formula helpers, not shown.</summary>
    public string[] Metrics { get; set; } = ["bmi", "bmi_at_18", "height_at_18"];

    /// <summary>Used only if the age measure has no MinValue (today: 5).</summary>
    public double DefaultMinAge { get; set; } = 5;

    /// <summary>Used only if the age measure has no MaxValue (today: 18).</summary>
    public double DefaultMaxAge { get; set; } = 18;

    /// <summary>Used only if the gender measure has no options (today: Male, Female).</summary>
    public string[] DefaultGenders { get; set; } = ["Male", "Female"];
}
