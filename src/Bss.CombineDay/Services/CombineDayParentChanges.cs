using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Notifications.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>
/// The parent's changes to their own request: ask to move, cancel. Tickets are picked by id, or every open ticket that
/// hasn't started when none are named. A ticket whose start time (in its time zone) has passed can't be changed
/// (<c>CombineDayTooLate</c>); a named ticket that isn't open answers <c>TicketNotOpen</c>; another parent's request
/// or a ticket outside the request answers 404. Each change stages the staff email <c>staff-combine-day-changed</c>
/// (no parent email: they did it themselves) and saves once.
/// </summary>
public sealed class CombineDayParentChanges(ICombineDayDbContext db, IEmailOutbox outbox, TimeProvider timeProvider)
{
    public async Task<CombineDayRequest> AskToMoveAsync(
        Guid parentUserId,
        Guid requestId,
        IReadOnlyCollection<Guid>? ticketIds,
        IReadOnlyCollection<string?>? preferredDays,
        CancellationToken ct)
    {
        // Days are optional; when given they must be valid (checked before anything is loaded or changed).
        var days = preferredDays is { Count: > 0 } ? CombineDayInputRules.PreferredDays(preferredDays) : null;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var request = await LoadOwnedAsync(parentUserId, requestId, ct);
        var targets = Targets(request, ticketIds, now);

        foreach (var ticket in targets)
        {
            ticket.AskToMove(now);
        }

        if (days is not null)
        {
            request.ChangePreferredDays(days, now);
        }
        else
        {
            request.Touch(now);
        }

        outbox.AddForStaff(
            StaffCombineDayChangedEmail.TemplateName,
            new StaffCombineDayChangedEmailData(
                StaffCombineDayChangeKinds.AskedToMove,
                request.Id,
                TicketIds: targets.Select(x => x.Id).ToArray(),
                PreferredDays: days?.ToArray()),
            StaffCombineDayChangedEmail.ActionKey(Guid.NewGuid()));

        await db.SaveChangesAsync(ct);
        return request;
    }

    public async Task<CombineDayRequest> CancelAsync(
        Guid parentUserId,
        Guid requestId,
        IReadOnlyCollection<Guid>? ticketIds,
        string? reason,
        CancellationToken ct)
    {
        var parentReason = CombineDayInputRules.ParentReason(reason);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var request = await LoadOwnedAsync(parentUserId, requestId, ct);
        var targets = Targets(request, ticketIds, now);

        foreach (var ticket in targets)
        {
            ticket.Cancel(CombineDayCancelReason.ParentCancelled, parentReason, parentUserId, now);
        }

        request.Touch(now);
        outbox.AddForStaff(
            StaffCombineDayChangedEmail.TemplateName,
            new StaffCombineDayChangedEmailData(
                StaffCombineDayChangeKinds.ParentCancelled,
                request.Id,
                TicketIds: targets.Select(x => x.Id).ToArray(),
                Reason: parentReason?.ToString()),
            StaffCombineDayChangedEmail.ActionKey(Guid.NewGuid()));

        await db.SaveChangesAsync(ct);
        return request;
    }

    private async Task<CombineDayRequest> LoadOwnedAsync(Guid parentUserId, Guid requestId, CancellationToken ct)
        => await db.CombineDayRequests
            .Include(x => x.Tickets)
            .SingleOrDefaultAsync(x => x.Id == requestId && x.ParentUserId == parentUserId, ct)
            ?? throw new NotFoundException<CombineDayRequest>(requestId);

    private static List<CombineDayTicket> Targets(CombineDayRequest request, IReadOnlyCollection<Guid>? ticketIds, DateTime now)
    {
        var ids = (ticketIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            var open = request.Tickets.Where(x => x.IsOpen).ToList();
            if (open.Count == 0)
            {
                throw NotOpen(request.Tickets.Select(x => x.Id));
            }

            var notStarted = open.Where(x => !x.HasStarted(now)).ToList();
            return notStarted.Count > 0 ? notStarted : throw TooLate(open.Select(x => x.Id));
        }

        var named = ids
            .Select(id => request.Tickets.SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException<CombineDayTicket>(id))
            .ToList();

        var closed = named.Where(x => !x.IsOpen).ToList();
        if (closed.Count > 0)
        {
            throw NotOpen(closed.Select(x => x.Id));
        }

        var started = named.Where(x => x.HasStarted(now)).ToList();
        return started.Count > 0 ? throw TooLate(started.Select(x => x.Id)) : named;
    }

    private static OperationException NotOpen(IEnumerable<Guid> ids) => new(
        "Only open tickets can be changed.",
        CombineDayErrorCodes.TicketNotOpen,
        new Dictionary<string, string> { ["ticketIds"] = string.Join(",", ids.Select(x => x.ToString("D"))) });

    private static OperationException TooLate(IEnumerable<Guid> ids) => new(
        "The visit has begun: it's too late to change it.",
        CombineDayErrorCodes.TooLate,
        new Dictionary<string, string> { ["ticketIds"] = string.Join(",", ids.Select(x => x.ToString("D"))) });
}
