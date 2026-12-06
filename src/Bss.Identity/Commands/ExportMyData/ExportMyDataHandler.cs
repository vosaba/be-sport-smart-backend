using Bss.Athletes.Abstractions;
using Bss.Identity.Dto;
using Bss.Identity.Models;
using Bss.Identity.Services;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Identity.Commands.ExportMyData;

/// <summary>
/// "Download my data" (G4-C2): the signed-in account (email, display name, whether it has a password) and every
/// module's section (<see cref="IAccountData"/>, one <see cref="IAccountDataContributor"/> each). The frontend saves
/// the answer as <c>be-sport-smart-data-{YYYY-MM-DD}.json</c>. Answered with <c>Cache-Control: no-store</c>.
/// </summary>
[Authorize]
public class ExportMyDataHandler(
    UserManager<ApplicationUser> users,
    IUserContext userContext,
    IAccountData accountData,
    TimeProvider timeProvider,
    IHttpContextAccessor httpContextAccessor)
{
    [ProducesResponseType(401)]
    public async Task<AccountDataExport> Handle(object _)
    {
        var user = await Accounts.GetSignedInUserAsync(users, userContext);
        var sections = await accountData.ExportAsync(user.Id, CancellationToken.None);

        if (httpContextAccessor.HttpContext is { } httpContext)
        {
            httpContext.Response.Headers.CacheControl = "no-store";
        }

        return new AccountDataExport
        {
            ExportedAt = timeProvider.GetUtcNow().UtcDateTime,
            Account = new AccountDataExportAccount
            {
                Email = user.Email,
                DisplayName = user.DisplayName,
                HasPassword = await users.HasPasswordAsync(user),
            },
            Sections = sections,
        };
    }
}
