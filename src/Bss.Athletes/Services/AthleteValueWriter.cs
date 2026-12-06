using System.Data.Common;
using System.Globalization;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Athletes.Services;

/// <summary>
/// The one writer of value rows (see <see cref="IAthleteValueWriter"/>).
/// Home values (parents): only measures a signed-in parent can measure; never facility measures (coach results only),
/// UserReadonly measures, or age and gender (they come from the profile). Coach values (G5 staff): any enabled measure
/// except age and gender.
/// Dates: not before the athlete's birth month, not after UTC today + 1 day (the parent's local date may be ahead of
/// UTC in the evening east of it).
/// </summary>
internal class AthleteValueWriter(
    IAthletesDbContext dbContext,
    ILocalCacheCollection<Measure> measureCache,
    IMeasureValueService measureValueService,
    ProfileMeasures profileMeasures,
    IOptions<AthletesConfiguration> options,
    TimeProvider timeProvider)
    : IAthleteValueWriter
{
    private const string UniqueViolation = "23505";

    public async Task WriteAsync(Athlete athlete, IEnumerable<AthleteValueInput> values, ValueSource source, CancellationToken ct)
    {
        var inputs = values.ToList();
        var max = options.Value.MaxValuesPerSave;
        if (inputs.Count > max)
        {
            throw new OperationException($"At most {max} values can be saved at once.", AthleteErrorCodes.TooManyValues,
                new Dictionary<string, string> { ["max"] = max.ToString(CultureInfo.InvariantCulture) });
        }

        var entries = Check(athlete, inputs, source);
        if (entries.Count == 0)
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var added = await StageAsync(athlete, entries, source, now, ct);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: UniqueViolation })
        {
            // Another save of the same measure and day got in first: write over its row instead.
            foreach (var row in added)
            {
                dbContext.Detach(row);
            }

            await StageAsync(athlete, entries, source, now, ct);
            await dbContext.SaveChangesAsync(ct);
        }
    }

    private List<AthleteValueInput> Check(Athlete athlete, List<AthleteValueInput> inputs, ValueSource source)
    {
        var earliest = new DateOnly(athlete.BirthYear, athlete.BirthMonth, 1);
        var latest = profileMeasures.Today.AddDays(1);
        var entries = new List<AthleteValueInput>();

        foreach (var input in inputs)
        {
            var measureName = input.Measure ?? string.Empty;
            var measure = CheckMeasure(measureName, source);
            var data = new Dictionary<string, string> { ["measure"] = measure.Name };

            var value = string.IsNullOrWhiteSpace(input.Value) ? null : input.Value.Trim();
            var notation = string.IsNullOrWhiteSpace(input.Notation) ? null : input.Notation;

            if (value is null && notation is null)
            {
                // An empty value is ignored, as in the stateless evaluation: blank strings are never stored.
                continue;
            }

            if (value is not null && notation is not null)
            {
                throw new OperationException("Send a value or a notation, not both.", AthleteErrorCodes.ValueAndNotation, data);
            }

            if (notation is not null && !Notations.All.Contains(notation))
            {
                throw new OperationException("The notation must be NotSure or DidntTest.", AthleteErrorCodes.NotationInvalid, data);
            }

            if (value is not null)
            {
                try
                {
                    measureValueService.EnsureValid(measure, value);
                }
                catch (OperationException)
                {
                    // The rule's own message repeats the value; this one names only the measure.
                    throw new OperationException($"The value for '{measure.Name}' is not valid.", AthleteErrorCodes.ValueInvalid,
                        new Dictionary<string, string>(data)
                        {
                            ["min"] = measure.MinValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                            ["max"] = measure.MaxValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                        });
                }
            }

            if (input.MeasuredOn < earliest || input.MeasuredOn > latest)
            {
                throw new OperationException("The date is before the birth month or too far ahead.", AthleteErrorCodes.MeasuredOnInvalid,
                    new Dictionary<string, string>(data)
                    {
                        ["earliest"] = earliest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ["latest"] = latest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    });
            }

            if (entries.Any(x => x.Measure == measure.Name && x.MeasuredOn == input.MeasuredOn))
            {
                throw new OperationException("The same measure and day appear twice.", AthleteErrorCodes.DuplicateValue, data);
            }

            entries.Add(new AthleteValueInput(measure.Name, value, notation, input.MeasuredOn));
        }

        return entries;
    }

    private Measure CheckMeasure(string measureName, ValueSource source)
    {
        var data = new Dictionary<string, string> { ["measure"] = measureName };

        if (profileMeasures.IsProfileMeasure(measureName))
        {
            throw new OperationException("Age and gender come from the athlete's profile.", AthleteErrorCodes.ProfileMeasure, data);
        }

        var measure = measureCache.Get(x => x.Name == measureName);
        if (measure is null || measure.Disabled)
        {
            throw new OperationException("Unknown measure.", AthleteErrorCodes.UnknownMeasure, data);
        }

        if (source == ValueSource.Coach)
        {
            return measure;
        }

        if (measure.Availability.HasFlag(MeasureAvailability.Facility))
        {
            throw new OperationException("This measure is taken by a coach at a facility.", AthleteErrorCodes.FacilityMeasure, data);
        }

        if (measure.Availability.HasFlag(MeasureAvailability.UserReadonly))
        {
            throw new OperationException("This measure can't be changed by a parent.", AthleteErrorCodes.ReadonlyMeasure, data);
        }

        if (!measure.IsMeasurableByUser(isSignedIn: true))
        {
            throw new OperationException("Unknown measure.", AthleteErrorCodes.UnknownMeasure, data);
        }

        return measure;
    }

    /// <summary>Same measure and day: replace that row; otherwise add one. Returns the rows added.</summary>
    private async Task<List<AthleteMeasureValue>> StageAsync(
        Athlete athlete, List<AthleteValueInput> entries, ValueSource source, DateTime now, CancellationToken ct)
    {
        var names = entries.Select(x => x.Measure).Distinct().ToList();
        var days = entries.Select(x => x.MeasuredOn).Distinct().ToList();

        var existing = await dbContext.AthleteMeasureValues
            .Where(x => x.AthleteId == athlete.Id && names.Contains(x.MeasureName) && days.Contains(x.MeasuredOn))
            .ToListAsync(ct);

        var added = new List<AthleteMeasureValue>();
        foreach (var entry in entries)
        {
            var row = existing.FirstOrDefault(x => x.MeasureName == entry.Measure && x.MeasuredOn == entry.MeasuredOn);
            if (row is not null)
            {
                row.Replace(entry.Value, entry.Notation, source, now);
                continue;
            }

            row = new AthleteMeasureValue(athlete.Id, entry.Measure, entry.MeasuredOn, entry.Value, entry.Notation, source, now);
            dbContext.Push(row);
            added.Add(row);
        }

        return added;
    }
}
