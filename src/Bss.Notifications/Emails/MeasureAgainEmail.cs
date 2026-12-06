using System.Globalization;
using Bss.Athletes.Data;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Emails;

/// <summary>
/// "Time to measure again" (p09 "Emails"): template <see cref="TemplateName"/> in <c>Emails/</c>, category MeasureAgain,
/// subject "Time for a new measurement" (no name). One paragraph and one button per athlete, to
/// <c>/scorecard?a=&lt;athleteId&gt;</c> (G1-C7's target: the Height entry slip); the footer's unsubscribe link has
/// category MeasureAgain. Queued by <c>MeasureAgainJob</c>.
/// </summary>
public static class MeasureAgainEmail
{
    public const string TemplateName = "measure-again";

    /// <summary>The page the button opens; the athlete goes by id (never a name in an address).</summary>
    public const string ScorecardPath = "/scorecard";

    /// <summary>The template alone (the email previews register it without the app).</summary>
    public static IServiceCollection AddMeasureAgainTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(MeasureAgainEmail).Assembly, TemplateName, EmailCategory.MeasureAgain);

    internal static IServiceCollection AddMeasureAgainEmail(this IServiceCollection services)
        => services.AddOutboxEmail<MeasureAgainEmailBuilder>(typeof(MeasureAgainEmail).Assembly, TemplateName, EmailCategory.MeasureAgain);

    public static string ScorecardUrl(string baseUrl, Guid athleteId) => $"{baseUrl.Trim().TrimEnd('/')}{ScorecardPath}?a={athleteId:D}";

    /// <summary>"5 Sep" (as G1's panel), with the year when it isn't the year of <paramref name="today"/>.</summary>
    public static string ShortDate(DateOnly date, DateOnly today)
        => date.Year == today.Year
            ? date.ToString("d MMM", CultureInfo.InvariantCulture)
            : date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The body for these athletes (name, last height), in the order given.</summary>
    public static EmailModel Model(string baseUrl, IEnumerable<(Guid AthleteId, string Name, DateOnly LastMeasuredOn)> athletes, DateOnly today)
        => new EmailModel().Set("athleteLines", EmailBlocks.Join(athletes.Select(x => EmailBlocks.Join(
            EmailBlocks.Paragraph(EmailBlocks.Join(
                EmailBlocks.Text("It’s been a while since "),
                EmailBlocks.Bold(x.Name),
                EmailBlocks.Text($"’s last height ({ShortDate(x.LastMeasuredOn, today)}). Kids grow; the card should too."))),
            EmailBlocks.Button($"Add {x.Name}’s height", ScorecardUrl(baseUrl, x.AthleteId))))));
}

/// <summary>The outbox data of a <c>measure-again</c> email: the newly due athletes, ids and dates only.</summary>
public sealed record MeasureAgainEmailData(MeasureAgainEmailAthlete[] Athletes);

public sealed record MeasureAgainEmailAthlete(Guid AthleteId, DateOnly LastMeasuredOn);

/// <summary>
/// Builds the email at send time from today's athletes: a deleted athlete is left out; with none left the email is
/// skipped (AthleteDeleted). Names come from the rows now, so a renamed athlete shows the new name.
/// </summary>
internal sealed class MeasureAgainEmailBuilder(
    IAthletesDbContext athletes,
    IOptions<FrontendConfiguration> frontend,
    TimeProvider timeProvider) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<MeasureAgainEmailData>();
        var ids = data.Athletes.Select(x => x.AthleteId).ToList();
        var names = await athletes.Athletes
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.ParentUserId == context.ParentUserId)
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var lines = data.Athletes
            .Where(x => names.ContainsKey(x.AthleteId))
            .Select(x => (x.AthleteId, names[x.AthleteId], x.LastMeasuredOn))
            .ToList();

        if (lines.Count == 0)
        {
            return EmailBuildResult.Skip(EmailSkipReasons.AthleteDeleted);
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return EmailBuildResult.Send(MeasureAgainEmail.Model(frontend.Value.BaseUrl, lines, today));
    }
}
