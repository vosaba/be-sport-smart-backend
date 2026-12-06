using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.CombineDay.Configuration;

/// <summary>Section <c>CombineDay</c> (G5-C5; G5-C6 adds the staff side's keys).</summary>
[Configuration]
public class CombineDayConfiguration
{
    /// <summary>The most athletes one request may cover.</summary>
    public int MaxAthletesPerRequest { get; set; } = 10;

    /// <summary>A parent creates at most this many requests in 24 hours (then 400 <c>CombineDayRequestLimit</c>).</summary>
    public int MaxRequestsPerDay { get; set; } = 5;

    /// <summary>GetCombineDayRequests lists the requests of the last this many months (and any with an open ticket).</summary>
    public int ListMonths { get; set; } = 12;

    /// <summary>
    /// The time zone staff confirm in unless they pick another (IANA id), and StaffGetCombineDayRequests'
    /// <c>defaultTimeZoneId</c> (G5-C6; README question 1 of G5).
    /// </summary>
    public string DefaultTimeZone { get; set; } = "America/New_York";

    /// <summary>
    /// "Combine Day is tomorrow" goes out from this local time (HH:mm, in the ticket's time zone) the day before
    /// (<c>CombineDayReminderJob</c>, hourly at minute 5).
    /// </summary>
    public string ReminderLocalTime { get; set; } = "10:00";

    /// <summary>StaffGetCombineDayRequests: rows per page when <c>take</c> is not given.</summary>
    public int StaffListDefaultTake { get; set; } = 50;

    /// <summary>StaffGetCombineDayRequests: the most rows per page (a larger <c>take</c> is capped).</summary>
    public int StaffListMaxTake { get; set; } = 100;
}
