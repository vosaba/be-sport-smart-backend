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

    /// <summary>
    /// Results (G5-C7): the ticket is not Confirmed or Completed (requested, asked to move or cancelled: no visit to
    /// record). errorData: ticketId, status.
    /// </summary>
    public const string TicketNotBooked = "TicketNotBooked";

    /// <summary>Results (G5-C7): the ticket's athlete was deleted. errorData: ticketId.</summary>
    public const string AthleteRemoved = "CombineDayAthleteRemoved";

    /// <summary>
    /// Results (G5-C7): the results list is wrong. errorData: field ("results"), reason (<see cref="ResultsInvalidReasons"/>),
    /// and as the reason needs: index (0-based), measure, min, max, measures (the facility measures, comma-separated).
    /// </summary>
    public const string ResultsInvalid = "CombineDayResultsInvalid";

    /// <summary>
    /// Results (G5-C7): the day measured is wrong. errorData: field ("measuredOn"), reason
    /// (<see cref="MeasuredOnInvalidReasons"/>), and earliest / latest (YYYY-MM-DD) or measuredOn (the ticket's day).
    /// </summary>
    public const string MeasuredOnInvalid = "CombineDayMeasuredOnInvalid";

    /// <summary>
    /// Results (G5-C7): another save completed the same ticket at the same moment, so nothing of this one was kept;
    /// reload and save again (it is then a correction). errorData: ticketId.
    /// </summary>
    public const string ResultsChanged = "CombineDayResultsChanged";
}

/// <summary><c>errorData.reason</c> of <see cref="CombineDayErrorCodes.ResultsInvalid"/>.</summary>
public static class ResultsInvalidReasons
{
    /// <summary>No result, or more than there are facility measures. errorData: min, max, measures.</summary>
    public const string Count = "Count";

    /// <summary>A measure appears twice. errorData: index, measure.</summary>
    public const string Duplicate = "Duplicate";

    /// <summary>Not a facility measure (e.g. height). errorData: index, measure, measures.</summary>
    public const string NotFacility = "NotFacility";

    /// <summary>Neither a value nor DidntTest. errorData: index, measure.</summary>
    public const string Missing = "Missing";

    /// <summary>A value and a notation together. errorData: index, measure.</summary>
    public const string ValueAndNotation = "ValueAndNotation";

    /// <summary>A notation other than DidntTest (a coach is never "not sure"). errorData: index, measure.</summary>
    public const string Notation = "Notation";

    /// <summary>The value breaks the measure's rules (number, min, max). errorData: index, measure, min, max (empty when none).</summary>
    public const string Value = "Value";
}

/// <summary><c>errorData.reason</c> of <see cref="CombineDayErrorCodes.MeasuredOnInvalid"/>.</summary>
public static class MeasuredOnInvalidReasons
{
    /// <summary>Not YYYY-MM-DD (or not given while the ticket has no date).</summary>
    public const string Format = "Format";

    /// <summary>After today in the place's time zone. errorData: latest.</summary>
    public const string Future = "Future";

    /// <summary>Before the ticket's date (results come from the visit). errorData: earliest.</summary>
    public const string BeforeVisit = "BeforeVisit";

    /// <summary>The ticket already has results of another day; corrections use that day. errorData: measuredOn.</summary>
    public const string Locked = "Locked";

    /// <summary>Another Combine Day ticket of the athlete has its results on that day. errorData: measuredOn.</summary>
    public const string OtherTicket = "OtherTicket";
}
