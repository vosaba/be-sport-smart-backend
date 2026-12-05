using System.Net;
using Bss.Tests.Infrastructure;

namespace Bss.Tests.BugFixes;

/// <summary>
/// Bug fix 2026-12-05: a signed-out call to a signed-in-only command answers 401 (not a 302 redirect to a
/// login page that doesn't exist), and the answer carries the CORS headers, so the browser shows the
/// frontend the 401 instead of a CORS error.
/// </summary>
[Collection(AppCollection.Name)]
public class SignedOutApiTests(BssAppFactory factory)
{
    private const string SignedInOnlyRoute = "identity/getUserInfo";

    [Fact]
    public async Task Signed_out_call_answers_401_with_CORS_headers()
    {
        var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("Origin", BssAppFactory.AllowedTestOrigin);

        using var response = await client.CallAsync(SignedInOnlyRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.Location.ShouldBeNull();
        response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins)
            .ShouldBeTrue("the 401 carries no Access-Control-Allow-Origin header");
        origins.ShouldBe([BssAppFactory.AllowedTestOrigin]);
        response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var credentials).ShouldBeTrue();
        credentials.ShouldBe(["true"]);
    }

    [Fact]
    public async Task Signed_out_call_from_an_unknown_origin_gets_no_CORS_headers()
    {
        var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("Origin", "https://elsewhere.example");

        using var response = await client.CallAsync(SignedInOnlyRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }
}
