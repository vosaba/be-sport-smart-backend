using System.Linq.Expressions;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>Queries several Combine Day parts share (the commands, the deletion guard, GetAthletes' lookup; G5-C6 too).</summary>
public static class CombineDayQueries
{
    /// <summary>Open = Requested, RescheduleRequested or Confirmed (translatable to SQL).</summary>
    public static readonly Expression<Func<CombineDayTicket, bool>> IsOpen = t =>
        t.Status == CombineDayTicketStatus.Requested
        || t.Status == CombineDayTicketStatus.RescheduleRequested
        || t.Status == CombineDayTicketStatus.Confirmed;

    /// <summary>
    /// The request date of each athlete's open ticket (at most one per athlete; the oldest if a race ever left two):
    /// athlete id → the UTC date of the request's creation.
    /// </summary>
    public static async Task<Dictionary<Guid, DateOnly>> OpenRequestDatesAsync(
        ICombineDayDbContext db,
        IReadOnlyCollection<Guid> athleteIds,
        CancellationToken ct)
    {
        if (athleteIds.Count == 0)
        {
            return [];
        }

        var ids = athleteIds.ToList();
        var rows = await db.CombineDayTickets
            .Where(IsOpen)
            .Where(t => t.AthleteId != null && ids.Contains(t.AthleteId.Value))
            .Join(db.CombineDayRequests, t => t.RequestId, r => r.Id, (t, r) => new { AthleteId = t.AthleteId!.Value, r.CreatedAt })
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.AthleteId)
            .ToDictionary(x => x.Key, x => DateOnly.FromDateTime(x.Min(r => r.CreatedAt)));
    }
}
