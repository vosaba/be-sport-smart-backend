using Bss.Identity.Dto;
using Bss.Identity.Models;
using Bss.Identity.Services;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Identity.Commands.GetAccount;

/// <summary>The signed-in account: email, display name, whether it has a password, whether it is an admin (G4-C1).</summary>
[Authorize]
public class GetAccountHandler(UserManager<ApplicationUser> users, IUserContext userContext)
{
    [ProducesResponseType(401)]
    public async Task<AccountDto> Handle(object _)
    {
        var user = await Accounts.GetSignedInUserAsync(users, userContext);
        return await Accounts.ToDtoAsync(users, user);
    }
}
