using Bss.Identity.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

public static class AdminClient
{
    public const string AdminRole = "Admin";

    /// <summary>
    /// Signs up a new made-up account, gives it the Admin role and signs this client in again,
    /// so the cookie carries the role.
    /// </summary>
    public static async Task<TestParent> SignInAsNewAdminAsync(this HttpClient client, BssAppFactory factory)
    {
        var account = await client.SignInAsNewParentAsync();

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(account.Email);
            user.ShouldNotBeNull();
            (await users.AddToRoleAsync(user, AdminRole)).Succeeded.ShouldBeTrue();
        }

        await client.SignInAsync(account.Email, account.Password);
        return account;
    }
}
