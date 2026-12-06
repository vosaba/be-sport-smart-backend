using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffCancelCombineDayTickets;

/// <summary>
/// Staff (Admin) cancel the chosen open tickets with a reason; the parent gets <c>CombineDayCancelled</c> per athlete
/// and "Your Combine Day was cancelled" with the reason's kind line. Errors (400): <c>CancelReasonInvalid</c>
/// (errorData.field, reasons), <c>TicketNotOpen</c> (errorData.ticketIds); unknown request or a ticket outside it → 404.
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffCancelCombineDayTicketsHandler(
    CombineDayStaffChanges changes,
    CombineDayStaffQueries queries,
    IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<StaffCombineDayRequestDto> Handle(StaffCancelCombineDayTicketsRequest request)
    {
        var changed = await changes.CancelAsync(
            userContext.UserId, request.RequestId, request.TicketIds, request.Reason, CancellationToken.None);
        return (await queries.ToDtosAsync([changed], CancellationToken.None))[0];
    }
}
