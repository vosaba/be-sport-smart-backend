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
}
