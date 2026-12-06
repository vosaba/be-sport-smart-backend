using System.Globalization;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Models;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Notifications.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>
/// DeleteAthlete's Combine Day guard (01-base B2). An athlete with an open ticket: without <c>cancelOpenCombineDay</c>
/// the delete is refused with <c>CombineDayOpen</c> and <c>errorData.requestedOn</c> (the request date, YYYY-MM-DD);
/// with it, the ticket is cancelled (AthleteDeleted) and the staff email "an athlete was removed from the request" is
/// staged without the athlete's name (the ZIP and the request date go in its data), all saved in DeleteAthlete's one
/// SaveChanges. The FK then sets the ticket's AthleteId to null. Completed and cancelled tickets never stop a delete.
/// </summary>
internal sealed class CombineDayDeletionGuard(ICombineDayDbContext db, IEmailOutbox outbox, TimeProvider timeProvider)
    : IAthleteDeletionGuard
{
    public const string RefusalCode = "CombineDayOpen";

    public async Task<AthleteDeletionRefusal?> BeforeDeleteAsync(Athlete athlete, bool cancelOpenCombineDay, CancellationToken ct)
    {
        var open = await db.CombineDayTickets
            .Where(CombineDayQueries.IsOpen)
            .Where(x => x.AthleteId == athlete.Id)
            .Join(db.CombineDayRequests, t => t.RequestId, r => r.Id, (t, r) => new { Ticket = t, Request = r })
            .ToListAsync(ct);

        if (open.Count == 0)
        {
            return null;
        }

        if (!cancelOpenCombineDay)
        {
            var requestedOn = open.Min(x => x.Request.RequestedOn);
            return new AthleteDeletionRefusal(RefusalCode, new Dictionary<string, string>
            {
                ["requestedOn"] = requestedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var row in open)
        {
            row.Ticket.Cancel(CombineDayCancelReason.AthleteDeleted, null, athlete.ParentUserId, now);
            row.Request.Touch(now);
            outbox.AddForStaff(
                StaffCombineDayChangedEmail.TemplateName,
                new StaffCombineDayChangedEmailData(
                    StaffCombineDayChangeKinds.AthleteRemoved,
                    row.Request.Id,
                    TicketIds: [row.Ticket.Id],
                    Zip: row.Request.Zip,
                    RequestedOn: row.Request.RequestedOn),
                StaffCombineDayChangedEmail.AthleteRemovedKey(row.Ticket.Id));
        }

        return null;
    }
}
