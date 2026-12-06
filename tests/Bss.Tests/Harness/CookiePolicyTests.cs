using System.Net;
using Bss.Tests.Infrastructure;

namespace Bss.Tests.Harness;

/// <summary>
/// The sign-in cookie is Secure and SameSite=None everywhere except Development (local plain-http use, see
/// Bss.Identity Module). The tests run as Testing, so this guards what production gets.
/// </summary>
[Collection(AppCollection.Name)]
public class CookiePolicyTests(BssAppFactory factory)
{
    [Fact]
    public async Task Outside_development_the_sign_in_cookie_is_secure_and_cross_site()
    {
        var client = factory.CreateHttpsClient();
        var id = Guid.NewGuid().ToString("N")[..12];
        var email = $"cookie-{id}@parents.test";
        var password = $"Pw-{id}-a1!";
        await client.CallForJsonAsync("identity/signUp", new { email, password });

        using var response = await client.CallAsync("identity/signIn", new { email, password });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.TryGetValues("Set-Cookie", out var cookies).ShouldBeTrue("sign-in set no cookie");
        var identityCookie = cookies!.Single(c => c.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        var attributes = identityCookie.ToLowerInvariant();
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=none");
        attributes.ShouldContain("httponly");
    }
}
