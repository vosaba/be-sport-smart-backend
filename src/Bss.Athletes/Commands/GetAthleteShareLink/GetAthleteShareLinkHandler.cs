using Bss.Athletes.Dto;
using Bss.Athletes.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.GetAthleteShareLink;

/// <summary>
/// Whether the athlete's read-only link is on, and since when (G6-C5). Never the code: only its hash is stored, so a
/// parent who needs the address again makes a new link (CreateAthleteShareLink with replace). 404 for an athlete that
/// isn't the parent's.
/// </summary>
[Authorize(Roles = "User")]
public class GetAthleteShareLinkHandler(AthleteAccess access, AthleteShareLinks links)
{
    [ProducesResponseType(typeof(AthleteShareLinkStatusDto), 200)]
    [ProducesResponseType(404)]
    public async Task<AthleteShareLinkStatusDto> Handle(GetAthleteShareLinkRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        var active = await links.GetActiveAsync(athlete.Id, CancellationToken.None);

        return new AthleteShareLinkStatusDto { Active = active is not null, CreatedAt = active?.CreatedAt };
    }
}
