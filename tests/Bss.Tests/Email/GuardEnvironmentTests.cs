using Bss.Infrastructure.Email;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Models;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bss.Tests.Email;

/// <summary>
/// The whole app in Development with <c>Email:RestrictRecipients=false</c> (a stray line in local.env): the setting is
/// ignored, startup warns, and a real-looking address is never sent, directly or through the outbox.
/// </summary>
[Collection(DevelopmentUnrestrictedEmailCollection.Name)]
public class DevelopmentUnrestrictedEmailTests(DevelopmentUnrestrictedEmailAppFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetEmailAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Runs_as_Development_restricted_and_startup_said_so()
    {
        factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName.ShouldBe("Development");
        factory.Services.GetRequiredService<EmailRecipientPolicy>().Restricted.ShouldBeTrue();

        factory.Logs.Lines.ShouldContain(x => x.StartsWith("Warning") && x.Contains("RestrictRecipients=false is ignored"));
        factory.Logs.Lines.ShouldContain(x => x.Contains("recipients restricted to an allow-list of 1 entries"));
    }

    [Fact]
    public async Task A_real_looking_address_is_not_sent()
    {
        using var scope = factory.Services.CreateScope();
        var message = new EmailMessage("someone@gmail.com", "S", "<p>h</p>", "t", "guard-test", EmailCategory.Account);

        (await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message)).ShouldBe(EmailSendResult.NotAllowed);
        factory.Transport.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Through_the_outbox_a_real_looking_address_ends_NotAllowed_and_a_test_address_is_sent()
    {
        var real = await factory.CreateParentAsync("real.person@gmail.com");
        var seed = await factory.CreateParentAsync($"p-{Guid.NewGuid():N}@bss-seed.test");
        var leo = await factory.CreateAthleteAsync(real, "Leo");
        var mia = await factory.CreateAthleteAsync(seed, "Mia");
        var blocked = await factory.QueueAsync(x => x.AddForParent(real, EmailTestTemplates.Parent,
            new TestParentEmailData([leo], "n", "d"), $"t:{Guid.NewGuid()}"));
        var allowed = await factory.QueueAsync(x => x.AddForParent(seed, EmailTestTemplates.Parent,
            new TestParentEmailData([mia], "n", "d"), $"t:{Guid.NewGuid()}"));

        await factory.DispatchAsync();

        (await factory.GetOutboxItemAsync(blocked)).SkipReason.ShouldBe(EmailSkipReasons.NotAllowed);
        (await factory.GetOutboxItemAsync(allowed)).Status.ShouldBe(EmailOutboxStatus.Sent);
        factory.Transport.Sent.ShouldHaveSingleItem().To.ShouldEndWith("@bss-seed.test");
    }
}

/// <summary>The whole app in Production with <c>Email:RestrictRecipients=false</c>: the only way to lift the guard.</summary>
[Collection(ProductionUnrestrictedEmailCollection.Name)]
public class ProductionUnrestrictedEmailTests(ProductionUnrestrictedEmailAppFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetEmailAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Any_single_address_is_sent_and_startup_warned()
    {
        factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName.ShouldBe("Production");
        factory.Services.GetRequiredService<EmailRecipientPolicy>().Restricted.ShouldBeFalse();
        factory.Logs.Lines.ShouldContain(x => x.StartsWith("Warning") && x.Contains("recipients NOT restricted"));

        using var scope = factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var message = new EmailMessage("someone@gmail.com", "S", "<p>h</p>", "t", "guard-test", EmailCategory.Account);

        (await sender.SendAsync(message)).ShouldBe(EmailSendResult.Sent);
        (await sender.SendAsync(message with { To = "a@x.test, b@gmail.com" })).ShouldBe(EmailSendResult.NotAllowed);
        (await sender.SendAsync(message with { To = "Someone <someone@gmail.com>" })).ShouldBe(EmailSendResult.NotAllowed);

        factory.Transport.Sent.ShouldHaveSingleItem().To.ShouldBe("someone@gmail.com");
    }
}
