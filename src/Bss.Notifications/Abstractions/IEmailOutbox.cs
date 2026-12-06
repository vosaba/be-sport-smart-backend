using System.Data.Common;
using Bss.Notifications.Models;

namespace Bss.Notifications.Abstractions;

/// <summary>
/// Queues emails in the outbox (G5-C2). Each call stages one row on the shared <c>CoreDbContext</c>: nothing is saved
/// until the caller saves its own change, so the email and the change are saved together or not at all.
/// <para>
/// <b>Dedupe.</b> <c>DedupKey</c> is unique, and in EF a unique violation fails the whole SaveChanges. So:
/// - keys written by a request are unique by construction: they hold the id of the row the request creates
///   (<c>combine-day-requested:{requestId}</c>) or a new id per staff action (<c>combine-day-confirmed:{actionId}</c>);
/// - jobs call <see cref="ExistsAsync"/> before adding, and treat <see cref="IsDuplicateKey"/> on save (a retry that
///   raced another run) as "already done".
/// </para>
/// While the dev seed runs (<c>NotificationSuppression</c>), nothing is staged and the methods return null.
/// </summary>
public interface IEmailOutbox
{
    /// <summary>
    /// An email to a parent (template category CombineDay or MeasureAgain). <paramref name="data"/> is serialized to
    /// JSON: ids and non-personal values only (an email address in it throws).
    /// </summary>
    EmailOutboxItem? AddForParent(Guid parentUserId, string template, object data, string dedupKey);

    /// <summary>An email to the staff address (<c>SendGrid:AdminEmail</c>; template category Staff).</summary>
    EmailOutboxItem? AddForStaff(string template, object data, string dedupKey);

    /// <summary>True when a row with this key exists (saved, or staged on this context).</summary>
    Task<bool> ExistsAsync(string dedupKey, CancellationToken ct);

    /// <summary>True when a save failed because a DedupKey already exists.</summary>
    static bool IsDuplicateKey(Exception exception)
    {
        for (var e = exception; e != null; e = e.InnerException)
        {
            if (e is DbException { SqlState: "23505" } db && db.Message.Contains(DedupKeyIndexName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The unique index on <c>DedupKey</c>.</summary>
    const string DedupKeyIndexName = "IX_EmailOutboxItems_DedupKey";
}
