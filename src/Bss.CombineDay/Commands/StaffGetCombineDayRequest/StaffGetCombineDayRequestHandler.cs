using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffGetCombineDayRequest;

/// <summary>
/// Staff (Admin): one request in the staff view (the "one request" pane of the inbox design, a link from a staff
/// email). Unknown id → 404.
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffGetCombineDayRequestHandler(CombineDayStaffQueries queries)
{
    [ProducesResponseType(404)]
    public Task<StaffCombineDayRequestDto> Handle(StaffGetCombineDayRequestRequest request)
        => queries.GetAsync(request.RequestId, CancellationToken.None);
}
