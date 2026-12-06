using System.Net;
using Bss.Identity.Enums;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bss.Tests.Identity;

/// <summary>G6-C1: a failed or cancelled Google or GitHub sign-in comes back to the frontend's sign-in page.</summary>
[Collection(PasswordResetCollection.Name)]
public class OAuthFailureTests(PasswordResetAppFactory factory)
{
    private const string FailureLocation = EmailAppFactory.BaseUrl + "/sign-in?error=provider";

    [Theory]
    [InlineData("/signin-google")]
    [InlineData("/signin-github")]
    [InlineData("/signin-google?error=access_denied")]
    [InlineData("/signin-github?error=access_denied&state=made-up")]
    public async Task A_cancelled_or_broken_callback_redirects_to_sign_in_with_error_provider(string callback)
    {
        using var response = await factory.CreateClientFrom().GetAsync(callback);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe(FailureLocation);
    }

    [Fact]
    public async Task A_failure_in_the_ticket_handler_lands_there_too()
    {
        // A real callback: valid state and correlation cookie, a code Google's (fake) backchannel accepts, and a
        // profile without an email address, which OAuthTicketHandlers refuses.
        var options = factory.Services.GetRequiredService<IOptionsMonitor<GoogleOptions>>().Get(SupportedOAuthProviders.Google.ToString());
        var correlationId = Guid.NewGuid().ToString("N");
        var properties = new AuthenticationProperties { RedirectUri = "/" };
        properties.Items[".xsrf"] = correlationId;
        var state = options.StateDataFormat.Protect(properties);

        var linesBefore = factory.Logs.Lines.Count;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/signin-google?state={Uri.EscapeDataString(state)}&code=fake-code");
        request.Headers.Add("Cookie", $"{options.CorrelationCookie.Name}{correlationId}=N");
        using var response = await factory.CreateClientFrom().SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe(FailureLocation);
        factory.Logs.Lines.Skip(linesBefore)
            .ShouldContain(x => x.Contains("External sign-in with Google did not finish (AuthenticationFailureException)."));
    }

    [Theory]
    [InlineData("identity/signIn", RateLimitPolicies.SignIn)]
    [InlineData("identity/signInSwagger", RateLimitPolicies.SignIn)]
    [InlineData("identity/signUp", RateLimitPolicies.SignIn)]
    [InlineData("identity/requestPasswordReset", RateLimitPolicies.ResetRequest)]
    [InlineData("identity/resetPassword", RateLimitPolicies.ResetConfirm)]
    public void Identity_commands_carry_their_rate_limit(string route, string policy)
    {
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(x => (x.RoutePattern.RawText ?? string.Empty).TrimEnd('/').EndsWith("/" + route, StringComparison.Ordinal));

        endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe(policy);
    }
}
