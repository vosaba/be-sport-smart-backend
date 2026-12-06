using Bss.Identity.Constants;
using Bss.Identity.Data;
using Bss.Identity.Models;
using Bss.Identity.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bss.Identity.Commands.ChangePassword;

/// <summary>
/// Changes the signed-in account's password (G4-C1); 204.
/// - Wrong current passwords count toward Identity's lockout (<see cref="Accounts.VerifyPasswordAsync"/>): 400
///   PasswordIncorrect, then TooManyTries while locked (the password isn't checked then).
/// - Accounts without a password (Google or GitHub sign-in): 400 NoPassword.
/// - New password against Identity's rules: 400 InvalidRequest with Identity's descriptions in errorDetails and
///   their codes in errorData.identityErrors (comma-separated).
/// - ChangePasswordAsync renews the security stamp: with the zero validation interval every other session ends at its
///   next request. This device is signed in again with the new stamp (RefreshSignInAsync). The user's refresh tokens
///   are deleted, as SignOut does.
/// Passwords are never logged.
/// </summary>
[Authorize]
public class ChangePasswordHandler(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IUserContext userContext,
    IIdentityDbContext identityDbContext)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> Handle(ChangePasswordRequest request)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword))
        {
            throw new OperationException("Both the current and the new password are needed.", OperationErrorCodes.InvalidRequest);
        }

        var user = await Accounts.GetSignedInUserAsync(users, userContext);

        if (!await users.HasPasswordAsync(user))
        {
            throw new OperationException("This account signs in with Google or GitHub, so there's no password to change.",
                AccountErrorCodes.NoPassword);
        }

        await Accounts.VerifyPasswordAsync(users, user, request.CurrentPassword);

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            throw new PasswordRulesException(result.Errors);
        }

        var refreshTokens = await identityDbContext.RefreshTokens
            .Where(x => x.UserId == user.Id)
            .ToListAsync();

        foreach (var token in refreshTokens)
        {
            identityDbContext.Delete(token);
        }

        await identityDbContext.SaveChangesAsync();

        await signInManager.RefreshSignInAsync(user);

        return new NoContentResult();
    }
}

/// <summary>400 InvalidRequest for a new password that breaks Identity's rules.</summary>
internal sealed class PasswordRulesException : OperationException
{
    public PasswordRulesException(IEnumerable<IdentityError> errors)
        : base("The new password doesn't meet the password rules.", [], OperationErrorCodes.InvalidRequest)
    {
        var list = errors.ToList();
        ErrorDetails = list.Select(x => x.Description).ToArray();
        ErrorData = new Dictionary<string, string> { ["identityErrors"] = string.Join(",", list.Select(x => x.Code)) };
    }
}
