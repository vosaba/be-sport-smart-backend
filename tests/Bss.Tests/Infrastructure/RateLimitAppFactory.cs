using Bss.Infrastructure.Commands;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with rate limits on and forwarded headers on (<c>ASPNETCORE_FORWARDEDHEADERS_ENABLED=true</c>, as the
/// production App Service needs), so each test picks its client address with <c>X-Forwarded-For</c>. Adds one
/// anonymous probe command, <c>tests/rateLimitProbe</c>, limited by the <c>sign-in</c> policy.
/// </summary>
public class RateLimitAppFactory() : BssAppFactory("ratelimit")
{
    public const string ProbeRoute = "tests/rateLimitProbe";

    private const string ForwardedHeadersVariable = "ASPNETCORE_FORWARDEDHEADERS_ENABLED";

    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["RateLimiting:Enabled"] = "true",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
            services.AddCommands<RateLimitProbeHandler>("tests", filters: [t => t == typeof(RateLimitProbeHandler)]));
    }

    // The web host reads it from the environment while the host is built (as App Service passes it).
    protected override Task BeforeHostStartAsync()
    {
        Environment.SetEnvironmentVariable(ForwardedHeadersVariable, "true");
        return Task.CompletedTask;
    }

    protected override void AfterHostBuilt() => Environment.SetEnvironmentVariable(ForwardedHeadersVariable, null);
}

[CollectionDefinition(Name)]
public sealed class RateLimitCollection : ICollectionFixture<RateLimitAppFactory>
{
    public const string Name = "RateLimit";
}

public sealed record RateLimitProbeRequest;

public sealed record RateLimitProbeResponse(bool Ok);

[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.SignIn)]
public sealed class RateLimitProbeHandler
{
    public Task<RateLimitProbeResponse> Handle(RateLimitProbeRequest _) => Task.FromResult(new RateLimitProbeResponse(true));
}
