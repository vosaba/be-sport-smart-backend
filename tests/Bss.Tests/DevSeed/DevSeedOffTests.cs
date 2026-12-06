using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.DevSeed;

/// <summary>Without DevSeed:Enabled (every other test app), reseed refuses and creates nothing.</summary>
[Collection(AppCollection.Name)]
public class DevSeedOffTests(BssAppFactory factory)
{
    [Fact]
    public async Task Reseed_refuses_when_the_seed_is_off()
    {
        var admin = factory.CreateHttpsClient();
        await admin.SignInAsNewAdminAsync(factory);

        await admin.CallForErrorAsync("devSeed/reseed", new { }, "DevSeedOff");

        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await users.FindByEmailAsync("dana.parker@bss-seed.test")).ShouldBeNull();
    }
}
