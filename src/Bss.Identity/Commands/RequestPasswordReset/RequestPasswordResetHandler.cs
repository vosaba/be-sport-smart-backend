using Bss.Identity.PasswordReset;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Bss.Identity.Commands.RequestPasswordReset;

/// <summary>
/// "Forgot password" (G6-C1). Checks the address's format, queues <see cref="PasswordResetEmailJob"/> with the
/// normalized address protected (<see cref="PasswordResetJobArgument"/>) and answers 204 with an empty body.
/// It never looks the address up, so the answer is the same, in content and timing, whether or not an account
/// exists; the job decides whether to send. 5 requests per 15 minutes per client address (<c>reset-request</c>).
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.ResetRequest)]
public class RequestPasswordResetHandler(
    IDurableJobs jobs,
    PasswordResetJobArgument argument,
    ILookupNormalizer normalizer)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(429)]
    public Task<IActionResult> Handle(RequestPasswordResetRequest request)
    {
        var protectedEmail = argument.Protect(normalizer.NormalizeEmail(request.Email.Trim()));
        jobs.Enqueue<PasswordResetEmailJob>(x => x.SendAsync(protectedEmail, CancellationToken.None));

        return Task.FromResult<IActionResult>(new NoContentResult());
    }
}
