using Bss.Core.Bl.Services;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Commands.Users.RequestAssessment;

/// <summary>
/// The old "request an assessment" notice to the admin address. The frontend no longer calls it; Combine Day requests
/// (G5) replace it. Kept until a later cleanup removes it.
/// </summary>
[Obsolete("Replaced by Combine Day requests (G5); remove in a later cleanup.")]
[Authorize(Roles = "User")]
public class RequestAssessmentHandler(
    ILogger<RequestAssessmentHandler> logger,
    INotificationService notificationService,
    IUserContext userContex)
{
    public async Task Handle(RequestAssessmentRequest request)
    {
        if (request.MeasureValues.Count == 0)
        {
            logger.LogWarning("RequestAssessmentHandler: MeasureValues is empty.");
        }

        // No email address, ZIP or name in logs (01-base "Privacy in logs").
        logger.LogTrace("A user requested an assessment.");

        await notificationService.SendNewRequestAdminNotificationAsync(
            userContex.Email!,
            request.Zip,
            request.Name,
            request.Phone,
            request.MeasureValues);
    }
}
