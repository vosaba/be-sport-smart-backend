using System.Globalization;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Errors.Abstractions;

namespace Bss.CombineDay.Services;

/// <summary>
/// Checks and normalises what a parent types. Every error names the field (<c>errorData.field</c>) and never repeats
/// the value: error messages are logged, and a phone number or a ZIP code must not reach the log.
/// </summary>
public static class CombineDayInputRules
{
    public const int ZipMinLength = 3;
    public const int PhoneMinLength = 7;
    public const int PhoneMaxLength = 20;
    public const int PhoneMinDigits = 7;

    /// <summary>3 to 10 letters, digits, spaces or hyphens; trimmed and upper-cased.</summary>
    public static string Zip(string? zip)
    {
        var value = (zip ?? string.Empty).Trim().ToUpperInvariant();
        if (value.Length < ZipMinLength || value.Length > CombineDayRequest.ZipMaxLength
            || !value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' or '-'))
        {
            throw Error("Type a ZIP code: 3 to 10 letters, digits, spaces or hyphens.", CombineDayErrorCodes.ZipInvalid, "zip", new()
            {
                ["minLength"] = ZipMinLength.ToString(CultureInfo.InvariantCulture),
                ["maxLength"] = CombineDayRequest.ZipMaxLength.ToString(CultureInfo.InvariantCulture),
            });
        }

        return value;
    }

    /// <summary>1 to 7 of Mon Tue Wed Thu Fri Sat Sun (any case; repeats ignored), returned in week order.</summary>
    public static IReadOnlyList<string> PreferredDays(IEnumerable<string?>? days)
    {
        var given = (days ?? []).Select(x => (x ?? string.Empty).Trim()).ToList();
        var known = CombineDayDays.All.Where(d => given.Any(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase))).ToList();

        if (given.Count == 0 || known.Count == 0
            || given.Any(x => !CombineDayDays.All.Contains(x, StringComparer.OrdinalIgnoreCase)))
        {
            throw Error("Pick at least one day: Mon, Tue, Wed, Thu, Fri, Sat or Sun.", CombineDayErrorCodes.PreferredDaysInvalid, "preferredDays", new()
            {
                ["days"] = string.Join(",", CombineDayDays.All),
            });
        }

        return known;
    }

    /// <summary>
    /// 7 to 20 characters of digits, spaces, + - ( ), with at least 7 digits; stored as '+' (when it comes first) and
    /// the digits: "+1 555 0100" → "+15550100".
    /// </summary>
    public static string Phone(string? phone)
    {
        var value = (phone ?? string.Empty).Trim();
        var digits = value.Count(char.IsAsciiDigit);
        if (value.Length < PhoneMinLength || value.Length > PhoneMaxLength || digits < PhoneMinDigits
            || !value.All(c => char.IsAsciiDigit(c) || c is ' ' or '+' or '-' or '(' or ')'))
        {
            throw Error("Type a phone number with 7 digits or more.", CombineDayErrorCodes.PhoneInvalid, "phone", new()
            {
                ["minDigits"] = PhoneMinDigits.ToString(CultureInfo.InvariantCulture),
                ["maxLength"] = PhoneMaxLength.ToString(CultureInfo.InvariantCulture),
            });
        }

        return (value.StartsWith('+') ? "+" : string.Empty) + new string(value.Where(char.IsAsciiDigit).ToArray());
    }

    /// <summary>The parent's optional cancel reason: null, DateDoesntWork, NoLongerNeeded or Other.</summary>
    public static CombineDayParentReason? ParentReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        if (Enum.TryParse<CombineDayParentReason>(reason.Trim(), ignoreCase: false, out var parsed)
            && Enum.IsDefined(parsed) && !int.TryParse(reason, out _))
        {
            return parsed;
        }

        throw Error("The reason is DateDoesntWork, NoLongerNeeded or Other (or none).", CombineDayErrorCodes.ReasonInvalid, "reason", new()
        {
            ["reasons"] = string.Join(",", Enum.GetNames<CombineDayParentReason>()),
        });
    }

    internal static OperationException Error(string message, string code, string field, Dictionary<string, string> data)
    {
        data["field"] = field;
        return new OperationException(message, code, data);
    }
}
