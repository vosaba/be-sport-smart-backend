using Bss.Athletes.Models;

namespace Bss.DevSeed.Services;

/// <summary>
/// The made-up accounts and family from the designs (Scorecard, Family, Standings, Growth). Every value date is
/// relative to the seed day, so the states the designs show stay true whenever the seed runs: Leo's and Mia's
/// heights are 84 days old (not due), Ava's latest is 91 days old (the only one due; the interval is 90 days).
/// On 5 Dec 2026 the dates are the designs' own: 7 Feb, 6 Jun, 5 Sep, 12 Sep and 20 Sep.
/// </summary>
internal static class SeedFamily
{
    public const string Domain = "bss-seed.test";

    public static readonly SeedAccount Parent = new("PARENT", $"dana.parker@{Domain}", "User");
    public static readonly SeedAccount SecondParent = new("NEW_PARENT", $"new.parent@{Domain}", "User");
    public static readonly SeedAccount Staff = new("STAFF", $"staff@{Domain}", "Admin");

    public static readonly SeedAccount[] Accounts = [Parent, SecondParent, Staff];

    public const string ConsentVersion = "dev-seed";

    public static readonly SeedAthlete[] Athletes =
    [
        new("Leo", 2012, 3, "Male", "blue", [new AthletePlay("volleyball", "volleyball_setter")],
        [
            new(-84, "height", "172"), new(-84, "weight", "58"), new(-84, "wing_span", "176"),
            new(-84, "somatotype", "Ectomorph"), // "Lean build"
            new(-84, "jawline", "U-shape"),      // "Oval"
            new(-84, "blood_type", null, Notations.NotSure),
            new(-76, "resting_hr", null, Notations.NotSure), new(-76, "long_jump", "205"),
        ]),
        new("Mia", 2015, 8, "Female", "red", [new AthletePlay("volleyball", null)],
        [
            new(-84, "height", "148"), new(-84, "weight", "38"), new(-84, "wing_span", "151"),
            new(-84, "somatotype", "Mesomorph"), // "Medium build"
            new(-84, "jawline", null, Notations.NotSure),
            new(-84, "blood_type", null, Notations.NotSure),
            new(-76, "resting_hr", "78"), new(-76, "long_jump", "162"),
        ]),
        new("Ava", 2017, 1, "Female", "green", [new AthletePlay("swimming", null)],
        [
            new(-301, "height", "131.9"),
            new(-182, "height", "133.8"),
            new(-91, "height", "135.2"), new(-91, "weight", "30.5"),
            new(-91, "wing_span", null, Notations.NotSure),
        ]),
    ];
}

/// <summary>A seed account; <see cref="Key"/> names its lines in the credentials file (SEED_{Key}_EMAIL, _PASSWORD).</summary>
internal sealed record SeedAccount(string Key, string Email, string Role)
{
    public string EmailKey => $"SEED_{Key}_EMAIL";

    public string PasswordKey => $"SEED_{Key}_PASSWORD";
}

internal sealed record SeedAthlete(
    string Name, int BirthYear, int BirthMonth, string Gender, string Colour, AthletePlay[] Plays, SeedValue[] Values);

internal sealed record SeedValue(int DaysFromSeedDay, string Measure, string? Value, string? Notation = null);
