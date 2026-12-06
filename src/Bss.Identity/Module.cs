using Microsoft.Extensions.Hosting;
using Bss.Identity.Configuration;
using Bss.Identity.Data;
using Bss.Identity.Enums;
using Bss.Identity.Extensions;
using Bss.Identity.Jobs;
using Bss.Identity.Models;
using Bss.Identity.PasswordReset;
using Bss.Identity.Services;
using Bss.Infrastructure.Commands;
using Bss.Infrastructure.Configuration;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Text;

namespace Bss.Identity;

public class Module(IConfiguration configuration, IHostEnvironment environment)
{
    public void ConfigureServices(IServiceCollection services)
    {
        var config = configuration.GetConfiguration<BssIdentityConfiguration>();

        services.AddHttpContextAccessor();

        services.AddAuthentication(option =>
        {
            option.DefaultAuthenticateScheme =
            option.DefaultChallengeScheme =
            option.DefaultScheme = AuthenticationSchemes.BearerJwt;
        })
        .AddGitHub(SupportedOAuthProviders.Github.ToString(), githubOptions =>
        {
            githubOptions.ClientId = config.Github.ClientId;
            githubOptions.ClientSecret = config.Github.ClientSecret;
            githubOptions.CallbackPath = new PathString(config.Github.CallbackPath);

            githubOptions.Scope.Add("user:email");

            githubOptions.Events = new OAuthEvents
            {
                OnCreatingTicket = OAuthTicketHandlers.OnCreatingOAuthTicket,
                OnRemoteFailure = OAuthTicketHandlers.OnRemoteFailure,
            };
        })
        .AddGoogle(SupportedOAuthProviders.Google.ToString(), googleOptions =>
        {
            googleOptions.ClientId = config.Google.ClientId;
            googleOptions.ClientSecret = config.Google.ClientSecret;
            googleOptions.CallbackPath = new PathString(config.Google.CallbackPath);

            googleOptions.Scope.Add("email");

            googleOptions.Events = new OAuthEvents
            {
                OnCreatingTicket = OAuthTicketHandlers.OnCreatingOAuthTicket,
                OnRemoteFailure = OAuthTicketHandlers.OnRemoteFailure,
            };
        })
        .AddJwtBearer(options =>
        {
            options.SaveToken = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = config.Jwt.Issuer,
                ValidAudience = config.Jwt.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config.Jwt.SigningKey)),
            };
        });

        services.AddIdentity<ApplicationUser, ApplicationUserRole>()
            .AddEntityFrameworkStores<ApplicationUser, ApplicationUserRole, IIdentityDbContext>()
            .AddDefaultTokenProviders();

        // Password reset (G6-C1): token lifespan, the reset email job and its template.
        services.AddPasswordReset();

        // Sign-in freshness: the security stamp is checked on every request, so a password change, "sign out
        // everywhere" or account deletion ends every other session at once (the default lets a cookie live on for up
        // to 30 minutes). Cost, accepted: each signed-in request reads the user again.
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.None;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

            // Local development only: the app is opened over plain http (localhost and the Tailscale address), where
            // browsers drop a Secure cookie. Frontend (:5174) and API (:8080) share the host, so they are same-site and
            // Lax is enough. Every other environment keeps Secure and SameSite=None.
            if (environment.IsDevelopment())
            {
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            }

            // There are no login or access-denied pages: answer with a status code instead of redirecting,
            // so the frontend gets 401/403 rather than a redirect it cannot follow (seen as a CORS error).
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IdentityInitializerJob>();

        // Addresses for emails, read at send time (G5-C2 outbox).
        services.AddScoped<Bss.Infrastructure.Email.Abstractions.IUserDirectory, UserDirectory>();

        services.AddCommands<Module>(nameof(Identity));
    }
}