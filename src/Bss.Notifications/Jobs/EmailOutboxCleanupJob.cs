using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Notifications.Configuration;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Jobs;

/// <summary>Durable, daily: deletes finished outbox rows (Sent, Skipped, Failed) older than 30 days.</summary>
[Job(nameof(EmailOutboxCleanupJob))]
public sealed class EmailOutboxCleanupJob(
    INotificationsDbContext db,
    IOptions<EmailOutboxConfiguration> options,
    TimeProvider timeProvider,
    ILogger<EmailOutboxCleanupJob> logger) : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.Value.KeepFinishedDays);
        var deleted = await db.EmailOutboxItems
            .Where(x => x.Status != EmailOutboxStatus.Pending && x.CreatedAt < before)
            .ExecuteDeleteAsync(cancellationToken);

        logger.LogInformation("Email outbox cleanup: {Count} finished emails deleted.", deleted);
    }
}
