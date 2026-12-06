using System.Globalization;
using Bss.CombineDay.Models;

namespace Bss.CombineDay.Services;

/// <summary>
/// Checks what staff type (G5-C6). As for parents, every error names the field (<c>errorData.field</c>) and never
/// repeats the value: error messages are logged.
/// </summary>
public static class CombineDayStaffInputRules
{
    /// <summary>The reasons staff may give: NotInArea, CouldNotReach or Other (required).</summary>
    public static readonly IReadOnlyList<CombineDayCancelReason> StaffReasons =
        [CombineDayCancelReason.NotInArea, CombineDayCancelReason.CouldNotReach, CombineDayCancelReason.Other];

    public static CombineDayCancelReason StaffReason(string? reason)
    {
        var value = (reason ?? string.Empty).Trim();
        var match = StaffReasons.Where(x => x.ToString() == value).ToList();
        if (match.Count == 1)
        {
            return match[0];
        }

        throw CombineDayInputRules.Error(
            "The reason is NotInArea, CouldNotReach or Other.", CombineDayErrorCodes.ReasonInvalid, "reason", new()
            {
                ["reasons"] = string.Join(",", StaffReasons),
            });
    }

    /// <summary>Null keeps the note; otherwise trimmed (empty clears it), at most 500 characters.</summary>
    public static string? StaffNote(string? note)
    {
        if (note is null)
        {
            return null;
        }

        var value = note.Trim();
        if (value.Length > CombineDayRequest.StaffNoteMaxLength)
        {
            throw CombineDayInputRules.Error(
                $"Keep the note to {CombineDayRequest.StaffNoteMaxLength} characters.", CombineDayErrorCodes.StaffNoteInvalid, "note", new()
                {
                    ["maxLength"] = CombineDayRequest.StaffNoteMaxLength.ToString(CultureInfo.InvariantCulture),
                });
        }

        return value;
    }

    /// <summary>Open (the default), Upcoming, AwaitingResults, Completed, Cancelled or All (any case).</summary>
    public static CombineDayStaffFilter Filter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return CombineDayStaffFilter.Open;
        }

        if (Enum.TryParse<CombineDayStaffFilter>(filter.Trim(), ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed) && !int.TryParse(filter, out _))
        {
            return parsed;
        }

        throw CombineDayInputRules.Error(
            "The filter is Open, Upcoming, AwaitingResults, Completed, Cancelled or All.", CombineDayErrorCodes.FilterInvalid, "filter", new()
            {
                ["filters"] = string.Join(",", Enum.GetNames<CombineDayStaffFilter>()),
            });
    }

    /// <summary>
    /// The date (YYYY-MM-DD, today or later in the place's zone), the start time (HH:mm), the zone (an IANA id this
    /// server knows; <paramref name="defaultTimeZoneId"/> when not given), the place name (1 to 100) and the address
    /// (1 to 200), trimmed.
    /// </summary>
    public static CombineDaySchedule Schedule(
        string? scheduledOn,
        string? startTime,
        string? timeZoneId,
        string? placeName,
        string? placeAddress,
        string defaultTimeZoneId,
        DateTime nowUtc)
    {
        var zoneId = string.IsNullOrWhiteSpace(timeZoneId) ? defaultTimeZoneId : timeZoneId.Trim();
        if (zoneId.Length > CombineDayTicket.TimeZoneIdMaxLength || !CombineDayTimes.TryFindZone(zoneId, out var zone))
        {
            throw CombineDayInputRules.Error(
                "Pick a known time zone, e.g. America/New_York.", CombineDayErrorCodes.TimeZoneUnknown, "timeZoneId", new());
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone));
        if (!DateOnly.TryParseExact((scheduledOn ?? string.Empty).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date < today)
        {
            throw CombineDayInputRules.Error(
                "Pick a date, today or later in the place's time zone.", CombineDayErrorCodes.DateInvalid, "scheduledOn", new()
                {
                    ["today"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                });
        }

        if (!TimeOnly.TryParseExact((startTime ?? string.Empty).Trim(), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            throw CombineDayInputRules.Error("Type the start time as HH:mm.", CombineDayErrorCodes.StartTimeInvalid, "startTime", new());
        }

        return new CombineDaySchedule(
            date,
            new TimeOnly(time.Hour, time.Minute),
            zoneId,
            Place(placeName, "placeName", CombineDayTicket.PlaceNameMaxLength),
            Place(placeAddress, "placeAddress", CombineDayTicket.PlaceAddressMaxLength));
    }

    private static string Place(string? value, string field, int maxLength)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > maxLength)
        {
            throw CombineDayInputRules.Error(
                field == "placeName" ? $"Type the place's name (up to {maxLength} characters)." : $"Type the place's address (up to {maxLength} characters).",
                CombineDayErrorCodes.PlaceInvalid,
                field,
                new() { ["maxLength"] = maxLength.ToString(CultureInfo.InvariantCulture) });
        }

        return text;
    }
}

/// <summary>
/// The staff list's filters (StaffGetCombineDayRequests). Open, Completed, Cancelled and All list requests; Upcoming
/// and AwaitingResults list tickets (the "bookings by day" view and the visits waiting for results).
/// </summary>
public enum CombineDayStaffFilter
{
    /// <summary>Requests with a ticket waiting for staff (Requested, or the parent asked to move), oldest first.</summary>
    Open,

    /// <summary>Confirmed tickets whose start is still ahead, by date, start time and place.</summary>
    Upcoming,

    /// <summary>Confirmed tickets whose start time has passed (results not complete), oldest visit first.</summary>
    AwaitingResults,

    /// <summary>Requests with no open ticket and at least one completed, newest first.</summary>
    Completed,

    /// <summary>Requests whose every ticket is cancelled, newest first.</summary>
    Cancelled,

    /// <summary>Every request, newest first.</summary>
    All,
}
