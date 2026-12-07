using Bss.Athletes.Abstractions;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Notifications.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>
/// Section "combineDayRequests" of "download my data" and account deletion (G5-C5; 01-base B2, G4-C2). Export: every
/// request with its tickets, never the staff note or staff ids. Delete: for each request with open tickets, one staff
/// email without names ("A family closed their account; their request (ZIP, date) is cancelled", the ZIP and the date
/// kept in the outbox row), then the requests and tickets are removed. Runs at order 0 (before the athletes) inside
/// the account deletion's one transaction; the email is saved only if the deletion commits. Idempotent: a second run
/// finds nothing. Account deletion runs no deletion guard.
/// </summary>
internal sealed class CombineDayAccountDataContributor(ICombineDayDbContext db, IEmailOutbox outbox) : IAccountDataContributor
{
    public string Section => "combineDayRequests";

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct)
    {
        var requests = await db.CombineDayRequests
            .AsNoTracking()
            .Include(x => x.Tickets)
            .Where(x => x.ParentUserId == userId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

        return requests.Select(x => new
        {
            id = x.Id,
            createdAt = x.CreatedAt,
            updatedAt = x.UpdatedAt,
            status = x.Status.ToString(),
            zip = x.Zip,
            preferredDays = x.PreferredDays.ToArray(),
            phone = x.Phone,
            contactedAt = x.ContactedAt,
            tickets = x.Tickets.OrderBy(t => t.CreatedAt).Select(t => new
            {
                id = t.Id,
                athleteId = t.AthleteId,
                status = t.Status.ToString(),
                scheduledOn = t.ScheduledOn,
                startTime = t.StartTime?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                timeZoneId = t.TimeZoneId,
                placeName = t.PlaceName,
                placeAddress = t.PlaceAddress,
                reminderSentAt = t.ReminderSentAt,
                resultsEnteredAt = t.ResultsEnteredAt,
                resultsMeasuredOn = t.ResultsMeasuredOn,
                cancelledAt = t.CancelledAt,
                cancelReason = t.CancelReason?.ToString(),
                parentReason = t.ParentReason?.ToString(),
                createdAt = t.CreatedAt,
                updatedAt = t.UpdatedAt,
            }).ToArray(),
        }).ToArray();
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        var requests = await db.CombineDayRequests
            .Include(x => x.Tickets)
            .Where(x => x.ParentUserId == userId)
            .ToListAsync(ct);

        foreach (var request in requests.Where(x => x.Tickets.Any(t => t.IsOpen)))
        {
            outbox.AddForStaff(
                StaffCombineDayChangedEmail.TemplateName,
                new StaffCombineDayChangedEmailData(
                    StaffCombineDayChangeKinds.AccountClosed,
                    RequestId: null,
                    Zip: request.Zip,
                    RequestedOn: request.RequestedOn),
                StaffCombineDayChangedEmail.AccountClosedKey(request.Id));
        }

        // The tickets go with their request (cascade); nothing of the parent's Combine Day is kept.
        foreach (var request in requests)
        {
            db.Delete(request);
        }
    }
}
