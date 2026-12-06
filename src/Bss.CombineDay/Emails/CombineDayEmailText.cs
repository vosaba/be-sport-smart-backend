using Bss.CombineDay.Models;
using Bss.Notifications.Emails;

namespace Bss.CombineDay.Emails;

/// <summary>Words the Combine Day emails share.</summary>
internal static class CombineDayEmailText
{
    /// <summary>Stands in for a value the email can no longer read (its request is gone).</summary>
    public const string Missing = "—";

    /// <summary>"Sat, Sun".</summary>
    public static string Days(IEnumerable<string> days) => string.Join(", ", days);

    /// <summary>"5 Dec" (with the year when it isn't this year's).</summary>
    public static string Date(DateOnly date, DateOnly today) => MeasureAgainEmail.ShortDate(date, today);

    /// <summary>"1 athlete", "2 athletes" (the staff subject's count).</summary>
    public static string Athletes(int count) => count == 1 ? "1 athlete" : $"{count} athletes";

    /// <summary>"boy", "girl" from the gender measure's options.</summary>
    public static string Gender(string gender) => gender switch
    {
        "Male" => "boy",
        "Female" => "girl",
        _ => gender.ToLowerInvariant(),
    };

    public static string ParentReason(CombineDayParentReason? reason) => reason switch
    {
        CombineDayParentReason.DateDoesntWork => "The date doesn’t work.",
        CombineDayParentReason.NoLongerNeeded => "We don’t need it now.",
        CombineDayParentReason.Other => "Something else.",
        _ => "No reason given.",
    };
}

/// <summary>Why a Combine Day parent email was not sent (besides the outbox's own reasons).</summary>
public static class CombineDaySkipReasons
{
    /// <summary>The request is gone (the account was closed, or the dev seed re-created its accounts).</summary>
    public const string RequestDeleted = "RequestDeleted";
}
