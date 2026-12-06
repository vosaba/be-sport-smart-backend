using System.Globalization;
using System.Threading.RateLimiting;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Infrastructure.RateLimiting.Configurations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.RateLimiting;

/// <summary>
/// Named fixed-window policies per client address (<see cref="RateLimitPolicies"/>). The middleware
/// (<c>app.UseRateLimiter()</c>) is added in Infrastructure.Identity.Module right after UseAuthorization, after CORS,
/// so a 429 carries the CORS headers.
/// </summary>
internal class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejectedAsync;

            foreach (var policyName in RateLimitPolicies.Defaults.Keys)
            {
                options.AddPolicy(policyName, httpContext => Partition(policyName, httpContext));
            }
        });
    }

    private static RateLimitPartition<string> Partition(string policyName, HttpContext httpContext)
    {
        var config = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingConfiguration>>().Value;
        var key = ClientAddress.PartitionKey(httpContext.Connection.RemoteIpAddress);

        if (!config.Enabled)
        {
            return RateLimitPartition.GetNoLimiter(key);
        }

        var (permitLimit, window) = RateLimitPolicies.Defaults[policyName];
        if (config.Policies.TryGetValue(policyName, out var policyOverride))
        {
            permitLimit = policyOverride.PermitLimit ?? permitLimit;
            window = policyOverride.WindowSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : window;
        }

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? (int)Math.Ceiling(retryAfter.TotalSeconds)
            : 60;
        var retryAfterText = Math.Max(1, retryAfterSeconds).ToString(CultureInfo.InvariantCulture);

        httpContext.Response.Headers.RetryAfter = retryAfterText;

        // Policy name only: no address, no request content.
        var policy = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("Bss.Infrastructure.RateLimiting")
            .LogInformation("Rate limit {Policy} refused a request.", policy);

        await httpContext.Response.WriteAsJsonAsync(new OperationErrorResult
        {
            ErrorCode = RateLimitPolicies.RejectedErrorCode,
            ErrorMessage = "Too many requests. Please try again later.",
            ErrorDetails = [],
            Detail = "Too many requests. Please try again later.",
            ErrorData = new Dictionary<string, string> { ["retryAfterSeconds"] = retryAfterText },
        }, cancellationToken);
    }
}
