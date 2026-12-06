using Bss.Athletes.Data;
using Bss.Athletes.Services;
using Bss.CombineDay.Data;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.CombineDay.Emails;

/// <summary>
/// "New Combine Day request · ZIP 12345 · 2 athletes" (p10 "Staff emails"): template <see cref="TemplateName"/>, category
/// Staff, to <c>SendGrid:AdminEmail</c> only, no unsubscribe link. Body rows: parent email, phone, ZIP, preferred days,
/// each athlete's name, age and gender. The outbox row holds the request id and the athlete count; everything else is
/// read at send time (the parent's address through <see cref="IUserDirectory"/>). Never skipped: an athlete deleted
/// meanwhile reads "an athlete was removed", a request deleted meanwhile says so.
/// </summary>
public static class StaffCombineDayNewEmail
{
    public const string TemplateName = "staff-combine-day-new";

    public static string DedupKey(Guid requestId) => $"staff-combine-day-new:{requestId:D}";

    public static IServiceCollection AddStaffCombineDayNewTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(StaffCombineDayNewEmail).Assembly, TemplateName, EmailCategory.Staff);

    internal static IServiceCollection AddStaffCombineDayNewEmail(this IServiceCollection services)
        => services.AddOutboxEmail<StaffCombineDayNewEmailBuilder>(typeof(StaffCombineDayNewEmail).Assembly, TemplateName, EmailCategory.Staff);
}

/// <summary>The outbox data of a <c>staff-combine-day-new</c> email: the request id and how many athletes it covers.</summary>
public sealed record StaffCombineDayNewEmailData(Guid RequestId, int Count);

internal sealed class StaffCombineDayNewEmailBuilder(
    ICombineDayDbContext db,
    IAthletesDbContext athletes,
    IUserDirectory users,
    TimeProvider timeProvider) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<StaffCombineDayNewEmailData>();
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var request = await db.CombineDayRequests
            .AsNoTracking()
            .Include(x => x.Tickets)
            .SingleOrDefaultAsync(x => x.Id == data.RequestId, ct);

        var model = new EmailModel().Set("count", CombineDayEmailText.Athletes(data.Count));
        if (request is null)
        {
            return EmailBuildResult.Send(model
                .Set("zip", CombineDayEmailText.Missing)
                .Set("rows", EmailBlocks.Paragraph("This request was removed before this email went out: the family closed their account.")));
        }

        var email = (await users.GetEmailsAsync([request.ParentUserId], ct)).GetValueOrDefault(request.ParentUserId);
        var ids = request.Tickets.Where(x => x.AthleteId != null).Select(x => x.AthleteId!.Value).ToList();
        var found = await athletes.Athletes
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);

        var lines = request.Tickets
            .OrderBy(x => x.CreatedAt)
            .Select(x => x.AthleteId is { } id && found.TryGetValue(id, out var a)
                ? $"{a.Name}, {AgeRule.AgeYears(a.BirthYear, a.BirthMonth, today)}, {CombineDayEmailText.Gender(a.Gender)}"
                : "an athlete was removed")
            .ToList();

        return EmailBuildResult.Send(model
            .Set("zip", request.Zip)
            .Set("rows", EmailBlocks.Rows([
                new("Parent", email ?? "no email address"),
                new("Phone", request.Phone),
                new("ZIP", request.Zip),
                new("Preferred days", CombineDayEmailText.Days(request.PreferredDays)),
                new("Athletes", string.Join(" · ", lines)),
            ])));
    }
}
