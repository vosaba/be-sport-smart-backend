using Bss.Athletes.Data;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.CombineDay.Emails;

/// <summary>
/// "Combine Day request changed · ZIP 12345" (p10 "Staff emails", request changed): template
/// <see cref="TemplateName"/>, category Staff, no unsubscribe link. One template, four kinds
/// (<see cref="StaffCombineDayChangeKinds"/>): the parent asked to move (with the new preferred days), the parent
/// cancelled (with their reason), an athlete was removed (no name), a family closed their account (no name). The last
/// two keep the ZIP and the request date in the outbox row, so the email is built although the rows are gone; the
/// first two read them from the request at send time. Never skipped.
/// </summary>
public static class StaffCombineDayChangedEmail
{
    public const string TemplateName = "staff-combine-day-changed";

    /// <summary>The parent asked to move or changed the preferred days: a new key per action.</summary>
    public static string ActionKey(Guid actionId) => $"staff-combine-day-changed:{actionId:D}";

    /// <summary>The athlete of this ticket was deleted (once per ticket).</summary>
    public static string AthleteRemovedKey(Guid ticketId) => $"staff-combine-day-changed:athlete-removed:{ticketId:D}";

    /// <summary>The family closed the account while this request had open tickets (once per request).</summary>
    public static string AccountClosedKey(Guid requestId) => $"staff-combine-day-changed:account-closed:{requestId:D}";

    public static IServiceCollection AddStaffCombineDayChangedTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(StaffCombineDayChangedEmail).Assembly, TemplateName, EmailCategory.Staff);

    internal static IServiceCollection AddStaffCombineDayChangedEmail(this IServiceCollection services)
        => services.AddOutboxEmail<StaffCombineDayChangedEmailBuilder>(typeof(StaffCombineDayChangedEmail).Assembly, TemplateName, EmailCategory.Staff);
}

public static class StaffCombineDayChangeKinds
{
    public const string AskedToMove = "AskedToMove";
    public const string ParentCancelled = "ParentCancelled";
    public const string AthleteRemoved = "AthleteRemoved";
    public const string AccountClosed = "AccountClosed";
}

/// <summary>
/// The outbox data of a <c>staff-combine-day-changed</c> email: ids, days, the parent's reason (an enum name), and, for
/// AthleteRemoved and AccountClosed only, the ZIP and the request date. Never a name or a phone number.
/// </summary>
public sealed record StaffCombineDayChangedEmailData(
    string Kind,
    Guid? RequestId,
    Guid[]? TicketIds = null,
    string[]? PreferredDays = null,
    string? Reason = null,
    string? Zip = null,
    DateOnly? RequestedOn = null);

internal sealed class StaffCombineDayChangedEmailBuilder(
    ICombineDayDbContext db,
    IAthletesDbContext athletes,
    TimeProvider timeProvider) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<StaffCombineDayChangedEmailData>();
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        if (data.Kind is StaffCombineDayChangeKinds.AthleteRemoved or StaffCombineDayChangeKinds.AccountClosed)
        {
            return EmailBuildResult.Send(Removal(data, today));
        }

        var request = data.RequestId is { } requestId
            ? await db.CombineDayRequests.AsNoTracking().Include(x => x.Tickets).SingleOrDefaultAsync(x => x.Id == requestId, ct)
            : null;
        var tickets = request?.Tickets.Where(x => data.TicketIds?.Contains(x.Id) == true).OrderBy(x => x.CreatedAt).ToList() ?? [];
        var names = await NamesAsync(tickets, ct);

        var paragraphs = new List<EmailFragment>();
        if (names.Count > 0)
        {
            paragraphs.Add(EmailBlocks.Paragraph(EmailBlocks.Join(EmailBlocks.Text("For "), EmailBlocks.AndList(names), EmailBlocks.Text("."))));
        }

        string headline;
        if (data.Kind == StaffCombineDayChangeKinds.ParentCancelled)
        {
            headline = "A parent cancelled";
            var reason = Enum.TryParse<CombineDayParentReason>(data.Reason, out var parsed) ? parsed : (CombineDayParentReason?)null;
            paragraphs.Add(EmailBlocks.Paragraph($"Their reason: {CombineDayEmailText.ParentReason(reason)}"));
        }
        else
        {
            var dated = tickets.Any(x => x.ScheduledOn != null);
            headline = dated ? "A parent asked to move" : "A parent changed the preferred days";
            paragraphs.Add(EmailBlocks.Paragraph(data.PreferredDays is { Length: > 0 } days
                ? $"New preferred days: {CombineDayEmailText.Days(days)}."
                : $"Preferred days unchanged: {(request is null ? CombineDayEmailText.Missing : CombineDayEmailText.Days(request.PreferredDays))}."));
            if (dated)
            {
                paragraphs.Add(EmailBlocks.Paragraph("The ticket keeps its date until you move it."));
            }
        }

        if (request is not null)
        {
            paragraphs.Add(EmailBlocks.Rows([
                new("Requested", CombineDayEmailText.Date(request.RequestedOn, today)),
                new("Phone", request.Phone),
            ]));
        }

        return EmailBuildResult.Send(new EmailModel()
            .Set("zip", request?.Zip ?? CombineDayEmailText.Missing)
            .Set("headline", headline)
            .Set("detail", EmailBlocks.Join(paragraphs)));
    }

    private static EmailModel Removal(StaffCombineDayChangedEmailData data, DateOnly today)
    {
        var zip = data.Zip ?? CombineDayEmailText.Missing;
        var on = data.RequestedOn is { } date ? CombineDayEmailText.Date(date, today) : CombineDayEmailText.Missing;
        var model = new EmailModel().Set("zip", zip);

        return data.Kind == StaffCombineDayChangeKinds.AccountClosed
            ? model
                .Set("headline", "A family closed their account")
                .Set("detail", EmailBlocks.Paragraph($"A family closed their account; their request (ZIP {zip}, {on}) is cancelled."))
            : model
                .Set("headline", "An athlete was removed from the request")
                .Set("detail", EmailBlocks.Join(
                    EmailBlocks.Paragraph("A parent deleted an athlete from their family, so that athlete’s open ticket is cancelled."),
                    EmailBlocks.Rows([new("Requested", on), new("ZIP", zip)])));
    }

    private async Task<List<string>> NamesAsync(IReadOnlyList<CombineDayTicket> tickets, CancellationToken ct)
    {
        var ids = tickets.Where(x => x.AthleteId != null).Select(x => x.AthleteId!.Value).ToList();
        var found = await athletes.Athletes.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return ids.Where(found.ContainsKey).Select(x => found[x]).ToList();
    }
}
