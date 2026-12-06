namespace Bss.CombineDay.Services;

/// <summary>
/// Error codes of the Combine Day commands (<c>code</c> and <c>errorCode</c> in a 400 answer). Messages are fixed
/// texts: they name the field, never repeat a value (every error message is logged).
/// </summary>
public static class CombineDayErrorCodes
{
    /// <summary>Create: 0 athletes, or more than <c>CombineDay:MaxAthletesPerRequest</c>. errorData: field, min, max.</summary>
    public const string AthletesInvalid = "CombineDayAthletesInvalid";

    /// <summary>Create: the ZIP code is not 3 to 10 letters, digits, spaces or hyphens. errorData: field.</summary>
    public const string ZipInvalid = "ZipInvalid";

    /// <summary>Create, ask to move: preferred days are not 1 to 7 of Mon … Sun. errorData: field.</summary>
    public const string PreferredDaysInvalid = "PreferredDaysInvalid";

    /// <summary>Create: the phone is not 7 to 20 characters of digits, spaces, + - ( ) with at least 7 digits. errorData: field.</summary>
    public const string PhoneInvalid = "PhoneInvalid";

    /// <summary>
    /// Create: an athlete already has an open ticket. errorData: <c>athleteIds</c> ("id,id") and <c>requestedOn</c>
    /// (their request dates, YYYY-MM-DD, in the same order).
    /// </summary>
    public const string AlreadyRequested = "CombineDayAlreadyRequested";

    /// <summary>Create: the parent's 6th request in 24 hours (a business rule, not the 429 rate limit). errorData: max, hours.</summary>
    public const string RequestLimit = "CombineDayRequestLimit";

    /// <summary>Ask to move, cancel: a ticket's start time has passed. errorData: ticketIds.</summary>
    public const string TooLate = "CombineDayTooLate";

    /// <summary>
    /// Ask to move, cancel (parent); confirm, cancel (staff): a named ticket is not open (completed or cancelled), or none
    /// is open. errorData: ticketIds.
    /// </summary>
    public const string TicketNotOpen = "TicketNotOpen";

    /// <summary>
    /// Cancel: the reason is not one of the allowed ones (parent: DateDoesntWork, NoLongerNeeded, Other or none; staff:
    /// NotInArea, CouldNotReach or Other, required). errorData: field, reasons.
    /// </summary>
    public const string ReasonInvalid = "CancelReasonInvalid";

    /// <summary>Staff list: the filter is not Open, Upcoming, AwaitingResults, Completed, Cancelled or All. errorData: field, filters.</summary>
    public const string FilterInvalid = "CombineDayFilterInvalid";

    /// <summary>Mark contacted: the note is longer than 500 characters. errorData: field, maxLength.</summary>
    public const string StaffNoteInvalid = "StaffNoteInvalid";

    /// <summary>
    /// Confirm: the date is missing, not YYYY-MM-DD, or before today in the place's time zone. errorData: field, today
    /// (that zone's date, YYYY-MM-DD, when the zone is known).
    /// </summary>
    public const string DateInvalid = "CombineDayDateInvalid";

    /// <summary>Confirm: the start time is missing or not HH:mm. errorData: field.</summary>
    public const string StartTimeInvalid = "CombineDayStartTimeInvalid";

    /// <summary>Confirm: the time zone is not one this server knows (an IANA id such as America/New_York). errorData: field.</summary>
    public const string TimeZoneUnknown = "TimeZoneUnknown";

    /// <summary>Confirm: the place name (1 to 100) or the address (1 to 200) is missing or too long. errorData: field, maxLength.</summary>
    public const string PlaceInvalid = "CombineDayPlaceInvalid";
}
