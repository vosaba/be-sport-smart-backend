using System.Globalization;
using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Services;

/// <summary>
/// The staff side's changes (G5-C6), on any parent's request (staff commands check the Admin role, never ownership):
/// mark contacted, confirm or move, cancel. Tickets are picked by id, or every open ticket when none are named; a named
/// ticket that isn't open answers <c>TicketNotOpen</c>, an unknown request or a ticket outside it 404. Staff may change a
/// ticket after its start time (e.g. move a visit that didn't happen). Each change stages the parent's in-app items
/// and email (<see cref="INotificationWriter"/>, one email per action listing every athlete it concerns) and saves once.
/// Audit: <c>ConfirmedBy</c> and <c>CancelledBy</c> on the tickets, and one log line per action with the staff user id,
/// the request id and counts (never a name, an address, a phone number or a ZIP).
/// </summary>
public sealed class CombineDayStaffChanges(
    ICombineDayDbContext db,
    INotificationWriter notifications,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider,
    ILogger<CombineDayStaffChanges> logger)
{
    public async Task<CombineDayRequest> MarkContactedAsync(Guid staffUserId, Guid requestId, string? note, CancellationToken ct)
    {
        var cleanNote = CombineDayStaffInputRules.StaffNote(note);
        var request = await LoadAsync(requestId, ct);

        request.MarkContacted(cleanNote, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Combine Day staff {StaffUserId} marked request {RequestId} contacted (note {NoteChange}).",
            staffUserId, request.Id, cleanNote is null ? "kept" : "set");
        return request;
    }

    /// <summary>
    /// Sets date, time, zone and place on the chosen open tickets. Per ticket: first confirmation, move, kept (the parent
    /// had asked to move) or unchanged (<see cref="CombineDayTicket.Schedule"/>). First confirmations and kept dates get
    /// <c>CombineDayConfirmed</c> and "Your Combine Day is confirmed"; moves get <c>CombineDayMoved</c> and "Your Combine
    /// Day has a new date" (and the reminder again). Nothing changed → nothing saved, nobody told.
    /// </summary>
    public async Task<CombineDayRequest> ConfirmAsync(
        Guid staffUserId,
        Guid requestId,
        IReadOnlyCollection<Guid>? ticketIds,
        string? scheduledOn,
        string? startTime,
        string? timeZoneId,
        string? placeName,
        string? placeAddress,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var schedule = CombineDayStaffInputRules.Schedule(
            scheduledOn, startTime, timeZoneId, placeName, placeAddress, options.Value.DefaultTimeZone, now);
        var request = await LoadAsync(requestId, ct);
        var targets = Targets(request, ticketIds);

        var changes = targets
            .Select(x => (Ticket: x, PreviousOn: x.ScheduledOn, PreviousTime: x.StartTime, Change: x.Schedule(schedule, staffUserId, now)))
            .Where(x => x.Change != CombineDayScheduleChange.Unchanged)
            .ToList();

        if (changes.Count == 0)
        {
            return request;
        }

        request.Touch(now);
        var actionId = Guid.NewGuid();

        var confirmed = changes
            .Where(x => x.Change is CombineDayScheduleChange.FirstConfirmation or CombineDayScheduleChange.Kept && x.Ticket.AthleteId != null)
            .ToList();
        if (confirmed.Count > 0)
        {
            await notifications.AddAsync(
                request.ParentUserId,
                NotificationType.CombineDayConfirmed,
                confirmed.Select(x => new AthleteNotification(
                    x.Ticket.AthleteId!.Value,
                    CombineDayTicketEmails.ActionItemKey(CombineDayTicketEmails.ConfirmedTemplate, actionId, x.Ticket.Id),
                    ScheduleData(request, x.Ticket))).ToList(),
                new NotificationEmail(
                    CombineDayTicketEmails.ConfirmedTemplate,
                    new CombineDayConfirmedEmailData(request.Id, confirmed.Select(x => x.Ticket.Id).ToArray()),
                    CombineDayTicketEmails.ActionKey(CombineDayTicketEmails.ConfirmedTemplate, actionId)),
                ct);
        }

        var moved = changes.Where(x => x.Change == CombineDayScheduleChange.Moved && x.Ticket.AthleteId != null).ToList();
        if (moved.Count > 0)
        {
            await notifications.AddAsync(
                request.ParentUserId,
                NotificationType.CombineDayMoved,
                moved.Select(x =>
                {
                    var data = ScheduleData(request, x.Ticket);
                    data[NotificationDataKeys.PreviousScheduledOn] = x.PreviousOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    data[NotificationDataKeys.PreviousStartTime] = x.PreviousTime?.ToString("HH:mm", CultureInfo.InvariantCulture);
                    return new AthleteNotification(
                        x.Ticket.AthleteId!.Value,
                        CombineDayTicketEmails.ActionItemKey(CombineDayTicketEmails.MovedTemplate, actionId, x.Ticket.Id),
                        data);
                }).ToList(),
                new NotificationEmail(
                    CombineDayTicketEmails.MovedTemplate,
                    new CombineDayMovedEmailData(
                        request.Id,
                        moved.Select(x => new CombineDayMovedTicket(
                            x.Ticket.Id, x.PreviousOn, x.PreviousTime?.ToString("HH:mm", CultureInfo.InvariantCulture))).ToArray()),
                    CombineDayTicketEmails.ActionKey(CombineDayTicketEmails.MovedTemplate, actionId)),
                ct);
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Combine Day staff {StaffUserId} set the schedule of request {RequestId}: {Confirmed} confirmed, {Kept} kept, {Moved} moved, {Unchanged} unchanged.",
            staffUserId,
            request.Id,
            changes.Count(x => x.Change == CombineDayScheduleChange.FirstConfirmation),
            changes.Count(x => x.Change == CombineDayScheduleChange.Kept),
            changes.Count(x => x.Change == CombineDayScheduleChange.Moved),
            targets.Count - changes.Count);
        return request;
    }

    /// <summary>Cancels the chosen open tickets with a staff reason; the parent gets <c>CombineDayCancelled</c> and the kind email.</summary>
    public async Task<CombineDayRequest> CancelAsync(
        Guid staffUserId,
        Guid requestId,
        IReadOnlyCollection<Guid>? ticketIds,
        string? reason,
        CancellationToken ct)
    {
        var staffReason = CombineDayStaffInputRules.StaffReason(reason);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var request = await LoadAsync(requestId, ct);
        var targets = Targets(request, ticketIds);

        foreach (var ticket in targets)
        {
            ticket.Cancel(staffReason, null, staffUserId, now);
        }

        request.Touch(now);
        var told = targets.Where(x => x.AthleteId != null).ToList();
        if (told.Count > 0)
        {
            await notifications.AddAsync(
                request.ParentUserId,
                NotificationType.CombineDayCancelled,
                told.Select(x => new AthleteNotification(
                    x.AthleteId!.Value,
                    CombineDayTicketEmails.CancelledItemKey(x.Id),
                    new Dictionary<string, string?>
                    {
                        [NotificationDataKeys.RequestId] = request.Id.ToString("D"),
                        [NotificationDataKeys.TicketId] = x.Id.ToString("D"),
                        [NotificationDataKeys.Reason] = staffReason.ToString(),
                        [NotificationDataKeys.ScheduledOn] = x.ScheduledOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    })).ToList(),
                new NotificationEmail(
                    CombineDayTicketEmails.CancelledTemplate,
                    new CombineDayCancelledEmailData(request.Id, told.Select(x => x.Id).ToArray(), staffReason.ToString()),
                    CombineDayTicketEmails.ActionKey(CombineDayTicketEmails.CancelledTemplate, Guid.NewGuid())),
                ct);
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Combine Day staff {StaffUserId} cancelled {Count} tickets of request {RequestId} ({Reason}).",
            staffUserId, targets.Count, request.Id, staffReason);
        return request;
    }

    /// <summary>A notification's data for a ticket's current schedule (ids, date, time, zone, instant and place).</summary>
    internal static Dictionary<string, string?> ScheduleData(CombineDayRequest request, CombineDayTicket ticket) => ScheduleData(request.Id, ticket);

    internal static Dictionary<string, string?> ScheduleData(Guid requestId, CombineDayTicket ticket) => new()
    {
        [NotificationDataKeys.RequestId] = requestId.ToString("D"),
        [NotificationDataKeys.TicketId] = ticket.Id.ToString("D"),
        [NotificationDataKeys.ScheduledOn] = ticket.ScheduledOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        [NotificationDataKeys.StartTime] = ticket.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
        [NotificationDataKeys.TimeZoneId] = ticket.TimeZoneId,
        [NotificationDataKeys.StartsAtUtc] = ticket.StartsAtUtc?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        [NotificationDataKeys.PlaceName] = ticket.PlaceName,
    };

    private async Task<CombineDayRequest> LoadAsync(Guid requestId, CancellationToken ct)
        => await db.CombineDayRequests.Include(x => x.Tickets).SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new NotFoundException<CombineDayRequest>(requestId);

    private static List<CombineDayTicket> Targets(CombineDayRequest request, IReadOnlyCollection<Guid>? ticketIds)
    {
        var ids = (ticketIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            var open = request.Tickets.Where(x => x.IsOpen).OrderBy(x => x.CreatedAt).ToList();
            return open.Count > 0 ? open : throw NotOpen(request.Tickets.Select(x => x.Id));
        }

        var named = ids
            .Select(id => request.Tickets.SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException<CombineDayTicket>(id))
            .ToList();

        var closed = named.Where(x => !x.IsOpen).ToList();
        return closed.Count > 0 ? throw NotOpen(closed.Select(x => x.Id)) : named;
    }

    private static OperationException NotOpen(IEnumerable<Guid> ids) => new(
        "Only open tickets can be confirmed, moved or cancelled.",
        CombineDayErrorCodes.TicketNotOpen,
        new Dictionary<string, string> { ["ticketIds"] = string.Join(",", ids.Select(x => x.ToString("D"))) });
}
