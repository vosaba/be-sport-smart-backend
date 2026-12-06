using System.Data.Common;
using System.Globalization;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Services;

/// <summary>
/// Creates a parent's Combine Day request (CreateCombineDayRequest and the dev seed): checks the input, the parent's
/// athletes (any other id → 404), the 24-hour limit and open tickets, then stages the request, one ticket per athlete,
/// the in-app "request received" per athlete with the parent email (<see cref="INotificationWriter"/>) and the staff
/// email, and saves them in one SaveChanges.
/// </summary>
public sealed class CombineDayRequestService(
    ICombineDayDbContext db,
    IAthletesDbContext athletesDb,
    INotificationWriter notifications,
    IEmailOutbox outbox,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider)
{
    /// <summary>The partial unique index that allows one open ticket per athlete.</summary>
    public const string OpenTicketIndexName = "IX_CombineDayTickets_AthleteId_Open";

    public async Task<CombineDayRequest> CreateAsync(
        Guid parentUserId,
        IReadOnlyCollection<Guid>? athleteIds,
        string? zip,
        IReadOnlyCollection<string?>? preferredDays,
        string? phone,
        CancellationToken ct)
    {
        var config = options.Value;
        var ids = (athleteIds ?? []).Distinct().ToList();
        if (ids.Count == 0 || ids.Count > config.MaxAthletesPerRequest)
        {
            throw CombineDayInputRules.Error(
                $"Pick 1 to {config.MaxAthletesPerRequest} athletes.", CombineDayErrorCodes.AthletesInvalid, "athleteIds", new()
                {
                    ["min"] = "1",
                    ["max"] = config.MaxAthletesPerRequest.ToString(CultureInfo.InvariantCulture),
                });
        }

        var cleanZip = CombineDayInputRules.Zip(zip);
        var days = CombineDayInputRules.PreferredDays(preferredDays);
        var cleanPhone = CombineDayInputRules.Phone(phone);

        // Ownership: every id must be one of the parent's athletes; anything else reads as not found.
        var owned = await athletesDb.Athletes
            .Where(x => ids.Contains(x.Id) && x.ParentUserId == parentUserId)
            .Select(x => x.Id)
            .ToListAsync(ct);
        var unknown = ids.FirstOrDefault(x => !owned.Contains(x));
        if (unknown != Guid.Empty)
        {
            throw new NotFoundException<Athlete>(unknown);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-24);
        var recent = await db.CombineDayRequests.CountAsync(x => x.ParentUserId == parentUserId && x.CreatedAt > since, ct);
        if (recent >= config.MaxRequestsPerDay)
        {
            throw new OperationException(
                "That's the most requests for one day. Try again tomorrow, or change an open request instead.",
                CombineDayErrorCodes.RequestLimit,
                new Dictionary<string, string>
                {
                    ["max"] = config.MaxRequestsPerDay.ToString(CultureInfo.InvariantCulture),
                    ["hours"] = "24",
                });
        }

        await ThrowIfOpenAsync(ids, ct);

        var request = new CombineDayRequest(parentUserId, cleanZip, days, cleanPhone, ids, now);
        db.Push(request);

        await notifications.AddAsync(
            parentUserId,
            NotificationType.CombineDayRequested,
            request.Tickets.Select(x => new AthleteNotification(
                x.AthleteId!.Value,
                CombineDayRequestedEmail.ItemKey(request.Id, x.AthleteId.Value),
                new Dictionary<string, string>
                {
                    [NotificationDataKeys.RequestId] = request.Id.ToString("D"),
                    [NotificationDataKeys.TicketId] = x.Id.ToString("D"),
                })).ToList(),
            new NotificationEmail(
                CombineDayRequestedEmail.TemplateName,
                new CombineDayRequestedEmailData(request.Id, ids.ToArray()),
                CombineDayRequestedEmail.DedupKey(request.Id)),
            ct);

        outbox.AddForStaff(
            StaffCombineDayNewEmail.TemplateName,
            new StaffCombineDayNewEmailData(request.Id, ids.Count),
            StaffCombineDayNewEmail.DedupKey(request.Id));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsOpenTicketConflict(e))
        {
            // Another request for one of these athletes was saved meanwhile.
            await ThrowIfOpenAsync(ids, ct);
            throw;
        }

        return request;
    }

    private async Task ThrowIfOpenAsync(IReadOnlyCollection<Guid> athleteIds, CancellationToken ct)
    {
        var open = await CombineDayQueries.OpenRequestDatesAsync(db, athleteIds, ct);
        if (open.Count == 0)
        {
            return;
        }

        var ordered = athleteIds.Where(open.ContainsKey).ToList();
        throw new OperationException(
            "An athlete already has an open Combine Day request.",
            CombineDayErrorCodes.AlreadyRequested,
            new Dictionary<string, string>
            {
                ["athleteIds"] = string.Join(",", ordered.Select(x => x.ToString("D"))),
                ["requestedOn"] = string.Join(",", ordered.Select(x => open[x].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
            });
    }

    private static bool IsOpenTicketConflict(Exception exception)
    {
        for (var e = exception; e != null; e = e.InnerException)
        {
            if (e is DbException { SqlState: "23505" } db && db.Message.Contains(OpenTicketIndexName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
