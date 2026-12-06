using System.Text.RegularExpressions;
using Bss.Athletes.Dto;
using Bss.Athletes.Models;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Infrastructure.Errors.Abstractions;
using System.Globalization;

namespace Bss.Athletes.Services;

/// <summary>
/// Checks a profile for CreateAthlete and UpdateAthlete. Error messages are fixed texts: they never repeat what was
/// sent (the name must not reach the logs, which record every error message).
/// </summary>
public partial class AthleteProfileRules(ProfileMeasures profileMeasures, ISportCatalogService sportCatalog)
{
    public const int NameMaxLength = 40;
    public const int MaxPlays = 5;
    public const int MaxKeyLength = 64;
    public const int ConsentVersionMaxLength = 32;
    public const int OldestBirthYearOffset = 25;

    /// <param name="existing">The athlete being updated; null on create.</param>
    public AthleteProfile Check(
        string? name,
        int birthYear,
        int birthMonth,
        string? gender,
        string? colour,
        IReadOnlyCollection<AthletePlayDto>? plays,
        Athlete? existing)
    {
        var today = profileMeasures.Today;

        var trimmedName = (name ?? string.Empty).Trim();
        if (trimmedName.Length is 0 or > NameMaxLength || trimmedName.Any(char.IsControl))
        {
            throw Error($"The name must be 1 to {NameMaxLength} characters.", AthleteErrorCodes.NameInvalid,
                new() { ["maxLength"] = NameMaxLength.ToString(CultureInfo.InvariantCulture) });
        }

        if (birthMonth is < 1 or > 12 || birthYear < today.Year - OldestBirthYearOffset)
        {
            throw Error("The birth year or month is not valid.", AthleteErrorCodes.BirthDateInvalid, new()
            {
                ["minYear"] = (today.Year - OldestBirthYearOffset).ToString(CultureInfo.InvariantCulture),
                ["maxYear"] = today.Year.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (birthYear > today.Year || birthYear == today.Year && birthMonth > today.Month)
        {
            throw Error("The birth month is in the future.", AthleteErrorCodes.BirthDateInFuture, new());
        }

        // An athlete who ages out later keeps working (evaluated without age), so an update that keeps the birth date
        // is not refused for the age; a new or changed birth date must give an age the formulas cover.
        var birthDateChanged = existing is null || existing.BirthYear != birthYear || existing.BirthMonth != birthMonth;
        if (birthDateChanged)
        {
            var age = AgeRule.HalfYearAge(birthYear, birthMonth, today);
            var (min, max) = profileMeasures.AgeRange;
            if (age < min || age > max)
            {
                throw Error("The age is outside the range the formulas cover.", AthleteErrorCodes.AgeOutOfRange, new()
                {
                    ["minAge"] = AgeRule.Format(min),
                    ["maxAge"] = AgeRule.Format(max),
                });
            }
        }

        var genders = profileMeasures.GenderOptions;
        if (gender is null || !genders.Contains(gender))
        {
            throw Error("The gender is not one of the options.", AthleteErrorCodes.GenderInvalid,
                new() { ["options"] = string.Join(",", genders) });
        }

        if (colour is null || !AthleteColours.All.Contains(colour))
        {
            throw Error("The colour is not one of the athlete colours.", AthleteErrorCodes.ColourInvalid,
                new() { ["options"] = string.Join(",", AthleteColours.All) });
        }

        var checkedPlays = CheckPlays(plays);
        CheckPlaysAgainstCatalogue(checkedPlays);

        return new AthleteProfile(trimmedName, birthYear, birthMonth, gender, colour, checkedPlays);
    }

    public static string CheckConsentVersion(string? consentVersion)
    {
        var version = consentVersion?.Trim() ?? string.Empty;
        if (version.Length is 0 or > ConsentVersionMaxLength)
        {
            throw Error("Consent is required to add an athlete.", AthleteErrorCodes.ConsentRequired, new());
        }

        return version;
    }

    /// <summary>The shape: at most 5, lower-case keys, no repeated entry (the catalogue check follows).</summary>
    private static List<AthletePlay> CheckPlays(IReadOnlyCollection<AthletePlayDto>? plays)
    {
        var result = new List<AthletePlay>();
        if (plays is null)
        {
            return result;
        }

        if (plays.Count > MaxPlays)
        {
            throw PlaysError();
        }

        foreach (var play in plays)
        {
            if (play is null || !IsKey(play.Sport) || play.Position is not null && !IsKey(play.Position))
            {
                throw PlaysError();
            }

            var entry = new AthletePlay(play.Sport, play.Position);
            if (result.Contains(entry))
            {
                throw PlaysError();
            }

            result.Add(entry);
        }

        return result;
    }

    /// <summary>
    /// Each entry against the sport catalogue (01-base B4): the sport is a catalogue row key, and a position is one of
    /// that row's position keys (computation names, never a short form). Refused with <c>PlaysInvalid</c> and
    /// <c>errorData.reason</c> <c>UnknownSport</c> or <c>UnknownPosition</c>. While the catalogue is still loading,
    /// the retryable 503 <c>CatalogNotReady</c>, never "unknown sport". No entries: nothing to check.
    /// </summary>
    private void CheckPlaysAgainstCatalogue(IReadOnlyList<AthletePlay> plays)
    {
        if (plays.Count == 0)
        {
            return;
        }

        // Parents are signed in: the catalogue of the sports a signed-in parent's athletes are ranked in.
        var catalog = sportCatalog.Get(isSignedIn: true);

        for (var index = 0; index < plays.Count; index++)
        {
            var play = plays[index];
            var sport = catalog.FindSport(play.Sport);
            if (sport is null)
            {
                throw Error("Plays: a sport is not in the sport catalogue.", AthleteErrorCodes.PlaysInvalid, new()
                {
                    ["reason"] = PlaysInvalidReasons.UnknownSport,
                    ["index"] = index.ToString(CultureInfo.InvariantCulture),
                    ["sport"] = play.Sport,
                });
            }

            if (play.Position is not null && sport.FindPosition(play.Position) is null)
            {
                throw Error("Plays: a position is not one of its sport's positions.", AthleteErrorCodes.PlaysInvalid, new()
                {
                    ["reason"] = PlaysInvalidReasons.UnknownPosition,
                    ["index"] = index.ToString(CultureInfo.InvariantCulture),
                    ["sport"] = play.Sport,
                    ["position"] = play.Position,
                    // The sport's position keys, comma-separated; empty for a sport without positions.
                    ["positions"] = string.Join(",", sport.Positions.Select(x => x.Key)),
                });
            }
        }
    }

    private static bool IsKey(string? key) => key is { Length: > 0 and <= MaxKeyLength } && Key().IsMatch(key);

    private static OperationException PlaysError()
        => Error($"Plays: at most {MaxPlays} entries of catalogue keys (a-z, 0-9, _), none repeated.", AthleteErrorCodes.PlaysInvalid,
            new()
            {
                ["reason"] = PlaysInvalidReasons.Shape,
                ["max"] = MaxPlays.ToString(CultureInfo.InvariantCulture),
            });

    private static OperationException Error(string message, string code, Dictionary<string, string> data)
        => new(message, code, data);

    [GeneratedRegex(@"^[a-z0-9_]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Key();
}
