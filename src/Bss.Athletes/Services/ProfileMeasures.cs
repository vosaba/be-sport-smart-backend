using Bss.Athletes.Configuration;
using Bss.Athletes.Models;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Services;

/// <summary>
/// Age and gender come from the profile, never from the scorecard. This reads their rules from the measure
/// config (recorded 2026-12-05: <c>age</c> Number, options 8, 8.5 … 18, MinValue 5, MaxValue 18; <c>gender</c> options
/// Male, Female) and turns a profile into their values.
/// </summary>
public class ProfileMeasures(
    ILocalCacheCollection<Measure> measureCache,
    IOptions<AthletesConfiguration> options,
    TimeProvider timeProvider)
{
    private AthletesConfiguration Config => options.Value;

    public string AgeMeasureName => Config.AgeMeasure;

    public string GenderMeasureName => Config.GenderMeasure;

    public bool IsProfileMeasure(string measureName)
        => measureName == Config.AgeMeasure || measureName == Config.GenderMeasure;

    public DateOnly Today => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

    public Measure? AgeMeasure => measureCache.Get(x => x.Name == Config.AgeMeasure && !x.Disabled);

    public Measure? GenderMeasure => measureCache.Get(x => x.Name == Config.GenderMeasure && !x.Disabled);

    /// <summary>The ages a profile may have today (the age measure's MinValue and MaxValue: 5 to 18).</summary>
    public (double Min, double Max) AgeRange
    {
        get
        {
            var measure = AgeMeasure;
            return (measure?.MinValue ?? Config.DefaultMinAge, measure?.MaxValue ?? Config.DefaultMaxAge);
        }
    }

    public IReadOnlyList<string> GenderOptions
    {
        get
        {
            var options = GenderMeasure?.Options;
            return options is { Length: > 0 } ? options : Config.DefaultGenders;
        }
    }

    /// <summary>
    /// The age value for the formulas: the half-year age when it is one of the age measure's options (or, for a
    /// measure without options, within its min and max); null when it isn't ("ageOutOfRange": evaluated without age).
    /// </summary>
    public string? AgeForFormulas(Athlete athlete, DateOnly today)
    {
        var measure = AgeMeasure;
        if (measure is null)
        {
            return null;
        }

        var age = AgeRule.HalfYearAge(athlete.BirthYear, athlete.BirthMonth, today);

        if (measure.Options.Length > 0)
        {
            return measure.Options.FirstOrDefault(x => MeasureNumber.TryParse(x, out var option) && option == age);
        }

        var (min, max) = AgeRange;
        return age >= min && age <= max ? AgeRule.Format(age) : null;
    }

    /// <summary>The age shown as the profile's age value: the half-year age, in range or not.</summary>
    public string DisplayAge(Athlete athlete, DateOnly today)
        => AgeRule.Format(AgeRule.HalfYearAge(athlete.BirthYear, athlete.BirthMonth, today));
}
