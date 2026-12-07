using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.AskCombineDayReschedule;

/// <summary>
/// The parent asks to move (it is a request: staff call back). Requested and Confirmed tickets become
/// RescheduleRequested; a confirmed date is kept ("asked to move"). New preferred days, when given, replace the
/// request's. Staff get "Combine Day request changed". Errors: <c>PreferredDaysInvalid</c>, <c>TicketNotOpen</c>,
/// <c>CombineDayTooLate</c> (400); another parent's request or a ticket outside it → 404.
/// </summary>
[Authorize(Roles = "User")]
public class AskCombineDayRescheduleHandler(CombineDayParentChanges changes, CombineDayResults results, IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<CombineDayRequestDto> Handle(AskCombineDayRescheduleRequest request)
    {
        var changed = await changes.AskToMoveAsync(
            userContext.UserId, request.RequestId, request.TicketIds, request.PreferredDays, CancellationToken.None);
        return CombineDayRequestDto.From(changed, await results.ForParentAsync([changed], CancellationToken.None));
    }
}
