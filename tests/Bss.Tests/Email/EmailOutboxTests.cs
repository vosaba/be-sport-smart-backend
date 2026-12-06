using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Data;
using Bss.Notifications.Jobs;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Email;

/// <summary>
/// G5-C2 item 4: the outbox. Rows are saved with the change that causes them; the dispatcher sends each once (also
/// with parallel runs), applies the template's skip rules, the parent's setting and the guard; dedupe never breaks a
/// business change.
/// </summary>
[Collection(CapturedEmailCollection.Name)]
public class EmailOutboxTests(CapturedEmailAppFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetEmailAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static string Key() => $"test:{Guid.NewGuid()}";

    private Task<Guid> QueueParentAsync(Guid parent, params Guid[] athletes)
        => factory.QueueAsync(x => x.AddForParent(parent, EmailTestTemplates.Parent, new TestParentEmailData(athletes, "note", "7 Dec"), Key()));

    private async Task<(Guid Parent, Guid Leo, Guid Mia)> FamilyAsync(string? email = null)
    {
        var parent = await factory.CreateParentAsync(email ?? $"p-{Guid.NewGuid():N}@parker.test");
        return (parent, await factory.CreateAthleteAsync(parent, "Leo"), await factory.CreateAthleteAsync(parent, "Mia"));
    }

    [Fact]
    public async Task A_pending_row_is_sent_once_even_with_two_parallel_runs()
    {
        var (parent, leo, _) = await FamilyAsync();
        var id = await QueueParentAsync(parent, leo);
        factory.Transport.Delay = TimeSpan.FromMilliseconds(700);

        var runs = await Task.WhenAll(Task.Run(factory.DispatchAsync), Task.Run(factory.DispatchAsync));

        runs.Sum().ShouldBe(1);
        factory.Transport.Sent.Count.ShouldBe(1);
        var row = await factory.GetOutboxItemAsync(id);
        row.Status.ShouldBe(EmailOutboxStatus.Sent);
        row.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task Parallel_runs_share_a_backlog_and_send_each_row_once()
    {
        var (parent, leo, _) = await FamilyAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 30; i++)
        {
            ids.Add(await QueueParentAsync(parent, leo));
        }

        factory.Transport.Delay = TimeSpan.FromMilliseconds(20);
        var runs = await Task.WhenAll(Task.Run(factory.DispatchAsync), Task.Run(factory.DispatchAsync), Task.Run(factory.DispatchAsync));

        runs.Sum().ShouldBe(30);
        factory.Transport.Sent.Count.ShouldBe(30);
        foreach (var id in ids)
        {
            (await factory.GetOutboxItemAsync(id)).Attempts.ShouldBe(1);
        }
    }

    [Fact]
    public async Task One_run_sends_at_most_the_batch_size()
    {
        var (parent, leo, _) = await FamilyAsync();
        for (var i = 0; i < 23; i++)
        {
            await QueueParentAsync(parent, leo);
        }

        (await factory.DispatchAsync()).ShouldBe(20);
        (await factory.DispatchAsync()).ShouldBe(3);
        (await factory.DispatchAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_parent_email_about_two_athletes_with_one_deleted_names_the_other()
    {
        var (parent, leo, mia) = await FamilyAsync();
        var id = await QueueParentAsync(parent, leo, mia);
        await factory.DeleteAthleteAsync(leo);

        await factory.DispatchAsync();

        (await factory.GetOutboxItemAsync(id)).Status.ShouldBe(EmailOutboxStatus.Sent);
        var email = factory.Transport.Sent.ShouldHaveSingleItem();
        email.Html.ShouldContain("<b>Mia</b>");
        email.Html.ShouldNotContain("Leo");
        email.Subject.ShouldNotContain("Mia");
    }

    [Fact]
    public async Task A_parent_email_whose_athletes_are_all_deleted_is_skipped()
    {
        var (parent, leo, mia) = await FamilyAsync();
        var id = await QueueParentAsync(parent, leo, mia);
        await factory.DeleteAthleteAsync(leo);
        await factory.DeleteAthleteAsync(mia);

        await factory.DispatchAsync();

        var row = await factory.GetOutboxItemAsync(id);
        row.Status.ShouldBe(EmailOutboxStatus.Skipped);
        row.SkipReason.ShouldBe(EmailSkipReasons.AthleteDeleted);
        factory.Transport.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_staff_email_about_a_deleted_athlete_is_sent_to_the_admin_address_without_unsubscribe()
    {
        var (_, leo, _) = await FamilyAsync();
        var id = await factory.QueueAsync(x => x.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("12345", 1, [leo]), Key()));
        await factory.DeleteAthleteAsync(leo);

        await factory.DispatchAsync();

        (await factory.GetOutboxItemAsync(id)).Status.ShouldBe(EmailOutboxStatus.Sent);
        var email = factory.Transport.Sent.ShouldHaveSingleItem();
        email.To.ShouldBe(EmailAppFactory.StaffAddress);
        email.Category.ShouldBe(EmailCategory.Staff);
        email.Subject.ShouldBe("Test staff email · ZIP 12345 · 1 athletes");
        email.Html.ShouldContain("An athlete was removed from the request.");
        email.Html.ShouldNotContain("/unsubscribe");
    }

    [Fact]
    public async Task A_parent_email_carries_an_unsubscribe_link_for_its_category_and_parent()
    {
        var (parent, leo, _) = await FamilyAsync();
        await QueueParentAsync(parent, leo);

        await factory.DispatchAsync();

        var email = factory.Transport.Sent.ShouldHaveSingleItem();
        var prefix = EmailAppFactory.BaseUrl + "/unsubscribe#t=";
        var start = email.Html.IndexOf(prefix, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0);
        var token = email.Html[(start + prefix.Length)..].Split('"')[0];

        var links = factory.Services.GetRequiredService<IUnsubscribeLinks>();
        links.TryReadToken(token, out var who, out var category).ShouldBeTrue();
        who.ShouldBe(parent);
        category.ShouldBe(EmailCategory.CombineDay);
        email.Text.ShouldContain(prefix + token);
    }

    [Fact]
    public async Task A_blocked_address_ends_Skipped_NotAllowed()
    {
        var (parent, leo, _) = await FamilyAsync("real.person@gmail.com");
        var id = await QueueParentAsync(parent, leo);

        await factory.DispatchAsync();

        var row = await factory.GetOutboxItemAsync(id);
        row.Status.ShouldBe(EmailOutboxStatus.Skipped);
        row.SkipReason.ShouldBe(EmailSkipReasons.NotAllowed);
        factory.Transport.Sent.ShouldBeEmpty();
        factory.Logs.Lines.ShouldNotContain(x => x.Contains("real.person"));
    }

    [Fact]
    public async Task A_parent_without_an_address_or_whose_account_is_gone_ends_Skipped_NoEmail()
    {
        var noAddress = await factory.CreateParentAsync(null);
        var first = await QueueParentAsync(noAddress, await factory.CreateAthleteAsync(noAddress, "Ava"));

        var (gone, leo, _) = await FamilyAsync();
        var second = await QueueParentAsync(gone, leo);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Bss.Identity.Models.ApplicationUser>>();
            (await users.DeleteAsync((await users.FindByIdAsync(gone.ToString()))!)).Succeeded.ShouldBeTrue();
        }

        await factory.DispatchAsync();

        (await factory.GetOutboxItemAsync(first)).SkipReason.ShouldBe(EmailSkipReasons.NoEmail);
        (await factory.GetOutboxItemAsync(second)).SkipReason.ShouldBe(EmailSkipReasons.NoEmail);
        factory.Transport.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_category_turned_off_after_queueing_ends_Skipped_PreferenceOff_but_staff_emails_still_go()
    {
        var (parent, leo, _) = await FamilyAsync();
        var id = await QueueParentAsync(parent, leo);
        var staff = await factory.QueueAsync(x => x.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, [leo]), Key()));
        factory.Preferences.Off[(parent, EmailCategory.CombineDay)] = true;

        await factory.DispatchAsync();

        (await factory.GetOutboxItemAsync(id)).SkipReason.ShouldBe(EmailSkipReasons.PreferenceOff);
        (await factory.GetOutboxItemAsync(staff)).Status.ShouldBe(EmailOutboxStatus.Sent);
        factory.Transport.Sent.ShouldHaveSingleItem().To.ShouldBe(EmailAppFactory.StaffAddress);
    }

    [Fact]
    public async Task Nothing_is_saved_until_the_caller_saves_and_the_row_saves_with_the_change()
    {
        var parent = await factory.CreateParentAsync($"p-{Guid.NewGuid():N}@parker.test");
        var key = Key();

        using (var scope = factory.Services.CreateScope())
        {
            var athletes = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IEmailOutbox>();
            athletes.Push(new Athlete(parent, new AthleteProfile("Ava", 2017, 1, "Female", "green", []), "test", DateTime.UtcNow));
            outbox.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key).ShouldNotBeNull();
            (await outbox.ExistsAsync(key, default)).ShouldBeFalse(); // staged, not saved
        }

        using (var scope = factory.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IEmailOutbox>().ExistsAsync(key, default)).ShouldBeFalse();
            (await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.AnyAsync(x => x.ParentUserId == parent)).ShouldBeFalse();

            var athletes = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
            athletes.Push(new Athlete(parent, new AthleteProfile("Ava", 2017, 1, "Female", "green", []), "test", DateTime.UtcNow));
            scope.ServiceProvider.GetRequiredService<IEmailOutbox>().AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key);

            // One SaveChanges, through the athletes' interface, saves the outbox row too: one unit of work.
            await athletes.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IEmailOutbox>().ExistsAsync(key, default)).ShouldBeTrue();
            (await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.CountAsync(x => x.ParentUserId == parent)).ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_duplicate_key_fails_the_whole_save_so_request_keys_must_be_unique_by_construction()
    {
        var parent = await factory.CreateParentAsync($"p-{Guid.NewGuid():N}@parker.test");
        var key = Key();
        await factory.QueueAsync(x => x.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key));

        using var scope = factory.Services.CreateScope();
        var athletes = scope.ServiceProvider.GetRequiredService<IAthletesDbContext>();
        athletes.Push(new Athlete(parent, new AthleteProfile("Ava", 2017, 1, "Female", "green", []), "test", DateTime.UtcNow));
        scope.ServiceProvider.GetRequiredService<IEmailOutbox>().AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key);

        var error = await Should.ThrowAsync<DbUpdateException>(() => athletes.SaveChangesAsync());

        IEmailOutbox.IsDuplicateKey(error).ShouldBeTrue();
        using var check = factory.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.AnyAsync(x => x.ParentUserId == parent)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_job_retry_that_meets_an_existing_key_does_nothing()
    {
        var key = Key();

        async Task<bool> JobRunAsync()
        {
            using var scope = factory.Services.CreateScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IEmailOutbox>();
            if (await outbox.ExistsAsync(key, default))
            {
                return false;
            }

            outbox.AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key);
            await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
            return true;
        }

        (await JobRunAsync()).ShouldBeTrue();
        (await JobRunAsync()).ShouldBeFalse();

        // Two runs racing past the check: the loser's save fails on the key, which the job treats as "already done".
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();
        var raceKey = Key();
        first.ServiceProvider.GetRequiredService<IEmailOutbox>().AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), raceKey);
        second.ServiceProvider.GetRequiredService<IEmailOutbox>().AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), raceKey);
        await first.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        var error = await Should.ThrowAsync<DbUpdateException>(() => second.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync());
        IEmailOutbox.IsDuplicateKey(error).ShouldBeTrue();

        using var count = factory.Services.CreateScope();
        (await count.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems.CountAsync(x => x.DedupKey == key || x.DedupKey == raceKey)).ShouldBe(2);
    }

    [Fact]
    public async Task While_the_dev_seed_runs_nothing_is_queued()
    {
        var key = Key();
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<NotificationSuppression>().Suppressed = true;
            scope.ServiceProvider.GetRequiredService<IEmailOutbox>()
                .AddForStaff(EmailTestTemplates.Staff, new TestStaffEmailData("1", 1, []), key).ShouldBeNull();
            await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().SaveChangesAsync();
        }

        using var check = factory.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<IEmailOutbox>().ExistsAsync(key, default)).ShouldBeFalse();
    }

    [Fact]
    public void The_outbox_refuses_personal_data_and_templates_of_the_wrong_kind()
    {
        using var scope = factory.Services.CreateScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IEmailOutbox>();
        var parent = Guid.NewGuid();

        Should.Throw<ArgumentException>(() => outbox.AddForStaff(EmailTestTemplates.Staff, new { zip = "1", parent = "dana@parker.test" }, Key()))
            .Message.ShouldNotContain("dana");
        Should.Throw<ArgumentException>(() => outbox.AddForStaff(EmailTestTemplates.Staff, new { nested = new[] { new { e = "x@y.test" } } }, Key()));
        Should.Throw<ArgumentException>(() => outbox.AddForStaff(EmailTestTemplates.Staff, new { zip = "1" }, "reset:dana@parker.test"));
        Should.Throw<ArgumentException>(() => outbox.AddForStaff(EmailTestTemplates.Staff, new { zip = "1" }, ""));
        Should.Throw<ArgumentException>(() => outbox.AddForStaff("no-such-template", new { zip = "1" }, Key()));
        Should.Throw<ArgumentException>(() => outbox.AddForStaff(EmailTestTemplates.Parent, new { zip = "1" }, Key()));
        Should.Throw<ArgumentException>(() => outbox.AddForParent(parent, EmailTestTemplates.Staff, new { zip = "1" }, Key()));
        Should.Throw<ArgumentException>(() => outbox.AddForParent(parent, EmailTestTemplates.Account, new { zip = "1" }, Key()));
        Should.Throw<ArgumentException>(() => outbox.AddForParent(Guid.Empty, EmailTestTemplates.Parent, new { zip = "1" }, Key()));
    }

    [Fact]
    public async Task A_failure_keeps_no_message_text_and_logs_no_address()
    {
        var (parent, leo, _) = await FamilyAsync("dana.secret@parker.test");
        var id = await QueueParentAsync(parent, leo);
        factory.Transport.Fail = _ => new InvalidOperationException("boom for dana.secret@parker.test");

        await factory.DispatchAsync();

        var row = await factory.GetOutboxItemAsync(id);
        row.Status.ShouldBe(EmailOutboxStatus.Pending);
        row.LastError.ShouldBe(nameof(InvalidOperationException));
        factory.Logs.Lines.ShouldContain(x => x.Contains(id.ToString()));
        factory.Logs.Lines.ShouldNotContain(x => x.Contains("dana.secret") || x.Contains("boom"));
    }

    [Fact]
    public async Task The_durable_job_runs_the_dispatcher()
    {
        var (parent, leo, _) = await FamilyAsync();
        var id = await QueueParentAsync(parent, leo);

        await factory.Jobs.RunAsync(typeof(EmailDispatchJob));

        factory.Jobs.Failures.ShouldBeEmpty();
        (await factory.GetOutboxItemAsync(id)).Status.ShouldBe(EmailOutboxStatus.Sent);
    }

    [Fact]
    public async Task Cleanup_deletes_finished_rows_older_than_30_days_only()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var (parent, leo, _) = await FamilyAsync();

        Guid oldSent, recentSent, oldPending;
        using (factory.Clock.Set(now.AddDays(-31)))
        {
            oldSent = await QueueParentAsync(parent, leo);
            await factory.DispatchAsync();
            oldPending = await QueueParentAsync(parent, leo);
        }

        using (factory.Clock.Set(now.AddDays(-29)))
        {
            recentSent = await QueueParentAsync(parent, leo);
            await factory.DispatchAsync(); // sends oldPending too; it is made Pending again below
        }

        await factory.ExecuteSqlAsync($"UPDATE \"EmailOutboxItems\" SET \"Status\" = 'Pending', \"SentAt\" = NULL, \"FinishedAt\" = NULL WHERE \"Id\" = '{oldPending}'");

        using (factory.Clock.Set(now))
        {
            await factory.Jobs.RunAsync(typeof(EmailOutboxCleanupJob));
        }

        factory.Jobs.Failures.ShouldBeEmpty();
        using var scope = factory.Services.CreateScope();
        var ids = await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems.Select(x => x.Id).ToListAsync();
        ids.ShouldNotContain(oldSent);
        ids.ShouldContain(recentSent);
        ids.ShouldContain(oldPending);
    }
}
