using Bss.Athletes.Data;
using Bss.CombineDay.Emails;
using Bss.Identity.PasswordReset;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Emails;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Templates that exist only in the tests (Email/Templates) and the drafts of the designed emails (Email/Drafts).
/// The app itself registers no template in G5-C2: each later chunk registers its own and its draft moves out of
/// Email/Drafts into <see cref="AppTemplates"/> (G6-C1: <c>password-reset</c>, in Bss.Identity; G5-C3:
/// <c>measure-again</c>, in Bss.Notifications; G5-C5: <c>combine-day-requested</c>, <c>staff-combine-day-new</c> and
/// <c>staff-combine-day-changed</c>, in Bss.CombineDay; G5-C6: <c>combine-day-confirmed</c>, <c>-moved</c>, <c>-cancelled</c>
/// and <c>-reminder</c>, in Bss.CombineDay; G5-C7: <c>combine-day-results</c>, in Bss.CombineDay). No draft is left.
/// </summary>
public static class EmailTestTemplates
{
    public const string Parent = "test-parent";
    public const string Staff = "test-staff";
    public const string Account = "test-account";

    /// <summary>The drafts still in the tests, and their categories (names as the G5 and G6 scopes give them).</summary>
    public static readonly IReadOnlyDictionary<string, EmailCategory> Drafts = new Dictionary<string, EmailCategory>
    {
    };

    /// <summary>Designed emails the app registers itself (their modules own the files).</summary>
    public static readonly IReadOnlyDictionary<string, EmailCategory> AppTemplates = new Dictionary<string, EmailCategory>
    {
        [PasswordResetEmail.TemplateName] = EmailCategory.Account,
        [MeasureAgainEmail.TemplateName] = EmailCategory.MeasureAgain,
        [CombineDayRequestedEmail.TemplateName] = EmailCategory.CombineDay,
        [StaffCombineDayNewEmail.TemplateName] = EmailCategory.Staff,
        [StaffCombineDayChangedEmail.TemplateName] = EmailCategory.Staff,
        [CombineDayTicketEmails.ConfirmedTemplate] = EmailCategory.CombineDay,
        [CombineDayTicketEmails.MovedTemplate] = EmailCategory.CombineDay,
        [CombineDayTicketEmails.CancelledTemplate] = EmailCategory.CombineDay,
        [CombineDayTicketEmails.ReminderTemplate] = EmailCategory.CombineDay,
        [CombineDayResultsEmail.TemplateName] = EmailCategory.CombineDay,
    };

    /// <summary>Every designed email: the drafts and the app's own.</summary>
    public static IReadOnlyDictionary<string, EmailCategory> Designed
        => Drafts.Concat(AppTemplates).ToDictionary(x => x.Key, x => x.Value);

    public static void Register(IServiceCollection services)
    {
        var assembly = typeof(EmailTestTemplates).Assembly;
        services.AddOutboxEmail<TestParentEmailBuilder>(assembly, Parent, EmailCategory.CombineDay);
        services.AddOutboxEmail<TestStaffEmailBuilder>(assembly, Staff, EmailCategory.Staff);
        services.AddEmailTemplate(assembly, Account, EmailCategory.Account, "You get this email because a test asked for it.");
        RegisterDrafts(services);
    }

    public static void RegisterDrafts(IServiceCollection services)
    {
        var assembly = typeof(EmailTestTemplates).Assembly;
        foreach (var (name, category) in Drafts)
        {
            services.AddEmailTemplate(assembly, name, category);
        }
    }

    /// <summary>The drafts and the app's own designed templates, for a small container without the app's modules.</summary>
    public static void RegisterDesigned(IServiceCollection services)
    {
        RegisterDrafts(services);
        services.AddPasswordResetTemplate();
        services.AddMeasureAgainTemplate();
        services.AddCombineDayRequestedTemplate();
        services.AddStaffCombineDayNewTemplate();
        services.AddStaffCombineDayChangedTemplate();
        services.AddCombineDayTicketTemplates();
        services.AddCombineDayResultsTemplate();
    }
}

/// <summary>Data of a test parent email: athlete ids and a note (ids and plain values only, as in the app).</summary>
public sealed record TestParentEmailData(Guid[] AthleteIds, string Note, string Date);

/// <summary>Data of a test staff email: what it needs after a deletion (ZIP, count) and the athlete ids.</summary>
public sealed record TestStaffEmailData(string Zip, int Count, Guid[] AthleteIds);

/// <summary>
/// As a real parent template should: names come from today's rows; deleted athletes are left out; with none left the
/// email is skipped (AthleteDeleted).
/// </summary>
public sealed class TestParentEmailBuilder(IAthletesDbContext athletes) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<TestParentEmailData>();
        var names = await athletes.Athletes
            .Where(x => data.AthleteIds.Contains(x.Id) && x.ParentUserId == context.ParentUserId)
            .OrderBy(x => x.Name)
            .Select(x => x.Name)
            .ToListAsync(ct);

        if (names.Count == 0)
        {
            return EmailBuildResult.Skip(EmailSkipReasons.AthleteDeleted);
        }

        return EmailBuildResult.Send(new EmailModel()
            .Set("athletes", EmailBlocks.AndList(names))
            .Set("note", data.Note)
            .Set("date", data.Date));
    }
}

/// <summary>As a real staff template should: never skipped because an athlete is gone.</summary>
public sealed class TestStaffEmailBuilder(IAthletesDbContext athletes) : IEmailModelBuilder
{
    public async Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct)
    {
        var data = context.Data<TestStaffEmailData>();
        var names = await athletes.Athletes
            .Where(x => data.AthleteIds.Contains(x.Id))
            .OrderBy(x => x.Name)
            .Select(x => x.Name)
            .ToListAsync(ct);

        var line = names.Count == 0 ? EmailBlocks.Text("An athlete was removed from the request.") : EmailBlocks.AndList(names);
        return EmailBuildResult.Send(new EmailModel()
            .Set("athletes", line)
            .Set("zip", data.Zip)
            .Set("count", data.Count.ToString()));
    }
}
