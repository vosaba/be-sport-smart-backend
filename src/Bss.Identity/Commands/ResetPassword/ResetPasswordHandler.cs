using Bss.Identity.Constants;
using Bss.Identity.Data;
using Bss.Identity.Models;
using Bss.Identity.PasswordReset;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Bss.Identity.Commands.ResetPassword;

/// <summary>
/// Sets a new password from a reset link (G6-C1). Success answers 204; Identity changes the security stamp, so the
/// link works once, every older link dies, and (with the stamp checked on every request, B2) every other cookie session
/// ends at once. The user's refresh tokens are deleted too, and the wrong-password count and any lockout are cleared.
/// <list type="bullet">
/// <item>unknown user, malformed, used, outdated or expired token: 400 <c>ResetLinkInvalid</c>, the same for all;</item>
/// <item>a password that breaks the rules (valid link): 400 <c>InvalidRequest</c> with Identity's descriptions in
/// <c>errorDetails</c>; the link still works.</item>
/// </list>
/// 10 requests per 15 minutes per client address (<c>reset-confirm</c>, its own bucket).
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.ResetConfirm)]
public class ResetPasswordHandler(UserManager<ApplicationUser> users, IIdentityDbContext identityDbContext)
{
    private const string LinkInvalidMessage = "This link has expired or was already used.";

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(429)]
    public async Task<IActionResult> Handle(ResetPasswordRequest request)
    {
        var token = PasswordResetEmail.DecodeToken(request.Token);
        if (token is null || !Guid.TryParse(request.UserId, out var userId))
        {
            throw LinkInvalid();
        }

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            throw LinkInvalid();
        }

        // Identity checks the token first (bad, used, outdated or expired → InvalidToken), then the password rules.
        var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(x => x.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                throw LinkInvalid();
            }

            throw new OperationException(result.Errors.Select(x => x.Description), OperationErrorCodes.InvalidRequest);
        }

        var refreshTokens = await identityDbContext.RefreshTokens
            .Where(x => x.UserId == user.Id)
            .ToListAsync();
        foreach (var refreshToken in refreshTokens)
        {
            identityDbContext.Delete(refreshToken);
        }

        await identityDbContext.SaveChangesAsync();

        await users.ResetAccessFailedCountAsync(user);
        if (await users.GetLockoutEndDateAsync(user) is not null)
        {
            await users.SetLockoutEndDateAsync(user, null);
        }

        return new NoContentResult();
    }

    private static OperationException LinkInvalid()
        => new(LinkInvalidMessage, PasswordResetErrorCodes.ResetLinkInvalid);
}
