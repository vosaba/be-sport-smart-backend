using System.Globalization;

namespace Bss.Athletes.Services;

/// <summary>
/// The age rule shared with the frontend (tests/fixtures/age-cases.json in both repos). The profile has a birth year
/// and month, no day: the birthday counts from the 1st of the birth month. "Today" is a parameter (the server passes
/// its UTC date, the browser its local date).
/// - age in months = (year − birth year) × 12 + (month − birth month)
/// - whole years (what pages show, "11 yrs") = floor(months / 12)
/// - the age sent to the formulas = floored to the half year: floor(months / 6) / 2 (11 years 7 months → 11.5)
/// </summary>
public static class AgeRule
{
    public static int AgeInMonths(int birthYear, int birthMonth, DateOnly today)
        => (today.Year - birthYear) * 12 + (today.Month - birthMonth);

    public static int AgeYears(int birthYear, int birthMonth, DateOnly today)
        => FloorDiv(AgeInMonths(birthYear, birthMonth, today), 12);

    public static double HalfYearAge(int birthYear, int birthMonth, DateOnly today)
        => FloorDiv(AgeInMonths(birthYear, birthMonth, today), 6) / 2.0;

    /// <summary>A half-year age as the formulas' option text: 11 → "11", 11.5 → "11.5".</summary>
    public static string Format(double halfYearAge) => halfYearAge.ToString("0.#", CultureInfo.InvariantCulture);

    private static int FloorDiv(int value, int divisor)
        => (int)Math.Floor(value / (double)divisor);
}
