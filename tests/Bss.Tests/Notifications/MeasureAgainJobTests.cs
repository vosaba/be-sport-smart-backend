using System.Text.RegularExpressions;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Jobs.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Emails;
using Bss.Notifications.Jobs;
using Bss.Notifications.Models;
using Bss.Notifications.Services;
using Bss.Tests.Infrastructure;
using Bss.UserValues.Data;
using Bss.UserValues.Models;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Notifications;

/// <summary>
/// G5-C3 "time to measure again": <see cref="MeasureAgainJob"/> with a fixed clock (dates in the past, so the
/// dispatcher, which runs on the same clock afterwards, finds the queued emails due). Every assertion is about the
/// test's own parents: the job scans every athlete in the shared test database.
/// </summary>
[Collection(NotificationsCollection.Name)]
public partial class MeasureAgainJobTests(NotificationsAppFactory factory)
{
    private const string Settings = "notifications/updateNotificationPreferences";

    /// <summary>A fixed "today" for the job (noon UTC), in the past.</summary>
    private static readonly DateOnly Day0 = new(2026, 6, 1);

    private async Task<(TestParent Parent, Guid UserId)> ParentAsync(bool email = false, bool inApp = true)
    {
        var (parent, userId) = await factory.NewParentAsync();
        if (email || !inApp)
        {
            await parent.Client.CallForJsonAsync(Settings, new { measureAgain = new { inApp, email } });
        }

        return (parent, userId);
    }

    private async Task<List<EmailOutboxItem>> MeasureAgainEmailsAsync(Guid userId)
        => (await factory.OutboxOfAsync(userId)).Where(x => x.Template == MeasureAgainEmail.TemplateName).ToList();

    /// <summary>Sends every due email, the day after <see cref="Day0"/> (so whatever the job queued on Day0 is due).</summary>
    private async Task DispatchAllAsync()
    {
        using var _ = factory.Clock.Set(Day0.AddDays(1));
        while (await factory.DispatchAsync() > 0)
        {
        }
    }

    private static Guid[] EmailAthletes(EmailOutboxItem item)
        => JObject.Parse(item.Data)["athletes"]!.Select(x => (Guid)x["athleteId"]!).ToArray();

    [Fact]
    public async Task Due_at_exactly_90_days_not_at_89()
    {
        var (_, userId) = await ParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var heightOn = Day0.AddDays(-89);
        await factory.AddValueAsync(ava, C.Height, heightOn);

        await factory.RunMeasureAgainAsync(Day0);
        (await factory.NotificationsOfAsync(userId)).ShouldBeEmpty();

        await factory.RunMeasureAgainAsync(Day0.AddDays(1));
        var item = (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem();
        item.AthleteId.ShouldBe(ava);
        item.Type.ShouldBe(NotificationType.MeasureAgain);
        item.Category.ShouldBe(NotificationCategory.MeasureAgain);
        item.DedupKey.ShouldBe($"measure-again:{ava:D}:{heightOn:yyyy-MM-dd}");
        var data = JObject.Parse(item.Data);
        ((string?)data["lastMeasuredOn"]).ShouldBe(heightOn.ToString("yyyy-MM-dd"));
        ((string?)data["dueOn"]).ShouldBe(Day0.AddDays(1).ToString("yyyy-MM-dd"));
        data.Properties().Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_second_run_creates_nothing_and_a_newer_height_that_ages_again_creates_a_new_item()
    {
        var (_, userId) = await ParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-120));

        await factory.RunMeasureAgainAsync(Day0);
        await factory.RunMeasureAgainAsync(Day0);
        await factory.RunMeasureAgainAsync(Day0.AddDays(30));
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(1);

        // A new height: not due until it is 90 days old.
        var newer = Day0.AddDays(10);
        await factory.AddValueAsync(ava, C.Height, newer);
        await factory.RunMeasureAgainAsync(newer.AddDays(89));
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(1);

        await factory.RunMeasureAgainAsync(newer.AddDays(90));
        var items = await factory.NotificationsOfAsync(userId);
        items.Count.ShouldBe(2);
        items[1].DedupKey.ShouldBe($"measure-again:{ava:D}:{newer:yyyy-MM-dd}");
    }

    [Fact]
    public async Task A_notation_never_counts_and_an_athlete_without_a_height_gets_nothing()
    {
        var (_, userId) = await ParentAsync();
        var onlyNotation = await factory.AddAthleteAsync(userId, "Zyxw");
        await factory.AddValueAsync(onlyNotation, C.Height, Day0.AddDays(-200), value: null, notation: "NotSure");
        var noHeight = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(noHeight, C.Weight, Day0.AddDays(-200), value: "40");

        // A newer "Didn't test" height doesn't reset the clock of the last real height.
        var withNotation = await factory.AddAthleteAsync(userId, "Mia");
        var realHeightOn = Day0.AddDays(-100);
        await factory.AddValueAsync(withNotation, C.Height, realHeightOn);
        await factory.AddValueAsync(withNotation, C.Height, Day0.AddDays(-5), value: null, notation: "DidntTest");

        await factory.RunMeasureAgainAsync(Day0);

        var item = (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem();
        item.AthleteId.ShouldBe(withNotation);
        item.DedupKey.ShouldEndWith(realHeightOn.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task With_the_email_off_by_default_only_the_in_app_item_is_written()
    {
        var (_, userId) = await ParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-95));

        await factory.RunMeasureAgainAsync(Day0);

        (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem();
        (await factory.OutboxOfAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task In_app_off_and_email_on_one_email_per_due_height_not_one_a_day()
    {
        var (parent, userId) = await ParentAsync(email: true, inApp: false);
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-95));

        await factory.RunMeasureAgainAsync(Day0);
        var email = (await MeasureAgainEmailsAsync(userId)).ShouldHaveSingleItem();
        EmailAthletes(email).ShouldBe([ava]);
        email.Category.ShouldBe(EmailCategory.MeasureAgain);

        // The row exists (the dedupe anchor), hidden from the panel.
        (await factory.NotificationsOfAsync(userId)).ShouldHaveSingleItem();
        ((JArray)(await parent.Client.CallForJsonAsync("notifications/getNotifications"))!["items"]!).ShouldBeEmpty();

        await factory.RunMeasureAgainAsync(Day0.AddDays(1));
        await factory.RunMeasureAgainAsync(Day0.AddDays(2));
        (await MeasureAgainEmailsAsync(userId)).Count.ShouldBe(1);

        var newer = Day0.AddDays(5);
        await factory.AddValueAsync(ava, C.Height, newer);
        await factory.RunMeasureAgainAsync(newer.AddDays(90));
        (await MeasureAgainEmailsAsync(userId)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Two_due_athletes_of_one_parent_get_one_email_naming_both_and_a_third_a_week_later_gets_its_own()
    {
        var (_, userId) = await ParentAsync(email: true);
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var leo = await factory.AddAthleteAsync(userId, "Leo");
        var mia = await factory.AddAthleteAsync(userId, "Mia");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-100));
        await factory.AddValueAsync(leo, C.Height, Day0.AddDays(-90));
        await factory.AddValueAsync(mia, C.Height, Day0.AddDays(-83));

        await factory.RunMeasureAgainAsync(Day0);
        var first = (await MeasureAgainEmailsAsync(userId)).ShouldHaveSingleItem();
        EmailAthletes(first).ShouldBe([ava, leo], ignoreOrder: true);
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(2);

        await factory.RunMeasureAgainAsync(Day0.AddDays(7));
        var emails = await MeasureAgainEmailsAsync(userId);
        emails.Count.ShouldBe(2);
        EmailAthletes(emails.Single(x => x.Id != first.Id)).ShouldBe([mia]);
        (await factory.NotificationsOfAsync(userId)).Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_email_has_no_name_in_the_subject_names_in_the_body_links_by_id_and_a_MeasureAgain_unsubscribe_link()
    {
        var (parent, userId) = await ParentAsync(email: true);
        var zyxw = await factory.AddAthleteAsync(userId, "Zyxw");
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(zyxw, C.Height, new DateOnly(2026, 2, 20));
        await factory.AddValueAsync(ava, C.Height, new DateOnly(2025, 12, 30));

        await factory.RunMeasureAgainAsync(Day0);
        await DispatchAllAsync();

        var message = factory.Transport.Sent.Single(x => x.To == parent.Email);
        message.Template.ShouldBe(MeasureAgainEmail.TemplateName);
        message.Subject.ShouldBe("Time for a new measurement");
        message.Subject.ShouldNotContain("Zyxw");
        message.Subject.ShouldNotContain("Ava");

        foreach (var body in new[] { message.Html, message.Text })
        {
            body.ShouldContain("Zyxw");
            body.ShouldContain("Ava");
            body.ShouldContain($"{EmailAppFactory.BaseUrl}/scorecard?a={zyxw:D}");
            body.ShouldContain($"{EmailAppFactory.BaseUrl}/scorecard?a={ava:D}");
        }

        message.Text.ShouldContain("It’s been a while since Zyxw’s last height (20 Feb). Kids grow; the card should too.");
        message.Text.ShouldContain("It’s been a while since Ava’s last height (30 Dec 2025).");

        // Every link carries ids only, never a name.
        foreach (Match link in LinkPattern().Matches(message.Html))
        {
            link.Value.ShouldNotContain("Zyxw");
            link.Value.ShouldNotContain("Ava");
        }

        var token = UnsubscribeToken().Match(message.Text).Groups[1].Value;
        token.ShouldNotBeEmpty();
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IUnsubscribeLinks>().TryReadToken(token, out var who, out var category).ShouldBeTrue();
        who.ShouldBe(userId);
        category.ShouldBe(EmailCategory.MeasureAgain);
        message.Text.ShouldContain("/family#notifications");
    }

    [Fact]
    public async Task A_deleted_athlete_is_left_out_of_the_email_and_with_none_left_it_is_skipped()
    {
        var (parent, userId) = await ParentAsync(email: true);
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-95));
        await factory.RunMeasureAgainAsync(Day0);
        var email = (await MeasureAgainEmailsAsync(userId)).ShouldHaveSingleItem();

        await factory.DeleteAthleteAsync(ava);
        await DispatchAllAsync();

        var after = await factory.GetOutboxItemAsync(email.Id);
        after.Status.ShouldBe(EmailOutboxStatus.Skipped);
        after.SkipReason.ShouldBe(EmailSkipReasons.AthleteDeleted);
        factory.Transport.Sent.ShouldNotContain(x => x.To == parent.Email);
    }

    [Fact]
    public async Task An_email_turned_off_after_it_was_queued_is_skipped_at_send_time()
    {
        var (parent, userId) = await ParentAsync(email: true);
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-95));
        await factory.RunMeasureAgainAsync(Day0);
        var email = (await MeasureAgainEmailsAsync(userId)).ShouldHaveSingleItem();

        await parent.Client.CallForJsonAsync(Settings, new { measureAgain = new { email = false } });
        await DispatchAllAsync();

        (await factory.GetOutboxItemAsync(email.Id)).SkipReason.ShouldBe(EmailSkipReasons.PreferenceOff);
    }

    [Fact]
    public async Task The_scan_only_reaches_parents_who_have_athletes_and_only_their_own()
    {
        // A parent without athletes but with an old legacy height (the copied production users have only these).
        var (_, legacyParent) = await factory.NewParentAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var legacy = scope.ServiceProvider.GetRequiredService<IUserValuesDbContext>();
            legacy.Push(new UserMeasureValue(legacyParent, C.Height, "150"));
            await legacy.SaveChangesAsync();
        }

        var (_, withAthlete) = await ParentAsync(email: true);
        var ava = await factory.AddAthleteAsync(withAthlete, "Ava");
        await factory.AddValueAsync(ava, C.Height, Day0.AddDays(-400));

        IReadOnlyList<DueAthlete> due;
        Dictionary<Guid, Guid> owners;
        using (var scope = factory.Services.CreateScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<MeasureAgainScan>().FindDueAsync(Day0.AddYears(5), CancellationToken.None);
            var athletes = scope.ServiceProvider.GetRequiredService<Bss.Athletes.Data.IAthletesDbContext>();
            owners = athletes.Athletes.ToDictionary(x => x.Id, x => x.ParentUserId);
        }

        due.ShouldContain(x => x.AthleteId == ava && x.ParentUserId == withAthlete);
        due.ShouldNotContain(x => x.ParentUserId == legacyParent);
        foreach (var athlete in due)
        {
            // Every parent the scan reaches owns the athlete it was reached through.
            owners[athlete.AthleteId].ShouldBe(athlete.ParentUserId);
        }

        await factory.RunMeasureAgainAsync(Day0.AddYears(5));
        (await factory.OutboxOfAsync(legacyParent)).ShouldBeEmpty();
        (await factory.NotificationsOfAsync(legacyParent)).ShouldBeEmpty();
        (await MeasureAgainEmailsAsync(withAthlete)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_job_logs_counts_only()
    {
        var (parent, userId) = await ParentAsync(email: true);
        var zyxw = await factory.AddAthleteAsync(userId, "Zyxwlog");
        await factory.AddValueAsync(zyxw, C.Height, Day0.AddDays(-95));

        await factory.RunMeasureAgainAsync(Day0);

        var lines = factory.Logs.Lines.ToList();
        lines.ShouldContain(x => x.Contains("MeasureAgainJob: Measure again: "));
        foreach (var line in lines)
        {
            line.ShouldNotContain("Zyxwlog");
            line.ShouldNotContain(parent.Email);
        }
    }

    [Fact]
    public async Task Items_from_the_job_are_listed_with_G1s_id_as_their_key()
    {
        var (parent, userId) = await ParentAsync();
        var ava = await factory.AddAthleteAsync(userId, "Ava");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var heightOn = today.AddDays(-95);
        await factory.AddValueAsync(ava, C.Height, heightOn);

        await factory.RunMeasureAgainAsync(today);

        var item = (await parent.Client.CallForJsonAsync("notifications/getNotifications"))!["items"]!.ShouldHaveSingleItem();
        ((string?)item["key"]).ShouldBe($"measure-again:{ava:D}:{heightOn:yyyy-MM-dd}");
        ((string?)item["kind"]).ShouldBe("measureAgain");
        ((string?)item["data"]!["dueOn"]).ShouldBe(heightOn.AddDays(90).ToString("yyyy-MM-dd"));
    }

    [Fact]
    public void The_jobs_are_durable_cron_jobs_measure_again_daily_at_14_UTC()
    {
        var jobs = factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value.CronJobs;

        var measureAgain = jobs.Single(x => x.Name == nameof(MeasureAgainJob));
        measureAgain.CronExpression.ShouldBe("0 14 * * *");
        measureAgain.Storage.ShouldBe(JobStorageKind.Durable);
        jobs.Single(x => x.Name == nameof(NotificationCleanupJob)).Storage.ShouldBe(JobStorageKind.Durable);
        typeof(MeasureAgainJob).GetCustomAttributes(typeof(AutomaticRetryAttribute), false).ShouldBeEmpty();
    }

    [GeneratedRegex("href=\"([^\"]+)\"")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"/unsubscribe#t=([A-Za-z0-9_\-]+)")]
    private static partial Regex UnsubscribeToken();
}
