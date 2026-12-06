using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffConfirmCombineDayTickets;

/// <summary>
/// Staff (Admin) book or move: date, start time, time zone and place for the chosen open tickets (Confirmed). A ticket
/// that never had a date is confirmed ("Your Combine Day is confirmed"); one with a date whose date, time, zone or place
/// changes is moved ("Your Combine Day has a new date", and the reminder goes again); the same values change nothing and
/// tell nobody, except on a ticket the parent asked to move, which is Confirmed again on its date ("confirmed"). One
/// parent email per kind per action, listing every athlete. Errors (400): <c>TimeZoneUnknown</c>,
/// <c>CombineDayDateInvalid</c> (errorData.today), <c>CombineDayStartTimeInvalid</c>, <c>CombineDayPlaceInvalid</c>
/// (errorData.field, maxLength), <c>TicketNotOpen</c> (errorData.ticketIds); unknown request or a ticket outside it → 404.
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffConfirmCombineDayTicketsHandler(
    CombineDayStaffChanges changes,
    CombineDayStaffQueries queries,
    IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<StaffCombineDayRequestDto> Handle(StaffConfirmCombineDayTicketsRequest request)
    {
        var changed = await changes.ConfirmAsync(
            userContext.UserId,
            request.RequestId,
            request.TicketIds,
            request.ScheduledOn,
            request.StartTime,
            request.TimeZoneId,
            request.PlaceName,
            request.PlaceAddress,
            CancellationToken.None);
        return (await queries.ToDtosAsync([changed], CancellationToken.None))[0];
    }
}
