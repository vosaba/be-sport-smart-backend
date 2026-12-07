using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.CancelCombineDayTickets;

/// <summary>
/// The parent cancels open tickets (ParentCancelled, with their optional reason). Staff get "Combine Day request
/// changed" with the reason. Errors: <c>CancelReasonInvalid</c>, <c>TicketNotOpen</c>, <c>CombineDayTooLate</c> (400);
/// another parent's request or a ticket outside it → 404.
/// </summary>
[Authorize(Roles = "User")]
public class CancelCombineDayTicketsHandler(CombineDayParentChanges changes, CombineDayResults results, IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<CombineDayRequestDto> Handle(CancelCombineDayTicketsRequest request)
    {
        var changed = await changes.CancelAsync(
            userContext.UserId, request.RequestId, request.TicketIds, request.Reason, CancellationToken.None);
        return CombineDayRequestDto.From(changed, await results.ForParentAsync([changed], CancellationToken.None));
    }
}
