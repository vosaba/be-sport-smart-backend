using System.Globalization;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Configuration;
using Bss.CombineDay.Data;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Models;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.CombineDay.Services;

/// <summary>One coach result as staff send it: a measure with a value, or with the notation DidntTest.</summary>
public sealed record CombineDayResultInput(string? Measure, string? Value, string? Notation);

/// <summary>
/// Staff enter a ticket's coach results (G5-C7). Everything is checked before anything is staged, so a refused save
/// stores nothing ("Fix the value in red. Nothing was saved."). The values go through B2's
/// <see cref="IAthleteValueWriter"/> with <see cref="ValueSource.Coach"/> (its same-day-replace rule: a second save of
/// a measure on the ticket's day replaces that row), and that one SaveChanges also saves the ticket, the parent's
/// in-app item and the email (01-base "One unit of work").
/// <para>
/// When every facility measure has a value or Didn't test for the ticket, a Confirmed ticket becomes Completed
/// (<c>ResultsEnteredAt/By</c>), and only then the parent gets <c>CombineDayResultsIn</c> and "Combine Day results are
/// in", once per ticket (keys <c>combine-day-results:{ticketId}</c>). A partial save leaves the ticket Confirmed and
/// tells nobody; a later save on a Completed ticket is a quiet correction.
/// </para>
/// Logs: the staff user id, the ticket id and counts; never a value, a name or an email address.
/// </summary>
public sealed class CombineDayResultsChanges(
    ICombineDayDbContext db,
    IAthletesDbContext athletesDb,
    IAthleteValueWriter writer,
    IMeasureValueService measureValues,
    CombineDayResults results,
    INotificationWriter notifications,
    IOptions<CombineDayConfiguration> options,
    TimeProvider timeProvider,
    ILogger<CombineDayResultsChanges> logger)
{
    public async Task<CombineDayRequest> SaveAsync(
        Guid staffUserId,
        Guid ticketId,
        string? measuredOn,
        IReadOnlyList<CombineDayResultInput>? inputs,
        CancellationToken ct)
    {
        var requestId = await db.CombineDayTickets.Where(x => x.Id == ticketId).Select(x => (Guid?)x.RequestId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException<CombineDayTicket>(ticketId);
        var request = await db.CombineDayRequests.Include(x => x.Tickets).SingleAsync(x => x.Id == requestId, ct);
        var ticket = request.Tickets.Single(x => x.Id == ticketId);

        if (!ticket.TakesResults)
        {
            throw new OperationException(
                "Results can be entered for a booked or completed ticket only.",
                CombineDayErrorCodes.TicketNotBooked,
                new Dictionary<string, string> { ["ticketId"] = ticket.Id.ToString("D"), ["status"] = ticket.Status.ToString() });
        }

        if (ticket.AthleteId is not { } athleteId
            || await athletesDb.Athletes.SingleOrDefaultAsync(x => x.Id == athleteId, ct) is not { } athlete)
        {
            throw new OperationException(
                "The ticket's athlete was removed.",
                CombineDayErrorCodes.AthleteRemoved,
                new Dictionary<string, string> { ["ticketId"] = ticket.Id.ToString("D") });
        }

        var facility = results.FacilityMeasures();
        var checkedInputs = CheckResults(inputs, facility);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var day = await CheckMeasuredOnAsync(measuredOn, ticket, athleteId, now, ct);

        var entered = await results.EnteredAsync(athleteId, day, ct);
        entered.UnionWith(checkedInputs.Select(x => x.Measure));
        var complete = facility.Count > 0 && facility.All(x => entered.Contains(x.Name));
        var completes = complete && ticket.Status == CombineDayTicketStatus.Confirmed;

        ticket.RecordResults(day, now);
        request.Touch(now);
        if (completes)
        {
            ticket.Complete(staffUserId, now);
            await notifications.AddAsync(
                request.ParentUserId,
                NotificationType.CombineDayResultsIn,
                [
                    new AthleteNotification(
                        athleteId,
                        CombineDayResultsEmail.ItemKey(ticket.Id),
                        new Dictionary<string, string?>
                        {
                            [NotificationDataKeys.RequestId] = request.Id.ToString("D"),
                            [NotificationDataKeys.TicketId] = ticket.Id.ToString("D"),
                            [NotificationDataKeys.MeasuredOn] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        }),
                ],
                new NotificationEmail(
                    CombineDayResultsEmail.TemplateName,
                    new CombineDayResultsEmailData(ticket.Id),
                    CombineDayResultsEmail.EmailKey(ticket.Id)),
                ct);
        }

        try
        {
            // The writer checks the values again (its own rules) and saves everything staged on the shared context.
            await writer.WriteAsync(
                athlete,
                checkedInputs.Select(x => new AthleteValueInput(x.Measure, x.Value, x.Notation, day)),
                ValueSource.Coach,
                ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (INotificationWriter.IsDuplicateKey(e))
        {
            // Another save completed this ticket at the same moment: nothing of this one was kept.
            throw new OperationException(
                "These results were saved by someone else at the same time. Reload and try again.",
                CombineDayErrorCodes.ResultsChanged,
                new Dictionary<string, string> { ["ticketId"] = ticket.Id.ToString("D") });
        }

        logger.LogInformation(
            "Combine Day staff {StaffUserId} saved {Count} results of ticket {TicketId} ({Entered} of {Needed}; {Outcome}).",
            staffUserId,
            checkedInputs.Count,
            ticket.Id,
            facility.Count(x => entered.Contains(x.Name)),
            facility.Count,
            completes ? "completed" : ticket.Status == CombineDayTicketStatus.Completed ? "correction" : "partial");
        return request;
    }

    /// <summary>
    /// 1 to N results (N facility measures), each a facility measure once, with a value that passes the measure's rules
    /// or the notation DidntTest (never both, never NotSure). The first broken rule answers
    /// <see cref="CombineDayErrorCodes.ResultsInvalid"/> with the item's index and measure.
    /// </summary>
    private List<(string Measure, string? Value, string? Notation)> CheckResults(
        IReadOnlyList<CombineDayResultInput>? inputs, IReadOnlyList<Measure> facility)
    {
        var names = string.Join(",", facility.Select(x => x.Name));
        var list = inputs ?? [];
        if (list.Count < 1 || list.Count > facility.Count)
        {
            throw ResultsError("Send one result per facility measure, at least one.", ResultsInvalidReasons.Count, new()
            {
                ["min"] = "1",
                ["max"] = facility.Count.ToString(CultureInfo.InvariantCulture),
                ["measures"] = names,
            });
        }

        var checkedInputs = new List<(string Measure, string? Value, string? Notation)>();
        for (var index = 0; index < list.Count; index++)
        {
            var input = list[index] ?? new CombineDayResultInput(null, null, null);
            var measureName = (input.Measure ?? string.Empty).Trim();
            var data = new Dictionary<string, string>
            {
                ["index"] = index.ToString(CultureInfo.InvariantCulture),
                ["measure"] = measureName.Length <= 64 ? measureName : measureName[..64],
            };

            var measure = facility.FirstOrDefault(x => x.Name == measureName);
            if (measure is null)
            {
                throw ResultsError("Results are for the facility measures only.", ResultsInvalidReasons.NotFacility,
                    new Dictionary<string, string>(data) { ["measures"] = names });
            }

            if (checkedInputs.Any(x => x.Measure == measure.Name))
            {
                throw ResultsError("A measure appears twice.", ResultsInvalidReasons.Duplicate, data);
            }

            var value = string.IsNullOrWhiteSpace(input.Value) ? null : input.Value.Trim();
            var notation = string.IsNullOrWhiteSpace(input.Notation) ? null : input.Notation.Trim();
            if (value is null && notation is null)
            {
                throw ResultsError("Send a value or Didn't test.", ResultsInvalidReasons.Missing, data);
            }

            if (value is not null && notation is not null)
            {
                throw ResultsError("Send a value or Didn't test, not both.", ResultsInvalidReasons.ValueAndNotation, data);
            }

            if (notation is not null && notation != Notations.DidntTest)
            {
                throw ResultsError("The only notation for a coach result is DidntTest.", ResultsInvalidReasons.Notation, data);
            }

            if (value is not null)
            {
                try
                {
                    measureValues.EnsureValid(measure, value);
                }
                catch (OperationException)
                {
                    // The rule's own message repeats the value; this one names only the measure.
                    throw ResultsError("The value breaks the measure's limits.", ResultsInvalidReasons.Value,
                        new Dictionary<string, string>(data)
                        {
                            ["min"] = measure.MinValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                            ["max"] = measure.MaxValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                        });
                }
            }

            checkedInputs.Add((measure.Name, value, notation));
        }

        return checkedInputs;
    }

    /// <summary>
    /// The day measured: YYYY-MM-DD; by default the ticket's results day, else its date. Once a ticket has results, every
    /// save uses that day (Locked). Not before the ticket's date, not after today in the place's time zone, and not a
    /// day another ticket of the athlete has its results on.
    /// </summary>
    private async Task<DateOnly> CheckMeasuredOnAsync(string? measuredOn, CombineDayTicket ticket, Guid athleteId, DateTime nowUtc, CancellationToken ct)
    {
        DateOnly day;
        if (string.IsNullOrWhiteSpace(measuredOn))
        {
            day = ticket.ResultsMeasuredOn ?? ticket.ScheduledOn ?? throw DayError(MeasuredOnInvalidReasons.Format, []);
        }
        else if (!DateOnly.TryParseExact(measuredOn.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            throw DayError(MeasuredOnInvalidReasons.Format, []);
        }

        if (ticket.ResultsMeasuredOn is { } locked && locked != day)
        {
            throw DayError(MeasuredOnInvalidReasons.Locked, new() { ["measuredOn"] = Iso(locked) });
        }

        if (ticket.ScheduledOn is { } earliest && day < earliest)
        {
            throw DayError(MeasuredOnInvalidReasons.BeforeVisit, new() { ["earliest"] = Iso(earliest) });
        }

        var zoneId = string.IsNullOrWhiteSpace(ticket.TimeZoneId) ? options.Value.DefaultTimeZone : ticket.TimeZoneId;
        var zone = CombineDayTimes.TryFindZone(zoneId, out var found) ? found : TimeZoneInfo.Utc;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone));
        if (day > today)
        {
            throw DayError(MeasuredOnInvalidReasons.Future, new() { ["latest"] = Iso(today) });
        }

        var taken = await db.CombineDayTickets.AnyAsync(
            x => x.AthleteId == athleteId && x.Id != ticket.Id && x.ResultsMeasuredOn == day, ct);
        if (taken)
        {
            throw DayError(MeasuredOnInvalidReasons.OtherTicket, new() { ["measuredOn"] = Iso(day) });
        }

        return day;
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static OperationException ResultsError(string message, string reason, Dictionary<string, string> data)
    {
        data["reason"] = reason;
        return CombineDayInputRules.Error(message, CombineDayErrorCodes.ResultsInvalid, "results", data);
    }

    private static OperationException DayError(string reason, Dictionary<string, string> data)
    {
        data["reason"] = reason;
        return CombineDayInputRules.Error(
            "Pick the day measured: on or after the ticket's date, not in the future.", CombineDayErrorCodes.MeasuredOnInvalid, "measuredOn", data);
    }
}
