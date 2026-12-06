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
}
