using System.Net;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Email;

/// <summary>
/// G5-C2 item 1 and validation G5-1: the SendGrid transport behind the guard, with the capturing ISendGridClient.
/// A non-2xx answer is a failure (never "sent"), and the outbox retries it after 1, 5 and 30 minutes, then gives up.
/// </summary>
[Collection(EmailCollection.Name)]
public class SendGridTransportTests(EmailAppFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetEmailAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static EmailMessage Message(string to) => new(to, "Combine Day is tomorrow", "<p>See you</p>", "See you", "combine-day-reminder", EmailCategory.CombineDay);

    [Fact]
    public async Task Accepted_202_is_Sent_with_subject_text_and_html_and_no_link_tracking()
    {
        using var scope = factory.Services.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("dana@parker.test"));

        result.ShouldBe(EmailSendResult.Sent);
        var mail = factory.Email.Sent.ShouldHaveSingleItem();
        mail.Personalizations.Single().Tos.Single().Email.ShouldBe("dana@parker.test");
        mail.Personalizations.Single().Subject.ShouldBe("Combine Day is tomorrow");
        var json = mail.Serialize();
        json.ShouldContain("\"type\":\"text/plain\",\"value\":\"See you\"");
        json.ShouldContain("\"type\":\"text/html\",\"value\":\"\\u003cp\\u003eSee you\\u003c/p\\u003e\"");
        mail.TemplateId.ShouldBeNull();
        mail.From.Email.ShouldBe("no-reply@bss.test");
        mail.TrackingSettings.ClickTracking.Enable.ShouldBe(false);
        mail.TrackingSettings.OpenTracking.Enable.ShouldBe(false);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_non_2xx_answer_throws_with_the_status_code_only(HttpStatusCode status)
    {
        factory.Email.StatusCode = status;
        using var scope = factory.Services.CreateScope();

        var error = await Should.ThrowAsync<EmailTransportException>(
            () => scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("dana@parker.test")));

        error.StatusCode.ShouldBe((int)status);
        error.Message.ShouldNotContain("dana");
        factory.Email.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_blocked_recipient_never_reaches_SendGrid()
    {
        using var scope = factory.Services.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("someone@gmail.com"));

        result.ShouldBe(EmailSendResult.NotAllowed);
        factory.Email.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Outbox_401_retries_after_1_5_and_30_minutes_then_Failed_after_4_attempts()
    {
        var start = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
        using var clock = factory.Clock.Set(start);
        factory.Email.StatusCode = HttpStatusCode.Unauthorized;

        var parent = await factory.CreateParentAsync($"p-{Guid.NewGuid():N}@parker.test");
        var athlete = await factory.CreateAthleteAsync(parent, "Mia");
        var id = await factory.QueueAsync(x => x.AddForParent(parent, EmailTestTemplates.Parent,
            new TestParentEmailData([athlete], "note", "7 Dec"), $"test:{Guid.NewGuid()}"));

        // The test clock keeps running from where it is set, so each attempt is set just after the row's due time.
        async Task<EmailOutboxItem> AttemptAt(DateTimeOffset at)
        {
            factory.Clock.Set(at);
            await factory.DispatchAsync();
            return await factory.GetOutboxItemAsync(id);
        }

        static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

        var at = start.AddSeconds(1);
        var row = await AttemptAt(at);
        row.Status.ShouldBe(EmailOutboxStatus.Pending);
        row.Attempts.ShouldBe(1);
        row.LastError.ShouldBe("SendGrid HTTP 401");
        Utc(row.NextAttemptAt).ShouldBe(at.AddMinutes(1), TimeSpan.FromSeconds(2));

        // Not due yet: nothing happens.
        (await AttemptAt(Utc(row.NextAttemptAt).AddSeconds(-10))).Attempts.ShouldBe(1);

        at = Utc(row.NextAttemptAt).AddSeconds(1);
        row = await AttemptAt(at);
        row.Attempts.ShouldBe(2);
        Utc(row.NextAttemptAt).ShouldBe(at.AddMinutes(5), TimeSpan.FromSeconds(2));

        at = Utc(row.NextAttemptAt).AddSeconds(1);
        row = await AttemptAt(at);
        row.Attempts.ShouldBe(3);
        Utc(row.NextAttemptAt).ShouldBe(at.AddMinutes(30), TimeSpan.FromSeconds(2));

        row = await AttemptAt(Utc(row.NextAttemptAt).AddSeconds(1));
        row.Attempts.ShouldBe(4);
        row.Status.ShouldBe(EmailOutboxStatus.Failed);
        row.SentAt.ShouldBeNull();

        factory.Email.Calls.Count.ShouldBe(4);

        // Failed is final: SendGrid healthy again changes nothing.
        factory.Email.StatusCode = HttpStatusCode.Accepted;
        (await AttemptAt(start.AddDays(1))).Status.ShouldBe(EmailOutboxStatus.Failed);
        factory.Email.Calls.Count.ShouldBe(4);
    }

    [Fact]
    public async Task Outbox_202_is_Sent_once()
    {
        var parent = await factory.CreateParentAsync($"p-{Guid.NewGuid():N}@parker.test");
        var athlete = await factory.CreateAthleteAsync(parent, "Leo");
        var id = await factory.QueueAsync(x => x.AddForParent(parent, EmailTestTemplates.Parent,
            new TestParentEmailData([athlete], "note", "7 Dec"), $"test:{Guid.NewGuid()}"));

        await factory.DispatchAsync();
        await factory.DispatchAsync();

        var row = await factory.GetOutboxItemAsync(id);
        row.Status.ShouldBe(EmailOutboxStatus.Sent);
        row.Attempts.ShouldBe(1);
        row.SentAt.ShouldNotBeNull();
        factory.Email.Sent.ShouldHaveSingleItem().Personalizations.Single().Subject.ShouldBe("Test parent email 7 Dec");
    }
}
