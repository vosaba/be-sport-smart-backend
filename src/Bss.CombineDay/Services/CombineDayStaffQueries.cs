using Bss.Athletes.Data;
using Bss.Athletes.Services;
using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Dto;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Services;

/// <summary>
/// The staff side's reads (G5-C6): the filtered list with counts per filter, one request, and the staff view of a
/// request (parent email through <see cref="IUserDirectory"/>, athletes by id). Upcoming and AwaitingResults are
/// worked out in memory from the Confirmed tickets, because "has the visit started" depends on each ticket's time zone;
/// there are only ever a few open bookings.
/// </summary>
public sealed class CombineDayStaffQueries(
    ICombineDayDbContext db,
    IAthletesDbContext athletesDb,
    IUserDirectory users,
    CombineDayResults results,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider)
{
    public async Task<StaffCombineDayList> ListAsync(CombineDayStaffFilter filter, int? skip, int? take, CancellationToken ct)
    {
        var config = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var offset = Math.Max(0, skip ?? 0);
        var size = Math.Clamp(take ?? config.StaffListDefaultTake, 1, config.StaffListMaxTake);

        var booked = await BookedAsync(now, ct);
        var counts = new StaffCombineDayCounts
        {
            Open = await Filtered(CombineDayStaffFilter.Open).CountAsync(ct),
            Upcoming = booked.Count(x => !x.Started),
            AwaitingResults = booked.Count(x => x.Started),
            Completed = await Filtered(CombineDayStaffFilter.Completed).CountAsync(ct),
            Cancelled = await Filtered(CombineDayStaffFilter.Cancelled).CountAsync(ct),
            All = await db.CombineDayRequests.CountAsync(ct),
        };

        List<CombineDayRequest> requests;
        List<StaffCombineDayTicketRow> rows = [];
        int total;
        if (filter is CombineDayStaffFilter.Upcoming or CombineDayStaffFilter.AwaitingResults)
        {
            var matching = booked.Where(x => x.Started == (filter == CombineDayStaffFilter.AwaitingResults)).ToList();
            total = matching.Count;
            rows = matching.Skip(offset).Take(size).Select(x => new StaffCombineDayTicketRow(x.RequestId, x.TicketId)).ToList();
            var ids = rows.Select(x => x.RequestId).Distinct().ToList();
            var loaded = await db.CombineDayRequests.AsNoTracking().Include(x => x.Tickets)
                .Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            requests = ids.Where(loaded.ContainsKey).Select(x => loaded[x]).ToList();
        }
        else
        {
            var query = Filtered(filter);
            total = await query.CountAsync(ct);
            var ordered = filter == CombineDayStaffFilter.Open
                ? query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                : query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
            var page = await ordered.Skip(offset).Take(size).Select(x => x.Id).ToListAsync(ct);
            var loaded = await db.CombineDayRequests.AsNoTracking().Include(x => x.Tickets)
                .Where(x => page.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            requests = page.Select(x => loaded[x]).ToList();
        }

        return new StaffCombineDayList(
            filter, offset, size, total, counts, config.DefaultTimeZone, await ToDtosAsync(requests, ct), rows);
    }

    /// <summary>One request, any parent's; unknown id → 404.</summary>
    public async Task<StaffCombineDayRequestDto> GetAsync(Guid requestId, CancellationToken ct)
    {
        var request = await db.CombineDayRequests.AsNoTracking().Include(x => x.Tickets).SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new NotFoundException<CombineDayRequest>(requestId);
        return (await ToDtosAsync([request], ct))[0];
    }

    /// <summary>The staff view of these requests, in the order given.</summary>
    public async Task<StaffCombineDayRequestDto[]> ToDtosAsync(IReadOnlyList<CombineDayRequest> requests, CancellationToken ct)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var athleteIds = requests.SelectMany(x => x.Tickets).Where(x => x.AthleteId != null).Select(x => x.AthleteId!.Value).Distinct().ToList();
        var athletes = (await athletesDb.Athletes
                .AsNoTracking()
                .Where(x => athleteIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name, x.BirthYear, x.BirthMonth, x.Gender, x.Colour })
                .ToListAsync(ct))
            .ToDictionary(x => x.Id, x => new StaffCombineDayAthleteDto
            {
                Id = x.Id,
                Name = x.Name,
                Age = AgeRule.AgeYears(x.BirthYear, x.BirthMonth, today),
                Gender = x.Gender,
                Colour = x.Colour,
            });

        var emails = await users.GetEmailsAsync(requests.Select(x => x.ParentUserId).Distinct().ToList(), ct);
        var ticketResults = await results.ForTicketsAsync(requests.SelectMany(x => x.Tickets), ct);
        return requests
            .Select(x => StaffCombineDayRequestDto.From(x, emails.GetValueOrDefault(x.ParentUserId), athletes, ticketResults, now))
            .ToArray();
    }

    private IQueryable<CombineDayRequest> Filtered(CombineDayStaffFilter filter) => filter switch
    {
        CombineDayStaffFilter.Open => db.CombineDayRequests.Where(r => r.Tickets.Any(t =>
            t.Status == CombineDayTicketStatus.Requested || t.Status == CombineDayTicketStatus.RescheduleRequested)),
        CombineDayStaffFilter.Completed => db.CombineDayRequests.Where(r =>
            !r.Tickets.Any(t =>
                t.Status == CombineDayTicketStatus.Requested
                || t.Status == CombineDayTicketStatus.RescheduleRequested
                || t.Status == CombineDayTicketStatus.Confirmed)
            && r.Tickets.Any(t => t.Status == CombineDayTicketStatus.Completed)),
        CombineDayStaffFilter.Cancelled => db.CombineDayRequests.Where(r =>
            r.Tickets.Any() && r.Tickets.All(t => t.Status == CombineDayTicketStatus.Cancelled)),
        _ => db.CombineDayRequests,
    };

    /// <summary>Every Confirmed ticket, by date, start time and place, marked when its start time has passed.</summary>
    private async Task<List<BookedTicket>> BookedAsync(DateTime now, CancellationToken ct)
    {
        var tickets = await db.CombineDayTickets
            .AsNoTracking()
            .Where(t => t.Status == CombineDayTicketStatus.Confirmed)
            .Join(db.CombineDayRequests, t => t.RequestId, r => r.Id, (t, r) => new { Ticket = t, RequestCreatedAt = r.CreatedAt })
            .ToListAsync(ct);

        return tickets
            .OrderBy(x => x.Ticket.ScheduledOn).ThenBy(x => x.Ticket.StartTime).ThenBy(x => x.Ticket.PlaceName)
            .ThenBy(x => x.RequestCreatedAt).ThenBy(x => x.Ticket.CreatedAt).ThenBy(x => x.Ticket.Id)
            .Select(x => new BookedTicket(x.Ticket.RequestId, x.Ticket.Id, x.Ticket.HasStarted(now)))
            .ToList();
    }

    private sealed record BookedTicket(Guid RequestId, Guid TicketId, bool Started);
}

/// <summary>A page of the staff list (see StaffGetCombineDayRequestsResponse).</summary>
public sealed record StaffCombineDayList(
    CombineDayStaffFilter Filter,
    int Skip,
    int Take,
    int Total,
    StaffCombineDayCounts Counts,
    string DefaultTimeZoneId,
    StaffCombineDayRequestDto[] Requests,
    IReadOnlyList<StaffCombineDayTicketRow> TicketRows);

/// <summary>
/// The filter tabs' counts. Open, Completed, Cancelled and All count requests; Upcoming and AwaitingResults count
/// tickets (the rows those tabs show).
/// </summary>
public sealed record StaffCombineDayCounts
{
    public required int Open { get; init; }

    public required int Upcoming { get; init; }

    public required int AwaitingResults { get; init; }

    public required int Completed { get; init; }

    public required int Cancelled { get; init; }

    public required int All { get; init; }
}

/// <summary>One row of a ticket view (Upcoming, AwaitingResults): the ticket and its request in <c>requests</c>.</summary>
public sealed record StaffCombineDayTicketRow(Guid RequestId, Guid TicketId);
