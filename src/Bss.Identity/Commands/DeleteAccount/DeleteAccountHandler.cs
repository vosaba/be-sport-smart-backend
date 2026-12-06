using Bss.Athletes.Abstractions;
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
using Microsoft.Extensions.Logging;

namespace Bss.Identity.Commands.DeleteAccount;

/// <summary>
/// Deletes the signed-in account and everything stored about it, for good (G4-C2); 204.
/// <para>
/// Checks, before anything changes:
/// - Admin accounts: 400 AdminAccount ("Admin accounts are removed by another admin.").
/// - Accounts with a password: the password, counted toward Identity's lockout (<see cref="Accounts.VerifyPasswordAsync"/>):
///   400 PasswordIncorrect, TooManyTries while locked; an empty password: 400 InvalidRequest (not counted).
/// - Accounts without one (Google or GitHub sign-in): <c>confirmEmail</c> must be the account's email, case ignored:
///   400 EmailMismatch.
/// </para>
/// <para>
/// Then, in this order (Core and Identity are two databases, so there is no shared transaction; every step is
/// idempotent, so a retry finishes the job):
/// 1. New security stamp: with the zero validation interval every session of this user, this one included, ends at
///    once, so no other device can add an athlete while the data is being removed.
/// 2. Every <see cref="IAccountDataContributor"/> (core database), in one transaction: all or nothing.
/// 3. The user's refresh tokens (identity database).
/// 4. The account (<c>UserManager.DeleteAsync</c>: roles, logins, claims and tokens go with it).
/// 5. Sign out (clears this device's cookie).
/// A failure after step 1 answers 500 DeleteAccountIncomplete (errorData.step) and clears this device's cookie: the
/// parent signs in again and deletes again, which finishes the job (step 2 then finds nothing, or everything again).
/// </para>
/// Logs the user id only: never names, emails or passwords.
/// </summary>
[Authorize]
public class DeleteAccountHandler(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IUserContext userContext,
    IIdentityDbContext identityDbContext,
    IAccountData accountData,
    ILogger<DeleteAccountHandler> logger)
{
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(typeof(OperationErrorResult), 500)]
    public async Task<IActionResult> Handle(DeleteAccountRequest request)
    {
        var user = await Accounts.GetSignedInUserAsync(users, userContext);

        if (await users.IsInRoleAsync(user, Roles.Admin))
        {
            throw new OperationException("Admin accounts are removed by another admin.", AccountErrorCodes.AdminAccount);
        }

        await ConfirmAsync(user, request);

        var userId = user.Id;
        logger.LogInformation("Account {UserId}: deletion confirmed.", userId);

        // Never cancelled halfway by a closed connection: once it starts, it runs to the end.
        var ct = CancellationToken.None;
        var step = DeleteAccountSteps.SecurityStamp;
        try
        {
            Check(await users.UpdateSecurityStampAsync(user));

            step = DeleteAccountSteps.Data;
            await accountData.DeleteAsync(userId, ct);

            step = DeleteAccountSteps.RefreshTokens;
            await identityDbContext.RefreshTokens.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);

            step = DeleteAccountSteps.Account;
            Check(await users.DeleteAsync(user));
        }
        catch (Exception exception)
        {
            logger.LogWarning("Account {UserId}: deletion stopped at step {Step} ({Error}). Signing in again and deleting again finishes it.",
                userId, step, exception.GetType().Name);

            // The stamp may have changed already, so this cookie no longer works anyway: clear it, so the device
            // shows "Sign in again to finish deleting your account".
            await signInManager.SignOutAsync();
            throw new DeleteAccountIncompleteException(step, exception);
        }

        await signInManager.SignOutAsync();
        logger.LogInformation("Account {UserId}: deleted.", userId);

        return new NoContentResult();
    }

    private async Task ConfirmAsync(ApplicationUser user, DeleteAccountRequest request)
    {
        if (await users.HasPasswordAsync(user))
        {
            if (string.IsNullOrEmpty(request.Password))
            {
                throw new OperationException("Type your password to confirm.", OperationErrorCodes.InvalidRequest);
            }

            await Accounts.VerifyPasswordAsync(users, user, request.Password);
            return;
        }

        var typed = request.ConfirmEmail?.Trim();
        if (string.IsNullOrEmpty(typed) || user.Email is null
            || !string.Equals(typed, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            throw new OperationException("That email doesn't match.", AccountErrorCodes.EmailMismatch);
        }
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "Identity refused: " + string.Join(", ", result.Errors.Select(x => x.Code)));
        }
    }
}

/// <summary>The steps of an account deletion, as <c>errorData.step</c> names them.</summary>
public static class DeleteAccountSteps
{
    public const string SecurityStamp = "securityStamp";
    public const string Data = "data";
    public const string RefreshTokens = "refreshTokens";
    public const string Account = "account";
}

/// <summary>500 DeleteAccountIncomplete: a step failed after the deletion started; a retry finishes it.</summary>
internal sealed class DeleteAccountIncompleteException : OperationException
{
    public DeleteAccountIncompleteException(string step, Exception innerException)
        : base("The account was not fully deleted. Sign in again to finish deleting it.", innerException,
            AccountErrorCodes.DeleteAccountIncomplete)
    {
        ErrorData = new Dictionary<string, string> { ["step"] = step };
    }

    public override int StatusCode => 500;
}
