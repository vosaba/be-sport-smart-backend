using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Emails;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bss.Notifications.Jobs;

/// <summary>
/// Durable, daily at 14:00 UTC (<c>Jobs:CronJobs</c>): "time to measure again" (G5-C3).
/// <list type="number">
/// <item>Finds every due athlete (<see cref="MeasureAgainScan"/>: newest height + RemeasureAfterDays &lt;= today).</item>
/// <item>Leaves out athletes whose item for that height date already exists (key
/// <c>measure-again:{athleteId}:{yyyy-MM-dd}</c>, G1-C7's id): no repeat until a newer height is saved and ages
/// again.</item>
/// <item>Per parent, in its own unit of work: one MeasureAgain item per newly due athlete (always written: it is the
/// dedupe anchor, whatever the in-app setting) and, when the parent's "time to measure again" email is on (off by
/// default), one <c>measure-again</c> email naming only those athletes (outbox key
/// <c>measure-again:{parentUserId}:{hash of athleteId:date,…}</c>).</item>
/// </list>
/// A second run the same day finds nothing new. A run that races another one gets a unique violation for that parent and
/// takes it as done. Logs carry counts only.
/// </summary>
[Job(nameof(MeasureAgainJob))]
public sealed class MeasureAgainJob(
    MeasureAgainScan scan,
    INotificationsDbContext db,
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    ILogger<MeasureAgainJob> logger) : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var due = await scan.FindDueAsync(today, cancellationToken);

        var keys = due.Select(x => MeasureAgainScan.NotificationKey(x.AthleteId, x.LastHeightOn)).ToList();
        var existing = new HashSet<string>(
            await db.Notifications.Where(x => keys.Contains(x.DedupKey)).Select(x => x.DedupKey).ToListAsync(cancellationToken),
            StringComparer.Ordinal);

        var parents = due
            .Where(x => !existing.Contains(MeasureAgainScan.NotificationKey(x.AthleteId, x.LastHeightOn)))
            .GroupBy(x => x.ParentUserId)
            .ToList();

        int items = 0, emails = 0, raced = 0;
        foreach (var parent in parents)
        {
            using var scope = scopes.CreateScope();
            var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
            var parentDb = scope.ServiceProvider.GetRequiredService<INotificationsDbContext>();
            try
            {
                var result = await writer.AddAsync(
                    parent.Key,
                    NotificationType.MeasureAgain,
                    parent.Select(x => new AthleteNotification(
                        x.AthleteId,
                        MeasureAgainScan.NotificationKey(x.AthleteId, x.LastHeightOn),
                        new Dictionary<string, object>
                        {
                            [NotificationDataKeys.LastMeasuredOn] = x.LastHeightOn,
                            [NotificationDataKeys.DueOn] = x.DueOn,
                        })).ToList(),
                    new NotificationEmail(
                        MeasureAgainEmail.TemplateName,
                        new MeasureAgainEmailData(parent.Select(x => new MeasureAgainEmailAthlete(x.AthleteId, x.LastHeightOn)).ToArray()),
                        EmailKey(parent.Key, parent)),
                    cancellationToken);

                await parentDb.SaveChangesAsync(cancellationToken);
                items += result.Added.Count;
                emails += result.Email is null ? 0 : 1;
            }
            catch (Exception ex) when (INotificationWriter.IsDuplicateKey(ex))
            {
                // Another run wrote this parent's items first.
                raced++;
            }
        }

        logger.LogInformation(
            "Measure again: {Due} athletes due, {Items} new items for {Parents} parents, {Emails} emails queued, {Raced} parents already done by another run.",
            due.Count, items, parents.Count, emails, raced);
    }

    /// <summary>
    /// The email's outbox key: the parent and the newly due athletes with their height dates, hashed so it stays short
    /// (an outbox key holds no '@' and at most 200 characters).
    /// </summary>
    public static string EmailKey(Guid parentUserId, IEnumerable<DueAthlete> athletes)
    {
        var list = string.Join(',', athletes
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.AthleteId:D}:{x.LastHeightOn:yyyy-MM-dd}"))
            .Order(StringComparer.Ordinal));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(list)))[..32].ToLowerInvariant();
        return $"measure-again:{parentUserId:D}:{hash}";
    }
}
