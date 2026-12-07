using System.Globalization;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.CombineDay.Emails;

/// <summary>
/// "Combine Day results are in" (G5-C7; p09 option C "Emails", Results): template <see cref="TemplateName"/>, category
/// CombineDay (unsubscribe link in the footer). Fixed subject (no name). Body: "{athlete}'s results are in", "Measured
/// by a coach on Sat 13 Mar.", one row per facility measure ("Shuttle run 11.8 sec", "Kick speed didn't test"), and
/// the button "See {athlete}'s card" → <c>/scorecard?a={athleteId}</c>. Sent once per ticket, when it becomes
/// Completed. The outbox row holds the ticket id only; the name and the values are read at send time (a correction
/// made before it goes out is what the parent reads).
/// </summary>
public static class CombineDayResultsEmail
{
    public const string TemplateName = "combine-day-results";

    /// <summary>The in-app item of a ticket's results (one per ticket, ever).</summary>
    public static string ItemKey(Guid ticketId) => $"{TemplateName}:{ticketId:D}";

    /// <summary>The email of a ticket's results (one per ticket, ever).</summary>
    public static string EmailKey(Guid ticketId) => $"{TemplateName}:{ticketId:D}";

    /// <summary>The template alone (the email previews register it without the app).</summary>
    public static IServiceCollection AddCombineDayResultsTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(CombineDayResultsEmail).Assembly, TemplateName, EmailCategory.CombineDay);

    internal static IServiceCollection AddCombineDayResultsEmail(this IServiceCollection services)
        => services.AddOutboxEmail<CombineDayResultsEmailBuilder>(typeof(CombineDayResultsEmail).Assembly, TemplateName, EmailCategory.CombineDay);

    /// <summary>A facility measure's label and unit in the email ("Throw speed", "m/s"); others: the name, no unit.</summary>
    public static (string Label, string Unit) Label(string measure) => measure switch
    {
        "shuttle_run" => ("Shuttle run", "sec"),
        "throw" => ("Throw speed", "m/s"),
        "kick" => ("Kick speed", "m/s"),
        _ => (CultureInfo.InvariantCulture.TextInfo.ToTitleCase(measure.Replace('_', ' ')), string.Empty),
    };

    /// <summary>"11.8 sec", "didn’t test".</summary>
    public static string Shown(string measure, string? value, string? notation)
    {
        if (value is null)
        {
            return notation == Notations.DidntTest ? "didn’t test" : "not sure";
        }

        var unit = Label(measure).Unit;
        return unit.Length == 0 ? value : $"{value} {unit}";
    }

    /// <summary>"her", "his", or "the" (gender from the profile's options).</summary>
    public static string Possessive(string gender) => gender switch
    {
        "Female" => "her",
        "Male" => "his",
        _ => "the",
    };
}

/// <summary>The outbox data of <c>combine-day-results</c>: the ticket id only.</summary>
public sealed record CombineDayResultsEmailData(Guid TicketId);

/// <summary>
/// Builds "results are in" at send time from the ticket and today's values. The request gone → RequestDeleted; the
/// athlete gone → AthleteDeleted; the ticket not Completed → TicketChanged.
/// </summary>
internal sealed class CombineDayResultsEmailBuilder(
    ICombineDayDbContext db,
    IAthletesDbContext athletes,
    CombineDayResults results,
    TimeProvider timeProvider)
    : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayResultsEmailData>();
        var tickets = await ParentTickets.LoadAsync(db, athletes, context.ParentUserId, [data.TicketId], ct);
        var completed = tickets.Where(x => x.Ticket.Status == CombineDayTicketStatus.Completed && x.Ticket.ResultsMeasuredOn != null).ToList();
        if (ParentTickets.SkipReason(tickets, completed) is { } skip)
        {
            return EmailBuildResult.Skip(skip);
        }

        var (ticket, athlete) = (completed[0].Ticket, completed[0].Athlete!);
        var shown = (await results.ForTicketsAsync([ticket], ct))[ticket.Id];
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return EmailBuildResult.Send(new EmailModel()
            .Set("athleteName", athlete.Name)
            .Set("athleteId", athlete.Id.ToString("D"))
            .Set("measuredOn", CombineDayTicketEmails.Day(ticket.ResultsMeasuredOn!.Value, today))
            .Set("possessive", CombineDayResultsEmail.Possessive(athlete.Gender))
            .Set("results", EmailBlocks.Rows(shown.Values.Select(x => new KeyValuePair<string, string>(
                CombineDayResultsEmail.Label(x.Measure).Label,
                CombineDayResultsEmail.Shown(x.Measure, x.Value, x.Notation))))));
    }
}
