using System.Text.Json;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;

namespace Bss.Notifications.Services;

internal sealed class NotificationWriter(
    INotificationsDbContext db,
    IEmailOutbox outbox,
    IEmailRenderer renderer,
    NotificationSettings settings,
    TimeProvider timeProvider) : INotificationWriter
{
    public const int MaxDedupKeyLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<NotificationWriteResult> AddAsync(
        Guid parentUserId,
        IReadOnlyCollection<Guid> athleteIds,
        NotificationType type,
        object data,
        string dedupKey,
        string? emailTemplate,
        object? emailData,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(athleteIds);
        CheckDedupKey(dedupKey);

        var athletes = athleteIds.Distinct().Select(x => new AthleteNotification(x, $"{dedupKey}:{x:D}", data)).ToList();
        NotificationEmail? email = null;
        if (emailTemplate is not null)
        {
            email = new NotificationEmail(emailTemplate, emailData ?? throw new ArgumentNullException(nameof(emailData)), dedupKey);
        }
        else if (emailData is not null)
        {
            throw new ArgumentException("Email data without an email template.", nameof(emailData));
        }

        return AddAsync(parentUserId, type, athletes, email, ct);
    }

    public async Task<NotificationWriteResult> AddAsync(
        Guid parentUserId,
        NotificationType type,
        IReadOnlyCollection<AthleteNotification> athletes,
        NotificationEmail? email,
        CancellationToken ct)
    {
        if (parentUserId == Guid.Empty)
        {
            throw new ArgumentException("A notification needs the parent's user id.", nameof(parentUserId));
        }

        ArgumentNullException.ThrowIfNull(athletes);
        if (athletes.Count == 0)
        {
            throw new ArgumentException("A notification is about at least one athlete.", nameof(athletes));
        }

        var category = type.Category();
        if (email is not null)
        {
            CheckEmailTemplate(email.Template, category);
        }

        // Check everything before staging anything.
        var rows = athletes
            .Select(x =>
            {
                if (x.AthleteId == Guid.Empty)
                {
                    throw new ArgumentException("A notification needs the athlete's id.", nameof(athletes));
                }

                CheckDedupKey(x.DedupKey);
                return (x.AthleteId, x.DedupKey, Data: SerializeData(type, x.Data));
            })
            .ToList();

        if (rows.Select(x => x.DedupKey).Distinct(StringComparer.Ordinal).Count() != rows.Count)
        {
            throw new ArgumentException("Two rows of one notification have the same key.", nameof(athletes));
        }

        var keys = rows.Select(x => x.DedupKey).ToList();
        var existing = new HashSet<string>(
            await db.Notifications.Where(x => keys.Contains(x.DedupKey)).Select(x => x.DedupKey).ToListAsync(ct),
            StringComparer.Ordinal);
        existing.UnionWith(db.Staged<Notification>().Select(x => x.DedupKey));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var added = new List<Notification>();
        foreach (var row in rows.Where(x => !existing.Contains(x.DedupKey)))
        {
            var notification = new Notification(parentUserId, row.AthleteId, type, row.Data, row.DedupKey, now);
            db.Push(notification);
            added.Add(notification);
        }

        if (added.Count == 0 || email is null)
        {
            return new NotificationWriteResult(added, null);
        }

        // The email follows the category's email setting now; the dispatcher checks it again at send time.
        var preferences = await settings.GetAsync(parentUserId, ct);
        if (!preferences.Email(category) || await outbox.ExistsAsync(email.DedupKey, ct))
        {
            return new NotificationWriteResult(added, null);
        }

        var item = outbox.AddForParent(parentUserId, email.Template, email.Data, email.DedupKey);
        return new NotificationWriteResult(added, item is null ? null : new EmailOutboxItemRef(item.Id, item.DedupKey));
    }

    private void CheckEmailTemplate(string template, NotificationCategory category)
    {
        var info = renderer.Templates.FirstOrDefault(x => x.Name == template)
            ?? throw new ArgumentException($"Email template '{template}' is not registered.", nameof(template));

        if (NotificationSettings.ToNotificationCategory(info.Category) != category)
        {
            throw new ArgumentException(
                $"Email template '{template}' is a {info.Category} email; a {category} notification needs a {category} email.",
                nameof(template));
        }
    }

    private static void CheckDedupKey(string dedupKey)
    {
        if (string.IsNullOrWhiteSpace(dedupKey) || dedupKey.Length > MaxDedupKeyLength || dedupKey.Contains('@'))
        {
            throw new ArgumentException($"A notification key is 1 to {MaxDedupKeyLength} characters of ids and dates (no email address).", nameof(dedupKey));
        }
    }

    /// <summary>JSON of the data: a flat object of strings (or null) under <see cref="NotificationDataKeys"/>; no '@'.</summary>
    internal static string SerializeData(NotificationType type, object data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var element = JsonSerializer.SerializeToElement(data, data.GetType(), Json);
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"Notification {type}: the data must be an object.", nameof(data));
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!NotificationDataKeys.All.Contains(property.Name))
            {
                throw new ArgumentException(
                    $"Notification {type}: '{property.Name}' is not a notification data key (ids, dates and place only; see NotificationDataKeys).",
                    nameof(data));
            }

            if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                throw new ArgumentException($"Notification {type}: '{property.Name}' must be a string (or null).", nameof(data));
            }

            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString()!.Contains('@'))
            {
                throw new ArgumentException($"Notification {type}: '{property.Name}' holds an email address.", nameof(data));
            }
        }

        return element.GetRawText();
    }

    /// <summary>The stored data as string values (what GetNotifications returns).</summary>
    internal static IReadOnlyDictionary<string, string?> ReadData(string json)
        => JsonSerializer.Deserialize<Dictionary<string, string?>>(json, Json) ?? new Dictionary<string, string?>();
}
