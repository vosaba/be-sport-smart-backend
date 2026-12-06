using Bss.Infrastructure.Email.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Email;

/// <summary>G5-C2 item 1: the Pickup and Off transports, and what the pickup folder keeps of a blocked email.</summary>
public sealed class PickupTransportTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bss-mail-" + Guid.NewGuid().ToString("N"), "drop");

    public void Dispose()
    {
        var parent = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(parent))
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    private EmailServices Build(string mode) => EmailServices.Build(
        "Development",
        new Dictionary<string, string?>
        {
            ["Email:Mode"] = mode,
            ["Email:PickupDirectory"] = _folder,
            ["Email:RecipientAllowList:0"] = "*.test",
        },
        captureTransport: false);

    private static EmailMessage Message(string to) => new(
        to,
        "We got your Combine Day request",
        "<p>Combine Day for <b>Leo</b> and <b>Mia</b>.</p>",
        "Combine Day for Leo and Mia.",
        "combine-day-requested",
        EmailCategory.CombineDay);

    [Fact]
    public async Task Pickup_writes_one_eml_with_subject_text_and_html_parts_readable_by_the_owner_only()
    {
        using var email = Build("Pickup");
        using var scope = email.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("dana.parker@bss-seed.test"));

        result.ShouldBe(EmailSendResult.Sent);
        var file = Directory.GetFiles(_folder).ShouldHaveSingleItem();
        Path.GetFileName(file).ShouldMatch(@"^\d{8}T\d{6}\.\d{3}Z-combine-day-requested\.eml$");

        var eml = await File.ReadAllTextAsync(file);
        eml.ShouldContain("To: dana.parker@bss-seed.test");
        eml.ShouldContain("Subject: We got your Combine Day request");
        eml.ShouldContain("Content-Type: multipart/alternative");
        eml.ShouldContain("Content-Type: text/plain; charset=utf-8");
        eml.ShouldContain("Content-Type: text/html; charset=utf-8");
        eml.ShouldContain("Combine Day for Leo and Mia.");
        eml.ShouldContain("<b>Leo</b>");

        File.GetUnixFileMode(file).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.GetUnixFileMode(_folder).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [Fact]
    public async Task Two_emails_in_the_same_moment_get_two_files()
    {
        using var email = Build("Pickup");
        using var scope = email.Provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => sender.SendAsync(Message("dana.parker@bss-seed.test"))));

        Directory.GetFiles(_folder).Length.ShouldBe(5);
    }

    [Fact]
    public async Task A_blocked_email_leaves_only_a_marker_without_address_subject_or_content()
    {
        using var email = Build("Pickup");
        using var scope = email.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("real.person@gmail.com"));

        result.ShouldBe(EmailSendResult.NotAllowed);
        var file = Directory.GetFiles(_folder).ShouldHaveSingleItem();
        Path.GetFileName(file).ShouldStartWith("blocked-");
        Path.GetFileName(file).ShouldEndWith("-combine-day-requested.eml");
        File.GetUnixFileMode(file).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var marker = await File.ReadAllTextAsync(file);
        marker.ShouldContain("X-Bss-Template: combine-day-requested");
        marker.ShouldContain("X-Bss-Skipped: NotAllowed");
        marker.ShouldNotContain("real.person");
        marker.ShouldNotContain("gmail");
        marker.ShouldNotContain("@");
        marker.ShouldNotContain("Leo");
        marker.ShouldNotContain("We got your");
    }

    [Fact]
    public async Task Mode_Off_sends_and_writes_nothing()
    {
        using var email = Build("Off");
        using var scope = email.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message("dana.parker@bss-seed.test"));

        result.ShouldBe(EmailSendResult.Sent);
        Directory.Exists(_folder).ShouldBeFalse();
    }

    [Fact]
    public async Task A_subject_with_a_line_break_is_refused_before_any_transport()
    {
        using var email = Build("Pickup");
        using var scope = email.Provider.CreateScope();

        await Should.ThrowAsync<ArgumentException>(() => scope.ServiceProvider.GetRequiredService<IEmailSender>()
            .SendAsync(Message("dana.parker@bss-seed.test") with { Subject = "Hi\r\nBcc: someone@gmail.com" }));

        Directory.Exists(_folder).ShouldBeFalse();
    }
}
