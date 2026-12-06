using Bss.Athletes.Abstractions;
using Bss.Identity.Models;
using Microsoft.AspNetCore.Identity;

namespace Bss.DevSeed.Services;

/// <summary>
/// Gives the seed parent the display name the designs show, "Dana Parker" (G4-C1). Only when the name is not set, so a
/// rename made while checking the Family page survives the next start (dotnet watch restarts often); a reseed creates
/// the account again, with the name. Touches the seed parent's row only.
/// </summary>
internal sealed class SeedDisplayNameContributor(UserManager<ApplicationUser> users) : IDevSeedContributor
{
    public const string ParentDisplayName = "Dana Parker";

    public int Order => 0;

    public async Task SeedAsync(DevSeedContext context, CancellationToken ct)
    {
        var parent = await users.FindByIdAsync(context.ParentUserId.ToString());
        if (parent is null || parent.DisplayName is not null)
        {
            return;
        }

        parent.DisplayName = ParentDisplayName;
        var result = await users.UpdateAsync(parent);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Dev seed could not set the seed parent's display name: {string.Join(", ", result.Errors.Select(x => x.Code))}");
        }
    }
}
