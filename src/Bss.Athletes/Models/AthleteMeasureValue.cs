namespace Bss.Athletes.Models;

/// <summary>
/// One measure of one athlete on one day: a value, or a notation (Not sure, Didn't test). Saving the same measure on
/// the same day replaces that day's row (unique per athlete, measure and day). The latest value of a measure is the row
/// with the newest <see cref="MeasuredOn"/>, then the newest <see cref="CreatedAt"/>. Written only by
/// <c>IAthleteValueWriter</c>.
/// </summary>
public class AthleteMeasureValue
{
    // For EF Core.
    private AthleteMeasureValue()
    {
    }

    public AthleteMeasureValue(Guid athleteId, string measureName, DateOnly measuredOn, string? value, string? notation, ValueSource source, DateTime now)
    {
        Id = Guid.NewGuid();
        AthleteId = athleteId;
        MeasureName = measureName;
        MeasuredOn = measuredOn;
        Replace(value, notation, source, now);
    }

    public Guid Id { get; private set; }

    public Guid AthleteId { get; private set; }

    public string MeasureName { get; private set; } = string.Empty;

    /// <summary>The value as typed (trimmed); null when <see cref="Notation"/> is set.</summary>
    public string? Value { get; private set; }

    /// <summary>Null, <see cref="Notations.NotSure"/> or <see cref="Notations.DidntTest"/>.</summary>
    public string? Notation { get; private set; }

    /// <summary>The parent's local date, sent by the client.</summary>
    public DateOnly MeasuredOn { get; private set; }

    public ValueSource Source { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public bool HasValue => Value is not null;

    /// <summary>Same measure, same day: the new entry takes this row's place (and counts as the newest).</summary>
    public void Replace(string? value, string? notation, ValueSource source, DateTime now)
    {
        Value = value;
        Notation = value is null ? notation : null;
        Source = source;
        CreatedAt = StoredTime.Of(now);
    }
}

/// <summary>Who measured a stored value.</summary>
public enum ValueSource
{
    /// <summary>Typed by the parent.</summary>
    Home,

    /// <summary>Measured by a coach at Combine Day (G5 staff commands only).</summary>
    Coach,
}

public static class Notations
{
    public const string NotSure = "NotSure";
    public const string DidntTest = "DidntTest";

    public static readonly IReadOnlyList<string> All = [NotSure, DidntTest];
}
