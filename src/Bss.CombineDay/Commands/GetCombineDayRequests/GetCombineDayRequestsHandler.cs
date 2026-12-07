using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Dto;
using Bss.CombineDay.Models;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Commands.GetCombineDayRequests;

/// <summary>
/// The signed-in parent's Combine Day requests with their tickets, newest first: the last 12 months, plus any older
/// one with an open ticket. Never the staff note. G5-C8 derives each athlete's Combine Day status from it. A Completed
/// ticket carries its coach results (G5-C7; "Mia's results are in"); other tickets carry none.
/// </summary>
[Authorize(Roles = "User")]
public class GetCombineDayRequestsHandler(
    ICombineDayDbContext db,
    IUserContext userContext,
    CombineDayResults results,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider)
{
    public async Task<GetCombineDayRequestsResponse> Handle(GetCombineDayRequestsRequest _)
    {
        var parentUserId = userContext.UserId;
        var since = timeProvider.GetUtcNow().UtcDateTime.AddMonths(-options.Value.ListMonths);

        var requests = await db.CombineDayRequests
            .AsNoTracking()
            .Include(x => x.Tickets)
            .Where(x => x.ParentUserId == parentUserId
                && (x.CreatedAt >= since || x.Tickets.Any(t =>
                    t.Status == CombineDayTicketStatus.Requested
                    || t.Status == CombineDayTicketStatus.RescheduleRequested
                    || t.Status == CombineDayTicketStatus.Confirmed)))
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

        var ticketResults = await results.ForParentAsync(requests, CancellationToken.None);
        return new GetCombineDayRequestsResponse { Requests = requests.Select(x => CombineDayRequestDto.From(x, ticketResults)).ToArray() };
    }
}
