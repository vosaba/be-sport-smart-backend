using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffSaveCombineDayResults;

/// <summary>
/// Staff (Admin) enter or correct a ticket's coach results: shuttle run, throw, kick, each a value or Didn't test,
/// stored as the athlete's Coach values on the day measured. The save that gives every facility measure a result
/// completes a Confirmed ticket and tells the parent once ("results are in", in-app and email); a partial save tells
/// nobody; a save on a Completed ticket is a quiet correction. Answers the request in the staff view (each ticket's
/// <c>results</c>). Errors (400): <c>TicketNotBooked</c> (errorData.ticketId, status), <c>CombineDayAthleteRemoved</c>
/// (ticketId), <c>CombineDayResultsInvalid</c> (field "results", reason, index, measure, min, max, measures),
/// <c>CombineDayMeasuredOnInvalid</c> (field "measuredOn", reason, earliest, latest or measuredOn),
/// <c>CombineDayResultsChanged</c> (ticketId); unknown ticket → 404.
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffSaveCombineDayResultsHandler(
    CombineDayResultsChanges changes,
    CombineDayStaffQueries queries,
    IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<StaffCombineDayRequestDto> Handle(StaffSaveCombineDayResultsRequest request)
    {
        var changed = await changes.SaveAsync(
            userContext.UserId,
            request.TicketId,
            request.MeasuredOn,
            request.Results?.Select(x => new CombineDayResultInput(x?.Measure, x?.Value, x?.Notation)).ToList(),
            CancellationToken.None);
        return (await queries.ToDtosAsync([changed], CancellationToken.None))[0];
    }
}
