using Bss.Identity.Constants;
using Bss.Identity.Models;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;

namespace Bss.Identity.Services;

internal static class OAuthTicketHandlers
{
    /// <summary>Where a failed or cancelled Google or GitHub sign-in ends (G6-C2 shows "didn't finish").</summary>
    public const string FailurePath = "/sign-in?error=provider";

    public async static Task OnCreatingOAuthTicket(OAuthCreatingTicketContext context)
    {
        if (context.Identity == null)
        {
            Fail(context, "No identity found.");
        }

        var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var signInManager = context.HttpContext.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>();

        var userName = context.Identity.FindFirst(ClaimTypes.Name)?.Value;
        var email = context.Identity.FindFirst(ClaimTypes.Email)?.Value;

        if (email != null)
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user == null)
            {
                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                };

                var createResult = await userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                {
                    Fail(context, "Failed to create user.");
                }

                await userManager.AddToRoleAsync(user, Roles.User);
            }

            await signInManager.SignInAsync(user, isPersistent: false);
            
            context.Success();
        }
        else
        {
            Fail(context, "Email claim not found.");
        }
    }

    /// <summary>
    /// A cancelled or failed Google or GitHub sign-in (provider error, user cancelled, lost state cookie, or a failure
    /// in <see cref="OnCreatingOAuthTicket"/>) goes back to the frontend's sign-in page instead of ending on a server
    /// error. The log line has the provider and the kind of failure only: never the message, which may carry provider
    /// text.
    /// </summary>
    public static Task OnRemoteFailure(RemoteFailureContext context)
    {
        var services = context.HttpContext.RequestServices;
        services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(OAuthTicketHandlers).FullName!)
            .LogWarning("External sign-in with {Provider} did not finish ({Failure}).", context.Scheme.Name, context.Failure?.GetType().Name);

        var baseUrl = services.GetRequiredService<IOptions<FrontendConfiguration>>().Value.BaseUrl.Trim().TrimEnd('/');
        context.Response.Redirect(baseUrl + FailurePath);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The OAuth handlers ignore <c>context.Fail</c> in OnCreatingTicket and go on with the ticket, so a failure throws:
    /// the remote authentication handler turns it into <see cref="OnRemoteFailure"/>. Fixed messages only (the
    /// framework logs them): never an email address.
    /// </summary>
    [DoesNotReturn]
    private static void Fail(OAuthCreatingTicketContext context, string reason)
    {
        context.Fail(reason);
        throw new AuthenticationFailureException(reason);
    }
}
