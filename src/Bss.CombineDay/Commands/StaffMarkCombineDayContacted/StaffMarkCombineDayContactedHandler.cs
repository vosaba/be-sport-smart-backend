using Bss.CombineDay.Dto;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.CombineDay.Commands.StaffMarkCombineDayContacted;

/// <summary>
/// Staff (Admin) reached the parent: <c>contactedAt</c> is set (the first time is kept) and the parent's request reads
/// "in touch"; the note, when given, replaces the staff note. No parent notification. Errors: <c>StaffNoteInvalid</c>
/// (400, errorData.field, maxLength); unknown request → 404.
/// </summary>
[Authorize(Roles = "Admin")]
public class StaffMarkCombineDayContactedHandler(
    CombineDayStaffChanges changes,
    CombineDayStaffQueries queries,
    IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<StaffCombineDayRequestDto> Handle(StaffMarkCombineDayContactedRequest request)
    {
        var changed = await changes.MarkContactedAsync(userContext.UserId, request.RequestId, request.Note, CancellationToken.None);
        return (await queries.ToDtosAsync([changed], CancellationToken.None))[0];
    }
}
