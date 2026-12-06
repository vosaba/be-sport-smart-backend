using System.Globalization;
using Bss.Identity.Constants;
using Bss.Identity.Dto;
using Bss.Identity.Models;
using Bss.Identity.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Identity.Commands.UpdateProfile;

/// <summary>
/// Sets the signed-in parent's display name (G4-C1) and answers the account. Only the signed-in account is changed.
/// The name never reaches the logs: error messages are fixed texts.
/// </summary>
[Authorize]
public class UpdateProfileHandler(UserManager<ApplicationUser> users, IUserContext userContext)
{
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    [ProducesResponseType(401)]
    public async Task<AccountDto> Handle(UpdateProfileRequest request)
    {
        var displayName = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(displayName))
        {
            displayName = null;
        }
        else if (displayName.Length > ApplicationUser.DisplayNameMaxLength || displayName.Any(char.IsControl))
        {
            throw new OperationException(
                $"The name must be at most {ApplicationUser.DisplayNameMaxLength} characters.",
                AccountErrorCodes.DisplayNameInvalid,
                new Dictionary<string, string>
                {
                    ["maxLength"] = ApplicationUser.DisplayNameMaxLength.ToString(CultureInfo.InvariantCulture),
                });
        }

        var user = await Accounts.GetSignedInUserAsync(users, userContext);
        if (user.DisplayName != displayName)
        {
            user.DisplayName = displayName;

            // UpdateAsync renews the concurrency stamp only, never the security stamp: other sessions stay signed in.
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                throw new OperationException("The account couldn't be saved. Try again.", OperationErrorCodes.Conflict);
            }
        }

        return await Accounts.ToDtoAsync(users, user);
    }
}
