using Bss.Athletes.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.RevokeAthleteShareLink;

/// <summary>
/// Turns the athlete's read-only link off: its code answers 404 at once, the same as a code that never existed.
/// Idempotent: with no link on it does nothing. 204 with an empty body; 404 for an athlete that isn't the parent's.
/// </summary>
[Authorize(Roles = "User")]
public class RevokeAthleteShareLinkHandler(AthleteAccess access, AthleteShareLinks links)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Handle(RevokeAthleteShareLinkRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        await links.RevokeAsync(athlete, CancellationToken.None);

        return new NoContentResult();
    }
}
