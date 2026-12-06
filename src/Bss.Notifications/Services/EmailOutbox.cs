using System.Text.Json;
using Bss.Athletes.Abstractions;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Notifications.Services;

internal sealed class EmailOutbox(
    INotificationsDbContext db,
    IEmailRenderer renderer,
    IServiceProvider services,
    NotificationSuppression suppression,
    TimeProvider timeProvider) : IEmailOutbox
{
    public const int MaxDedupKeyLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public EmailOutboxItem? AddForParent(Guid parentUserId, string template, object data, string dedupKey)
    {
        if (parentUserId == Guid.Empty)
        {
            throw new ArgumentException("A parent email needs the parent's user id.", nameof(parentUserId));
        }

        var category = CheckTemplate(template, staff: false);
        return Add(parentUserId, toStaff: false, template, category, data, dedupKey);
    }

    public EmailOutboxItem? AddForStaff(string template, object data, string dedupKey)
    {
        var category = CheckTemplate(template, staff: true);
        return Add(null, toStaff: true, template, category, data, dedupKey);
    }

    public async Task<bool> ExistsAsync(string dedupKey, CancellationToken ct)
        => await db.EmailOutboxItems.AnyAsync(x => x.DedupKey == dedupKey, ct);

    private EmailOutboxItem? Add(Guid? parentUserId, bool toStaff, string template, EmailCategory category, object data, string dedupKey)
    {
        CheckDedupKey(dedupKey);
        var json = SerializeData(template, data);

        // The dev seed deletes and recreates its accounts: no email for that.
        if (suppression.Suppressed)
        {
            return null;
        }

        var item = new EmailOutboxItem(parentUserId, toStaff, template, category, json, dedupKey, timeProvider.GetUtcNow().UtcDateTime);
        db.Push(item);
        return item;
    }

    private EmailCategory CheckTemplate(string template, bool staff)
    {
        var info = renderer.Templates.FirstOrDefault(x => x.Name == template)
            ?? throw new ArgumentException($"Email template '{template}' is not registered.", nameof(template));

        if (services.GetKeyedService<IEmailModelBuilder>(template) == null)
        {
            throw new ArgumentException($"Email template '{template}' has no model builder (register it with AddOutboxEmail).", nameof(template));
        }

        var ok = staff ? info.Category == EmailCategory.Staff : info.Category.IsParentNotification();
        if (!ok)
        {
            throw new ArgumentException(
                $"Email template '{template}' is a {info.Category} email: it can't be sent {(staff ? "to staff" : "to a parent")}.",
                nameof(template));
        }

        return info.Category;
    }

    private static void CheckDedupKey(string dedupKey)
    {
        if (string.IsNullOrWhiteSpace(dedupKey) || dedupKey.Length > MaxDedupKeyLength || dedupKey.Contains('@'))
        {
            throw new ArgumentException($"A dedupe key is 1 to {MaxDedupKeyLength} characters of ids and dates (no email address).", nameof(dedupKey));
        }
    }

    /// <summary>JSON of the data; a string holding '@' (an email address) is refused.</summary>
    private static string SerializeData(string template, object data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var element = JsonSerializer.SerializeToElement(data, data.GetType(), Json);
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"Email {template}: the outbox data must be an object.", nameof(data));
        }

        if (HoldsAddress(element))
        {
            throw new ArgumentException(
                $"Email {template}: the outbox data holds an email address. Keep ids only; the address is looked up at send time.",
                nameof(data));
        }

        return element.GetRawText();
    }

    private static bool HoldsAddress(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString()!.Contains('@'),
        JsonValueKind.Object => element.EnumerateObject().Any(x => x.Name.Contains('@') || HoldsAddress(x.Value)),
        JsonValueKind.Array => element.EnumerateArray().Any(HoldsAddress),
        _ => false,
    };
}
