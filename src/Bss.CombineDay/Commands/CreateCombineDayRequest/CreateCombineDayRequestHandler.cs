using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.CreateCombineDayRequest;

/// <summary>
/// Requests Combine Day for one or several of the parent's athletes: one request, one ticket per athlete. Queues the
/// in-app "request received" per athlete, the parent email "We got your Combine Day request" (if the parent's Combine
/// Day email is on) and the staff email. Errors (400): <c>CombineDayAthletesInvalid</c>, <c>ZipInvalid</c>,
/// <c>PreferredDaysInvalid</c>, <c>PhoneInvalid</c> (errorData.field), <c>CombineDayAlreadyRequested</c>
/// (errorData.athleteIds, requestedOn), <c>CombineDayRequestLimit</c> (the 6th request in 24 hours); another parent's
/// or an unknown athlete id → 404, nothing stored.
/// </summary>
[Authorize(Roles = "User")]
public class CreateCombineDayRequestHandler(CombineDayRequestService requests, IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<CombineDayRequestDto> Handle(CreateCombineDayRequestRequest request)
    {
        var created = await requests.CreateAsync(
            userContext.UserId, request.AthleteIds, request.Zip, request.PreferredDays, request.Phone, CancellationToken.None);
        return CombineDayRequestDto.From(created);
    }
}
