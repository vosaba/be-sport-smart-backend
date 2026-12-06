using System.Globalization;
using Bss.Athletes.Configuration;
using Bss.Athletes.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Services;

/// <summary>
/// "Time to measure again" (G1-C7's rule, on the server): an athlete is due when the newest height with a value
/// (notations don't count) has <c>MeasuredOn + RemeasureAfterDays &lt;= today</c>. Athletes without a height are never
/// due. The query starts from athletes' height rows and joins the athlete for its parent, so it only ever reaches
/// parents who have athletes (the copied production users have none, and their old UserMeasureValues are not read).
/// </summary>
public sealed class MeasureAgainScan(IAthletesDbContext athletes, IOptions<AthletesConfiguration> options)
{
    /// <summary>The key of an athlete's item for one height date: G1-C7's id, so the panel's read state carries over.</summary>
    public static string NotificationKey(Guid athleteId, DateOnly lastHeightOn)
        => string.Create(CultureInfo.InvariantCulture, $"measure-again:{athleteId:D}:{lastHeightOn:yyyy-MM-dd}");

    /// <summary>Every athlete due on <paramref name="today"/>, with its parent and its last height date.</summary>
    public async Task<IReadOnlyList<DueAthlete>> FindDueAsync(DateOnly today, CancellationToken ct)
    {
        var config = options.Value;
        var dueIfOnOrBefore = today.AddDays(-config.RemeasureAfterDays);
        var height = config.HeightMeasure;

        var latestHeights = athletes.AthleteMeasureValues
            .Where(x => x.MeasureName == height && x.Value != null)
            .GroupBy(x => x.AthleteId)
            .Select(x => new { AthleteId = x.Key, LastHeightOn = x.Max(y => y.MeasuredOn) });

        var due = await latestHeights
            .Where(x => x.LastHeightOn <= dueIfOnOrBefore)
            .Join(athletes.Athletes, x => x.AthleteId, a => a.Id, (x, a) => new { a.ParentUserId, x.AthleteId, x.LastHeightOn, a.CreatedAt })
            .OrderBy(x => x.ParentUserId).ThenBy(x => x.CreatedAt)
            .ToListAsync(ct);

        return due
            .Select(x => new DueAthlete(x.ParentUserId, x.AthleteId, x.LastHeightOn, x.LastHeightOn.AddDays(config.RemeasureAfterDays)))
            .ToList();
    }
}

/// <summary>An athlete due for a new height: its parent, its last height date and the day it became due.</summary>
public sealed record DueAthlete(Guid ParentUserId, Guid AthleteId, DateOnly LastHeightOn, DateOnly DueOn);
