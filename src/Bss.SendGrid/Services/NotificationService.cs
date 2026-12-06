using Bss.Core.Bl.Services;
using Bss.SendGrid.Configurations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Bss.SendGrid.Services;

/// <summary>
/// The old admin notice for RequestAssessment (a SendGrid dynamic template to <c>SendGrid:AdminEmail</c> only). It
/// stays only for that command (G5-C2 item 6): every new email goes through <c>IEmailSender</c> and its guard.
/// </summary>
internal class NotificationService(ISendGridClient sendGridClient, IOptions<SendGridConfiguration> options, ILogger<NotificationService> logger) 
    : INotificationService
{
    private readonly ISendGridClient _sendGridClient = sendGridClient;
    private readonly SendGridConfiguration _configuration = options.Value;
    private readonly ILogger _logger = logger;   

    public async Task SendNewRequestAdminNotificationAsync(string email, string zip, string name, string? phone, IDictionary<string, string>? userData)
    {
        const string templateId = "d-100c5b608f444eba95ad0198ac03c3fe"; // TODO: move to config (non-sensative)
        var templateData = new
        {
            userEmail = email,
            userPhone = phone,
            userName = name,
            userZip = zip,
            userData
        };

        await SendSendGridEmailAsync(_configuration.AdminEmail, templateId, templateData);
    }

    private async Task SendSendGridEmailAsync (string toEmail, string templateId, object templateData)
    {
        try
        {
            var from = new EmailAddress(_configuration.FromEmail, _configuration.FromName);
            var to = new EmailAddress(toEmail);
            var msg = MailHelper.CreateSingleTemplateEmail(from, to, templateId, templateData);

            var response = await _sendGridClient.SendEmailAsync(msg);

            // No address in logs (01-base "Privacy in logs"); SendGrid doesn't throw on 4xx/5xx, so check the status.
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Admin notice handed to SendGrid.");
            }
            else
            {
                _logger.LogError("SendGrid did not accept the admin notice (HTTP {StatusCode}).", (int)response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError("Error sending the admin notice: {Error}.", ex.GetType().Name);
        }
    }
}
