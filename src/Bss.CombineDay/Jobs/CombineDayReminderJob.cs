using System.Globalization;
using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Jobs;

/// <summary>
/// Durable, hourly at minute 5 (<c>Jobs:CronJobs</c>): "Combine Day is tomorrow" (G5-C6).
/// <list type="number">
/// <item>Reads <b>only Confirmed tickets</b> that still have an athlete, a date and a start, and no
/// <c>ReminderSentAt</c>. Requested, asked-to-move, completed and cancelled tickets are never reminded.</item>
/// <item>A ticket is due when its <c>ScheduledOn</c> is tomorrow in its own time zone and the local time there is at
/// least <c>CombineDay:ReminderLocalTime</c> (10:00). A ticket confirmed after 10:00 the day before is reminded at the
/// next run; one confirmed for the same day never is (its date is today, not tomorrow). A late run (the host slept)
/// still sends while the visit is tomorrow.</item>
/// <item>Per parent, date and place, in its own unit of work: one <c>CombineDayReminder</c> item per ticket (key
/// <c>combine-day-reminder:{ticketId}:{date}T{start}</c>, so once per visit and again after a move), one
/// <c>combine-day-reminder</c> email when the parent's Combine Day email is on, and <c>ReminderSentAt</c> on each
/// ticket. A run that races another one gets a unique violation for that group and takes it as done.</item>
/// </list>
/// Logs carry counts only.
/// </summary>
[Job(nameof(CombineDayReminderJob))]
public sealed class CombineDayReminderJob(
    ICombineDayDbContext db,
    IServiceScopeFactory scopes,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider,
    ILogger<CombineDayReminderJob> logger) : IJob
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var due = await FindDueAsync(now, cancellationToken);

        var groups = due
            .GroupBy(x => (x.ParentUserId, x.Ticket.ScheduledOn, x.Ticket.TimeZoneId, x.Ticket.PlaceName, x.Ticket.PlaceAddress))
            .ToList();

        int items = 0, emails = 0, raced = 0;
        foreach (var group in groups)
        {
            using var scope = scopes.CreateScope();
            var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
            var groupDb = scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>();
            var ids = group.Select(x => x.Ticket.Id).ToList();
            try
            {
                var tickets = await groupDb.CombineDayTickets
                    .Where(t => ids.Contains(t.Id) && t.Status == CombineDayTicketStatus.Confirmed && t.ReminderSentAt == null)
                    .OrderBy(t => t.StartTime).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
                    .ToListAsync(cancellationToken);
                if (tickets.Count == 0)
                {
                    continue;
                }

                var requestOf = group.ToDictionary(x => x.Ticket.Id, x => x.RequestId);
                var first = tickets[0];
                var result = await writer.AddAsync(
                    group.Key.ParentUserId,
                    NotificationType.CombineDayReminder,
                    tickets.Select(t => new AthleteNotification(
                        t.AthleteId!.Value,
                        CombineDayTicketEmails.ReminderItemKey(t.Id, t.ScheduledOn!.Value, t.StartTime!.Value),
                        CombineDayStaffChanges.ScheduleData(requestOf[t.Id], t))).ToList(),
                    new NotificationEmail(
                        CombineDayTicketEmails.ReminderTemplate,
                        new CombineDayReminderEmailData(tickets.Select(t => t.Id).ToArray(), first.ScheduledOn!.Value),
                        CombineDayTicketEmails.ReminderEmailKey(group.Key.ParentUserId, first.Id, first.ScheduledOn!.Value, first.StartTime!.Value)),
                    cancellationToken);

                foreach (var ticket in tickets)
                {
                    ticket.MarkReminderSent(now);
                }

                await groupDb.SaveChangesAsync(cancellationToken);
                items += result.Added.Count;
                emails += result.Email is null ? 0 : 1;
            }
            catch (Exception ex) when (INotificationWriter.IsDuplicateKey(ex))
            {
                // Another run reminded these tickets first.
                raced++;
            }
        }

        logger.LogInformation(
            "Combine Day reminder: {Due} tickets due, {Items} new items and {Emails} emails for {Groups} parent visits, {Raced} already done by another run.",
            due.Count, items, emails, groups.Count, raced);
    }

    /// <summary>
    /// Confirmed tickets without a reminder whose date is tomorrow in their zone, once it is past the reminder time
    /// there. The database narrows by date (tomorrow somewhere on Earth is within a day of the UTC date); the zone rule
    /// runs here.
    /// </summary>
    internal async Task<List<DueTicket>> FindDueAsync(DateTime nowUtc, CancellationToken ct)
    {
        var reminderAt = ReminderLocalTime();
        var utcToday = DateOnly.FromDateTime(nowUtc);
        var from = utcToday;
        var to = utcToday.AddDays(2);

        var candidates = await db.CombineDayTickets
            .AsNoTracking()
            .Where(t => t.Status == CombineDayTicketStatus.Confirmed
                && t.ReminderSentAt == null
                && t.AthleteId != null
                && t.ScheduledOn != null && t.StartTime != null && t.TimeZoneId != null
                && t.ScheduledOn >= from && t.ScheduledOn <= to)
            .Join(db.CombineDayRequests, t => t.RequestId, r => r.Id, (t, r) => new { Ticket = t, r.ParentUserId })
            .ToListAsync(ct);

        var due = new List<DueTicket>();
        foreach (var row in candidates)
        {
            if (!CombineDayTimes.TryFindZone(row.Ticket.TimeZoneId!, out var zone))
            {
                continue;
            }

            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            var localToday = DateOnly.FromDateTime(local);
            if (row.Ticket.ScheduledOn == localToday.AddDays(1) && TimeOnly.FromDateTime(local) >= reminderAt)
            {
                due.Add(new DueTicket(row.ParentUserId, row.Ticket.RequestId, row.Ticket));
            }
        }

        return due;
    }

    private TimeOnly ReminderLocalTime()
    {
        var value = options.Value.ReminderLocalTime;
        return TimeOnly.TryParseExact(value, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw new InvalidOperationException("CombineDay:ReminderLocalTime must be a local time as HH:mm, e.g. 10:00.");
    }

    internal sealed record DueTicket(Guid ParentUserId, Guid RequestId, CombineDayTicket Ticket);
}
