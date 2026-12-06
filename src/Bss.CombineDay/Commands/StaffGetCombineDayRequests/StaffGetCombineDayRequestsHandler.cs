using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffGetCombineDayRequests;

/// <summary>
/// Staff (Admin): every family's Combine Day requests for one filter tab, with all tabs' counts, the parent's email,
/// phone, ZIP, preferred days, contacted and the staff note, and per ticket the athlete (name, age, gender; null when
/// deleted), status, schedule, <c>startsAtUtc</c>, place and history times. Error (400): <c>CombineDayFilterInvalid</c>
/// (errorData.field, filters).
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffGetCombineDayRequestsHandler(CombineDayStaffQueries queries)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    public async Task<StaffGetCombineDayRequestsResponse> Handle(StaffGetCombineDayRequestsRequest request)
    {
        var filter = CombineDayStaffInputRules.Filter(request.Filter);
        var list = await queries.ListAsync(filter, request.Skip, request.Take, CancellationToken.None);
        return new StaffGetCombineDayRequestsResponse
        {
            Filter = list.Filter.ToString(),
            Skip = list.Skip,
            Take = list.Take,
            Total = list.Total,
            Counts = list.Counts,
            DefaultTimeZoneId = list.DefaultTimeZoneId,
            Requests = list.Requests,
            TicketRows = list.TicketRows.ToArray(),
        };
    }
}
