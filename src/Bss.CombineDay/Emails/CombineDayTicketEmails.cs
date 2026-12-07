using System.Globalization;
using Bss.Athletes.Data;
using Bss.Athletes.Services;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.CombineDay.Emails;

/// <summary>
/// The parent emails of staff actions and the reminder (G5-C6; p09 option C "Emails"): templates in <c>Emails/</c>,
/// category CombineDay, so each carries the unsubscribe link. Subjects are fixed texts (no names). One email per staff
/// action (or per parent, date and place for the reminder) lists every athlete it concerns, with one ticket each
/// ("Admit one athlete", the brand-book pass). The outbox rows hold ids, dates and an enum name only; names, ages,
/// colours and the schedule are read at send time.
/// </summary>
public static class CombineDayTicketEmails
{
    public const string ConfirmedTemplate = "combine-day-confirmed";
    public const string MovedTemplate = "combine-day-moved";
    public const string CancelledTemplate = "combine-day-cancelled";
    public const string ReminderTemplate = "combine-day-reminder";

    /// <summary>The templates alone (the email previews register them without the app).</summary>
    public static IServiceCollection AddCombineDayTicketTemplates(this IServiceCollection services)
    {
        var assembly = typeof(CombineDayTicketEmails).Assembly;
        foreach (var name in new[] { ConfirmedTemplate, MovedTemplate, CancelledTemplate, ReminderTemplate })
        {
            services.AddEmailTemplate(assembly, name, EmailCategory.CombineDay);
        }

        return services;
    }

    internal static IServiceCollection AddCombineDayTicketEmails(this IServiceCollection services)
    {
        var assembly = typeof(CombineDayTicketEmails).Assembly;
        services.AddOutboxEmail<CombineDayConfirmedEmailBuilder>(assembly, ConfirmedTemplate, EmailCategory.CombineDay);
        services.AddOutboxEmail<CombineDayMovedEmailBuilder>(assembly, MovedTemplate, EmailCategory.CombineDay);
        services.AddOutboxEmail<CombineDayCancelledEmailBuilder>(assembly, CancelledTemplate, EmailCategory.CombineDay);
        services.AddOutboxEmail<CombineDayReminderEmailBuilder>(assembly, ReminderTemplate, EmailCategory.CombineDay);
        return services;
    }

    /// <summary>The email of one staff action: a new id per action, so the key is unique by construction.</summary>
    public static string ActionKey(string template, Guid actionId) => $"{template}:{actionId:D}";

    /// <summary>The in-app item of one ticket in one staff action (confirmed, moved).</summary>
    public static string ActionItemKey(string template, Guid actionId, Guid ticketId) => $"{template}:{actionId:D}:{ticketId:D}";

    /// <summary>The in-app item of a cancelled ticket (a ticket is cancelled once).</summary>
    public static string CancelledItemKey(Guid ticketId) => $"{CancelledTemplate}:{ticketId:D}";

    /// <summary>
    /// The reminder's in-app item for one ticket and one visit (date and start): once per visit, and again after a move
    /// to another date or time.
    /// </summary>
    public static string ReminderItemKey(Guid ticketId, DateOnly scheduledOn, TimeOnly startTime)
        => string.Create(CultureInfo.InvariantCulture, $"{ReminderTemplate}:{ticketId:D}:{scheduledOn:yyyy-MM-dd}T{startTime:HH\\:mm}");

    /// <summary>The reminder email of one parent's tickets for one date and place: keyed by its first ticket's visit.</summary>
    public static string ReminderEmailKey(Guid parentUserId, Guid firstTicketId, DateOnly scheduledOn, TimeOnly startTime)
        => string.Create(CultureInfo.InvariantCulture, $"{ReminderTemplate}:{parentUserId:D}:{firstTicketId:D}:{scheduledOn:yyyy-MM-dd}T{startTime:HH\\:mm}");

    /// <summary>The events every ticket lists (the facility measures).</summary>
    public const string Events = "Shuttle run · throw · kick";

    /// <summary>What to bring: placeholder copy until Leonid writes it (G5 question 2).</summary>
    public const string WhatToBring = "trainers, sports clothes and a water bottle. (PLACEHOLDER: final copy to come.)";

    /// <summary>The kind line of a staff cancellation (G5-C6).</summary>
    public static string ReasonLine(CombineDayCancelReason? reason) => reason switch
    {
        CombineDayCancelReason.NotInArea => "We can’t run Combine Day in your area yet. We’ll write when we can.",
        CombineDayCancelReason.CouldNotReach => "We tried to reach you to agree a date and couldn’t. Request again any time.",
        _ => "We had to cancel this one. Request again any time; sorry for the trouble.",
    };

    /// <summary>"Sat 13 Mar, 10:30" (with the year when it isn't <paramref name="today"/>'s), local to the place.</summary>
    public static string When(DateOnly date, TimeOnly time, DateOnly today)
        => string.Create(CultureInfo.InvariantCulture, $"{Day(date, today)}, {time:HH\\:mm}");

    /// <summary>"Sat 13 Mar" (with the year when it isn't <paramref name="today"/>'s).</summary>
    public static string Day(DateOnly date, DateOnly today)
        => date.ToString(date.Year == today.Year ? "ddd d MMM" : "ddd d MMM yyyy", CultureInfo.InvariantCulture);

    internal static EmailFragment Ticket(CombineDayTicket ticket, TicketAthlete athlete, DateOnly today, string? previousWhen = null)
    {
        var date = ticket.ScheduledOn!.Value;
        var time = ticket.StartTime!.Value;
        return EmailBlocks.Ticket(new EmailTicket(
            $"{athlete.Name}, {AgeRule.AgeYears(athlete.BirthYear, athlete.BirthMonth, today)}",
            When(date, time, today),
            ticket.PlaceName ?? string.Empty,
            ticket.PlaceAddress ?? string.Empty,
            Events,
            date.ToString("ddd", CultureInfo.InvariantCulture),
            date.Day.ToString(CultureInfo.InvariantCulture),
            date.ToString("MMM", CultureInfo.InvariantCulture),
            time.ToString("HH:mm", CultureInfo.InvariantCulture),
            athlete.Colour,
            previousWhen is null ? "Admit one athlete" : "Admit one athlete · new date",
            previousWhen));
    }
}

/// <summary>The outbox data of <c>combine-day-confirmed</c>: the request and the tickets confirmed by one staff action.</summary>
public sealed record CombineDayConfirmedEmailData(Guid RequestId, Guid[] TicketIds);

/// <summary>The outbox data of <c>combine-day-moved</c>: each moved ticket with the date and time it had (struck through).</summary>
public sealed record CombineDayMovedEmailData(Guid RequestId, CombineDayMovedTicket[] Tickets);

/// <param name="PreviousStartTime">"10:30".</param>
public sealed record CombineDayMovedTicket(Guid TicketId, DateOnly? PreviousScheduledOn, string? PreviousStartTime);

/// <summary>The outbox data of <c>combine-day-cancelled</c>: the tickets and the staff reason (an enum name).</summary>
public sealed record CombineDayCancelledEmailData(Guid RequestId, Guid[] TicketIds, string Reason);

/// <summary>The outbox data of <c>combine-day-reminder</c>: one parent's tickets for one date and place.</summary>
public sealed record CombineDayReminderEmailData(Guid[] TicketIds, DateOnly ScheduledOn);

/// <summary>Why a Combine Day ticket email was not sent: its tickets are no longer what the email announces.</summary>
public static class CombineDayTicketSkipReasons
{
    /// <summary>
    /// Every ticket of the email was cancelled, moved to another date or completed before it went out (or, for "results
    /// are in", is not Completed).
    /// </summary>
    public const string TicketChanged = "TicketChanged";
}

/// <summary>What a ticket email shows of an athlete.</summary>
internal sealed record TicketAthlete(Guid Id, string Name, int BirthYear, int BirthMonth, string Colour, string Gender);

/// <summary>A ticket of the parent's with its athlete (null once deleted).</summary>
internal sealed record ParentTicket(CombineDayTicket Ticket, TicketAthlete? Athlete);

internal static class ParentTickets
{
    /// <summary>
    /// The tickets with these ids whose request belongs to the parent, in the order they were added, each with its athlete
    /// (null once deleted).
    /// </summary>
    public static async Task<List<ParentTicket>> LoadAsync(
        ICombineDayDbContext db,
        IAthletesDbContext athletes,
        Guid? parentUserId,
        IReadOnlyCollection<Guid> ticketIds,
        CancellationToken ct)
    {
        var ids = ticketIds.ToList();
        var tickets = await db.CombineDayTickets
            .AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Join(db.CombineDayRequests.Where(r => r.ParentUserId == parentUserId), t => t.RequestId, r => r.Id, (t, r) => t)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .ToListAsync(ct);

        var athleteIds = tickets.Where(x => x.AthleteId != null).Select(x => x.AthleteId!.Value).ToList();
        var found = await athletes.Athletes
            .AsNoTracking()
            .Where(x => athleteIds.Contains(x.Id) && x.ParentUserId == parentUserId)
            .Select(x => new TicketAthlete(x.Id, x.Name, x.BirthYear, x.BirthMonth, x.Colour, x.Gender))
            .ToDictionaryAsync(x => x.Id, ct);

        return tickets
            .Select(t => new ParentTicket(t, t.AthleteId is { } id && found.TryGetValue(id, out var a) ? a : null))
            .ToList();
    }

    /// <summary>
    /// The skip rules of the ticket emails, in order: no ticket left → RequestDeleted; every athlete gone →
    /// AthleteDeleted; none still as announced → TicketChanged; else null (send the ones still as announced).
    /// </summary>
    public static string? SkipReason(IReadOnlyCollection<ParentTicket> tickets, IReadOnlyCollection<ParentTicket> asAnnounced)
    {
        if (tickets.Count == 0)
        {
            return CombineDaySkipReasons.RequestDeleted;
        }

        if (tickets.All(x => x.Athlete is null))
        {
            return EmailSkipReasons.AthleteDeleted;
        }

        return asAnnounced.Any(x => x.Athlete is not null) ? null : CombineDayTicketSkipReasons.TicketChanged;
    }

    public static bool IsBooked(CombineDayTicket ticket)
        => ticket.Status == CombineDayTicketStatus.Confirmed && ticket.ScheduledOn != null && ticket.StartTime != null;
}

/// <summary>"Your Combine Day is confirmed": one ticket per athlete still confirmed, what to bring, "See your tickets".</summary>
internal sealed class CombineDayConfirmedEmailBuilder(ICombineDayDbContext db, IAthletesDbContext athletes, TimeProvider timeProvider)
    : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayConfirmedEmailData>();
        var tickets = await ParentTickets.LoadAsync(db, athletes, context.ParentUserId, data.TicketIds, ct);
        var booked = tickets.Where(x => ParentTickets.IsBooked(x.Ticket)).ToList();
        if (ParentTickets.SkipReason(tickets, booked) is { } skip)
        {
            return EmailBuildResult.Skip(skip);
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return EmailBuildResult.Send(new EmailModel()
            .Set("tickets", EmailBlocks.Join(booked.Where(x => x.Athlete is not null)
                .Select(x => CombineDayTicketEmails.Ticket(x.Ticket, x.Athlete!, today))))
            .Set("whatToBring", CombineDayTicketEmails.WhatToBring));
    }
}

/// <summary>"Your Combine Day has a new date": the athletes, and each ticket with its old date struck through.</summary>
internal sealed class CombineDayMovedEmailBuilder(ICombineDayDbContext db, IAthletesDbContext athletes, TimeProvider timeProvider)
    : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayMovedEmailData>();
        var previous = data.Tickets.ToDictionary(x => x.TicketId);
        var tickets = await ParentTickets.LoadAsync(db, athletes, context.ParentUserId, previous.Keys, ct);
        var booked = tickets.Where(x => ParentTickets.IsBooked(x.Ticket)).ToList();
        if (ParentTickets.SkipReason(tickets, booked) is { } skip)
        {
            return EmailBuildResult.Skip(skip);
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var shown = booked.Where(x => x.Athlete is not null).ToList();
        return EmailBuildResult.Send(new EmailModel()
            .Set("athletes", EmailBlocks.AndList(shown.Select(x => x.Athlete!.Name), bold: false))
            .Set("tickets", EmailBlocks.Join(shown.Select(x =>
                CombineDayTicketEmails.Ticket(x.Ticket, x.Athlete!, today, PreviousWhen(previous[x.Ticket.Id], today))))));
    }

    private static string? PreviousWhen(CombineDayMovedTicket moved, DateOnly today)
    {
        if (moved.PreviousScheduledOn is not { } date)
        {
            return null;
        }

        return TimeOnly.TryParseExact(moved.PreviousStartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? CombineDayTicketEmails.When(date, time, today)
            : CombineDayTicketEmails.Day(date, today);
    }
}

/// <summary>"Your Combine Day was cancelled": the athletes and the staff reason's kind line; "Request again".</summary>
internal sealed class CombineDayCancelledEmailBuilder(ICombineDayDbContext db, IAthletesDbContext athletes) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayCancelledEmailData>();
        var tickets = await ParentTickets.LoadAsync(db, athletes, context.ParentUserId, data.TicketIds, ct);
        if (ParentTickets.SkipReason(tickets, tickets) is { } skip)
        {
            return EmailBuildResult.Skip(skip);
        }

        var reason = Enum.TryParse<CombineDayCancelReason>(data.Reason, out var parsed) ? parsed : (CombineDayCancelReason?)null;
        return EmailBuildResult.Send(new EmailModel()
            .Set("athletes", EmailBlocks.AndList(tickets.Where(x => x.Athlete is not null).Select(x => x.Athlete!.Name), bold: false))
            .Set("reasonLine", CombineDayTicketEmails.ReasonLine(reason)));
    }
}

/// <summary>
/// "Combine Day is tomorrow": the date, the earliest start and the place, then one ticket per athlete still confirmed
/// for that date.
/// </summary>
internal sealed class CombineDayReminderEmailBuilder(ICombineDayDbContext db, IAthletesDbContext athletes, TimeProvider timeProvider)
    : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<CombineDayReminderEmailData>();
        var tickets = await ParentTickets.LoadAsync(db, athletes, context.ParentUserId, data.TicketIds, ct);
        var booked = tickets.Where(x => ParentTickets.IsBooked(x.Ticket) && x.Ticket.ScheduledOn == data.ScheduledOn).ToList();
        if (ParentTickets.SkipReason(tickets, booked) is { } skip)
        {
            return EmailBuildResult.Skip(skip);
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var shown = booked.Where(x => x.Athlete is not null).OrderBy(x => x.Ticket.StartTime).ThenBy(x => x.Ticket.CreatedAt).ToList();
        var first = shown[0].Ticket;
        var when = CombineDayTicketEmails.When(first.ScheduledOn!.Value, first.StartTime!.Value, today);
        if (shown.Any(x => x.Ticket.StartTime != first.StartTime))
        {
            when = $"{CombineDayTicketEmails.Day(first.ScheduledOn!.Value, today)}, from {first.StartTime!.Value.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        }

        return EmailBuildResult.Send(new EmailModel()
            .Set("when", when)
            .Set("placeName", first.PlaceName ?? string.Empty)
            .Set("placeAddress", first.PlaceAddress ?? string.Empty)
            .Set("tickets", EmailBlocks.Join(shown.Select(x => CombineDayTicketEmails.Ticket(x.Ticket, x.Athlete!, today))))
            .Set("whatToBring", CombineDayTicketEmails.WhatToBring));
    }
}
