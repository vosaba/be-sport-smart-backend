namespace Bss.Athletes.Services;

/// <summary>Error codes (<c>errorCode</c> and <c>code</c> in a 400 answer). Messages never contain the athlete's name.</summary>
public static class AthleteErrorCodes
{
    public const string NameInvalid = "NameInvalid";
    public const string BirthDateInvalid = "BirthDateInvalid";
    public const string BirthDateInFuture = "BirthDateInFuture";
    public const string AgeOutOfRange = "AgeOutOfRange";
    public const string GenderInvalid = "GenderInvalid";
    public const string ColourInvalid = "ColourInvalid";
    public const string PlaysInvalid = "PlaysInvalid";
    public const string ConsentRequired = "ConsentRequired";
    public const string AthleteLimitReached = "AthleteLimitReached";

    public const string TooManyValues = "TooManyValues";
    public const string UnknownMeasure = "UnknownMeasure";
    public const string FacilityMeasure = "FacilityMeasure";
    public const string ReadonlyMeasure = "ReadonlyMeasure";
    public const string ProfileMeasure = "ProfileMeasure";
    public const string ValueInvalid = "ValueInvalid";
    public const string NotationInvalid = "NotationInvalid";
    public const string ValueAndNotation = "ValueAndNotation";
    public const string MeasuredOnInvalid = "MeasuredOnInvalid";
    public const string DuplicateValue = "DuplicateValue";

    /// <summary>
    /// CreateAthleteShareLink without <c>replace</c> while the athlete's read-only link is on (G6-C5). errorData:
    /// <c>createdOn</c> (YYYY-MM-DD) when known.
    /// </summary>
    public const string ShareLinkActive = "ShareLinkActive";
}

/// <summary><c>errorData.reason</c> of a <see cref="AthleteErrorCodes.PlaysInvalid"/> answer.</summary>
public static class PlaysInvalidReasons
{
    /// <summary>More than 5 entries, a key that isn't lower-case a-z, 0-9 and _, or an entry repeated (B2's check).</summary>
    public const string Shape = "Shape";

    /// <summary>The sport isn't a catalogue row key. errorData: index, sport.</summary>
    public const string UnknownSport = "UnknownSport";

    /// <summary>
    /// The position isn't one of the sport's positions (or the sport has none). errorData: index, sport, position,
    /// positions (the sport's position keys, comma-separated).
    /// </summary>
    public const string UnknownPosition = "UnknownPosition";
}
