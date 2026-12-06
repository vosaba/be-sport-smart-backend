using Bss.Athletes.Dto;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.CreateAthleteShareLink;

/// <summary>
/// Creates the athlete's read-only link and answers its code: the only time the code is ever available (only its
/// SHA-256 is stored). One link is on at a time. 400 <c>ShareLinkActive</c> (errorData <c>createdOn</c>) when one is on
/// and <c>replace</c> is false. 404 for an athlete that isn't the parent's. Answered with <c>Cache-Control: no-store</c>.
/// </summary>
[Authorize(Roles = "User")]
public class CreateAthleteShareLinkHandler(AthleteAccess access, AthleteShareLinks links, SharedLinkHeaders headers)
{
    [ProducesResponseType(typeof(CreatedAthleteShareLinkDto), 200)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(404)]
    public async Task<CreatedAthleteShareLinkDto> Handle(CreateAthleteShareLinkRequest request)
    {
        headers.NoStore();
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        var (code, link) = await links.CreateAsync(athlete, request.Replace, CancellationToken.None);

        return new CreatedAthleteShareLinkDto { Code = code, CreatedAt = link.CreatedAt };
    }
}
