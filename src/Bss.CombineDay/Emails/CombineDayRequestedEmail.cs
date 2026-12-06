using Bss.Athletes.Data;
using Bss.CombineDay.Data;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.CombineDay.Emails;

/// <summary>
/// "We got your Combine Day request" (p09 "Emails", request received): template <see cref="TemplateName"/>, category
/// CombineDay (unsubscribe link in the footer). Body: the athletes' names, ZIP, preferred days, "We'll contact you
/// within 2 days at {phone}", button to <c>/combine-day</c>. The outbox row holds ids only; ZIP, days and phone are read
/// from the request at send time.
/// </summary>
public static class CombineDayRequestedEmail
{
    public const string TemplateName = "combine-day-requested";

    /// <summary>The outbox and notification key of a request's "request received" event.</summary>
    public static string DedupKey(Guid requestId) => $"combine-day-requested:{requestId:D}";

    /// <summary>The in-app item's key for one athlete of the request (G1-C7's item id).</summary>
    public static string ItemKey(Guid requestId, Guid athleteId) => $"combine-day-requested:{requestId:D}:{athleteId:D}";

    /// <summary>The template alone (the email previews register it without the app).</summary>
    public static IServiceCollection AddCombineDayRequestedTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(CombineDayRequestedEmail).Assembly, TemplateName, EmailCategory.CombineDay);

    internal static IServiceCollection AddCombineDayRequestedEmail(this IServiceCollection services)
        => services.AddOutboxEmail<CombineDayRequestedEmailBuilder>(typeof(CombineDayRequestedEmail).Assembly, TemplateName, EmailCategory.CombineDay);
}

/// <summary>The outbox data of a <c>combine-day-requested</c> email: ids only.</summary>
public sealed record CombineDayRequestedEmailData(Guid RequestId, Guid[] AthleteIds);

/// <summary>
/// Builds the email at send time: the request's ZIP, days and phone, and today's names of the athletes still there.
/// The request gone → skipped (RequestDeleted); every athlete gone → skipped (AthleteDeleted).
/// </summary>
internal sealed class CombineDayRequestedEmailBuilder(ICombineDayDbContext db, IAthletesDbContext athletes) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayRequestedEmailData>();
        var request = await db.CombineDayRequests
            .AsNoTracking()
            .Where(x => x.Id == data.RequestId && x.ParentUserId == context.ParentUserId)
            .Select(x => new { x.Zip, x.PreferredDays, x.Phone })
            .SingleOrDefaultAsync(ct);

        if (request is null)
        {
            return EmailBuildResult.Skip(CombineDaySkipReasons.RequestDeleted);
        }

        var names = await athletes.Athletes
            .AsNoTracking()
            .Where(x => data.AthleteIds.Contains(x.Id) && x.ParentUserId == context.ParentUserId)
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var ordered = data.AthleteIds.Where(names.ContainsKey).Select(x => names[x]).ToList();
        if (ordered.Count == 0)
        {
            return EmailBuildResult.Skip(EmailSkipReasons.AthleteDeleted);
        }

        return EmailBuildResult.Send(new EmailModel()
            .Set("athletes", EmailBlocks.AndList(ordered))
            .Set("zip", request.Zip)
            .Set("preferredDays", CombineDayEmailText.Days(request.PreferredDays))
            .Set("phone", request.Phone));
    }
}
