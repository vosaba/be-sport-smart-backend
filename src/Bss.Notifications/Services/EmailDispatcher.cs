using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Services;

/// <summary>
/// Sends due outbox emails (G5-C2), one row per transaction: claim it (<c>FOR UPDATE SKIP LOCKED</c>, so parallel
/// runs never take the same row), build its model, check the parent's setting, look up the address, render, send
/// through the guarded <see cref="IEmailSender"/>, save the row's state, commit. A failure (a non-2xx SendGrid answer,
/// or anything else) is retried after 1, 5 and 30 minutes, then the row is Failed. Logs carry the template, the outbox
/// id and the recipient's domain only.
/// </summary>
public sealed class EmailDispatcher(
    INotificationsDbContext db,
    IServiceProvider services,
    IEmailRenderer renderer,
    IEmailSender sender,
    IUserDirectory users,
    IEmailPreferences preferences,
    IUnsubscribeLinks unsubscribeLinks,
    IOptions<EmailOutboxConfiguration> outboxOptions,
    IOptions<StaffEmailConfiguration> staffOptions,
    TimeProvider timeProvider,
    ILogger<EmailDispatcher> logger)
{
    private const string Savepoint = "before_email";

    /// <summary>Sends up to <c>EmailOutbox:BatchSize</c> due emails; returns how many rows it finished or rescheduled.</summary>
    public async Task<int> DispatchDueAsync(CancellationToken ct)
    {
        var config = outboxOptions.Value;
        var handled = 0;

        for (var i = 0; i < config.BatchSize; i++)
        {
            await using var transaction = await db.BeginTransactionAsync(ct);
            var item = await db.ClaimNextDueEmailAsync(timeProvider.GetUtcNow().UtcDateTime, ct);
            if (item == null)
            {
                await transaction.CommitAsync(ct);
                break;
            }

            await transaction.CreateSavepointAsync(Savepoint, ct);
            item.StartAttempt();
            try
            {
                await SendAsync(item, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Whatever the builder read inside the failed attempt is dropped; the row keeps the attempt.
                await transaction.RollbackToSavepointAsync(Savepoint, ct);
                item.MarkAttemptFailed(Describe(ex), timeProvider.GetUtcNow().UtcDateTime, config.EffectiveRetryDelays);
                logger.LogWarning(
                    "Email {Template} (outbox {OutboxId}) attempt {Attempt} failed: {Error}. {Next}",
                    item.Template, item.Id, item.Attempts, item.LastError,
                    item.Status == EmailOutboxStatus.Failed ? "Given up (Failed)." : $"Next attempt at {item.NextAttemptAt:O}.");
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            handled++;
        }

        return handled;
    }

    private async Task SendAsync(EmailOutboxItem item, CancellationToken ct)
    {
        var builder = services.GetKeyedService<IEmailModelBuilder>(item.Template)
            ?? throw new InvalidOperationException($"No model builder is registered for email {item.Template}.");

        var built = await builder.BuildAsync(
            new EmailBuildContext
            {
                OutboxId = item.Id,
                Template = item.Template,
                Category = item.Category,
                ParentUserId = item.ParentUserId,
                ToStaff = item.ToStaff,
                CreatedAt = item.CreatedAt,
                DataJson = item.Data,
            },
            ct);

        if (built.SkipReason != null || built.Model == null)
        {
            Skip(item, built.SkipReason ?? EmailSkipReasons.AthleteDeleted);
            return;
        }

        string? address;
        if (item.ToStaff)
        {
            address = staffOptions.Value.AdminEmail;
        }
        else
        {
            var parentUserId = item.ParentUserId ?? throw new InvalidOperationException($"Outbox email {item.Id} has no parent.");
            if (!await preferences.AllowsEmailAsync(parentUserId, item.Category, ct))
            {
                Skip(item, EmailSkipReasons.PreferenceOff);
                return;
            }

            var emails = await users.GetEmailsAsync([parentUserId], ct);
            address = emails.GetValueOrDefault(parentUserId);
            built.Model.UnsubscribeUrl = unsubscribeLinks.CreateUrl(parentUserId, item.Category);
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            Skip(item, EmailSkipReasons.NoEmail);
            return;
        }

        var rendered = renderer.Render(item.Template, built.Model);
        var result = await sender.SendAsync(EmailMessage.From(rendered, address), ct);

        if (result.IsSent)
        {
            item.MarkSent(timeProvider.GetUtcNow().UtcDateTime);
        }
        else
        {
            Skip(item, result.Reason ?? EmailSkipReasons.NotAllowed);
        }
    }

    private void Skip(EmailOutboxItem item, string reason)
    {
        item.MarkSkipped(reason, timeProvider.GetUtcNow().UtcDateTime);
        logger.LogInformation("Email {Template} (outbox {OutboxId}) skipped: {Reason}.", item.Template, item.Id, reason);
    }

    /// <summary>What the row and the log keep of a failure: never an exception message that could hold personal data.</summary>
    private static string Describe(Exception ex) => ex switch
    {
        EmailTransportException transport => transport.StatusCode is { } code ? $"{transport.Transport} HTTP {code}" : transport.Transport,
        EmailTemplateException template => $"{nameof(EmailTemplateException)}: {template.Message}",
        _ => ex.GetType().Name,
    };
}
