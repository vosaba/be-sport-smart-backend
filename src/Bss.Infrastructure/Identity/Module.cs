using Bss.Infrastructure.Identity.Abstractions;
using Bss.Infrastructure.WebHost.Configurations;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Identity;

internal class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<IUserContext, UserContext>();
    }

    public void Configure(IApplicationBuilder app, IOptions<SecurityConfiguration> securityConfig)
    {
        // CORS must run before authentication and authorization: otherwise their 401/403 answers
        // carry no CORS headers and the browser reports a CORS error instead of the status.
        app.UseCors(x => x
            .WithOrigins(securityConfig.Value.AllowedOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials());

        app.UseAuthentication();
        app.UseAuthorization();

        // Rate limits (Infrastructure.RateLimiting): after CORS, so a 429 carries the CORS headers, and after
        // routing, so the handler's [EnableRateLimiting] policy is known.
        app.UseRateLimiter();
    }
}
