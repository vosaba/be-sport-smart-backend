using System.Globalization;
using Bss.Identity.Constants;
using Bss.Identity.Dto;
using Bss.Identity.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Identity;

namespace Bss.Identity.Services;

/// <summary>
/// Shared by the account commands (G4-C1 GetAccount, UpdateProfile, ChangePassword; G4-C2 DeleteAccount): the
/// signed-in user, the account answer, and the password check that counts wrong passwords toward Identity's lockout.
/// Nothing here logs; error messages are fixed texts.
/// </summary>
internal static class Accounts
{
    public static async Task<ApplicationUser> GetSignedInUserAsync(UserManager<ApplicationUser> users, IUserContext userContext)
        => await users.FindByIdAsync(userContext.UserId.ToString())
            ?? throw new UnauthorizedAccessException("The account no longer exists.");

    public static async Task<AccountDto> ToDtoAsync(UserManager<ApplicationUser> users, ApplicationUser user)
        => new()
        {
            Email = user.Email,
            DisplayName = user.DisplayName,
            HasPassword = await users.HasPasswordAsync(user),
            IsAdmin = await users.IsInRoleAsync(user, Roles.Admin),
        };

    /// <summary>
    /// Checks the account's password with Identity's lockout (defaults: 5 wrong tries lock the account for 5 minutes;
    /// the lockout also holds for sign-in). While locked: <see cref="AccountErrorCodes.TooManyTries"/> without
    /// checking the password. Wrong: counted, then <see cref="AccountErrorCodes.PasswordIncorrect"/> (or TooManyTries
    /// when this try locked the account). Right: the count is reset.
    /// </summary>
    public static async Task VerifyPasswordAsync(UserManager<ApplicationUser> users, ApplicationUser user, string password)
    {
        if (await users.IsLockedOutAsync(user))
        {
            throw await TooManyTriesAsync(users, user);
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);

            if (await users.IsLockedOutAsync(user))
            {
                throw await TooManyTriesAsync(users, user);
            }

            throw new OperationException("That password isn't right.", AccountErrorCodes.PasswordIncorrect);
        }

        await users.ResetAccessFailedCountAsync(user);
    }

    private static async Task<OperationException> TooManyTriesAsync(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        // Identity decides the lockout on the system clock, so the wait is measured on it too.
        var lockoutEnd = await users.GetLockoutEndDateAsync(user);
        var seconds = lockoutEnd is { } end ? Math.Ceiling((end - DateTimeOffset.UtcNow).TotalSeconds) : 0;
        var retryAfterSeconds = (int)Math.Max(1, seconds);

        return new OperationException("Too many tries. Try again in a few minutes.", AccountErrorCodes.TooManyTries,
            new Dictionary<string, string> { ["retryAfterSeconds"] = retryAfterSeconds.ToString(CultureInfo.InvariantCulture) });
    }
}
