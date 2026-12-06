using Bss.Infrastructure.Email;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bss.Tests.Email;

/// <summary>
/// G5-C2 item 2: the recipient guard inside <see cref="IEmailSender"/> fails closed. Only
/// <c>Email:RestrictRecipients=false</c> in the Production environment lifts it; everywhere else only the allow-list
/// gets email, and a real-looking address never reaches a transport.
/// </summary>
public class RecipientGuardTests
{
    private const string RealLooking = "someone@gmail.com";
    private const string SeedLike = "dana.parker@bss-seed.test";

    private static EmailMessage Message(string to) => new(to, "Subject", "<p>Hi</p>", "Hi", "guard-test", EmailCategory.CombineDay);

    private static Dictionary<string, string?> Settings(string? restrict, params string[] allowList)
    {
        var settings = new Dictionary<string, string?>();
        if (restrict != null)
        {
            settings["Email:RestrictRecipients"] = restrict;
        }

        for (var i = 0; i < allowList.Length; i++)
        {
            settings[$"Email:RecipientAllowList:{i}"] = allowList[i];
        }

        return settings;
    }

    /// <summary>
    /// The whole truth table: environment × RestrictRecipients × recipient → Sent or Skipped. ASP.NET Core runs as
    /// Production when no environment variable is set, so "no variable" is the Production rows.
    /// </summary>
    [Theory]
    [MemberData(nameof(TruthTable))]
    public async Task Truth_table(string environment, string? restrict, string recipient, bool sent)
    {
        using var email = EmailServices.Build(environment, Settings(restrict, "*.test"));
        using var scope = email.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message(recipient));

        result.ShouldBe(sent ? EmailSendResult.Sent : EmailSendResult.NotAllowed);
        email.Transport.Sent.Count.ShouldBe(sent ? 1 : 0);
    }

    public static IEnumerable<object?[]> TruthTable()
    {
        foreach (var environment in new[] { "Production", "Development", "Testing", "Staging", "production" })
        {
            foreach (var restrict in new[] { null, "true", "false" })
            {
                var open = restrict == "false" && environment.Equals("Production", StringComparison.OrdinalIgnoreCase);
                yield return [environment, restrict, RealLooking, open];
                yield return [environment, restrict, SeedLike, true];
                yield return [environment, restrict, "Parent@PARKER.TEST", true];
                yield return [environment, restrict, "a@x.test, b@gmail.com", false];
                yield return [environment, restrict, "not an address", false];
            }
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("Staging")]
    [InlineData("")]
    public void RestrictRecipients_false_outside_Production_is_ignored(string environment)
    {
        var policy = EmailRecipientPolicy.Create(new EmailConfiguration { RestrictRecipients = false }, environment);

        policy.Restricted.ShouldBeTrue();
        policy.RestrictionOffIgnored.ShouldBeTrue();
        policy.Check(RealLooking).Allowed.ShouldBeFalse();
    }

    [Fact]
    public void No_setting_is_restricted_and_the_repo_default_is_restricted()
    {
        new EmailConfiguration().RestrictRecipients.ShouldBeTrue();
        new EmailConfiguration().RecipientAllowList.ShouldBeEmpty();
        new EmailConfiguration().Mode.ShouldBe(EmailMode.SendGrid);

        using var email = EmailServices.Build("Production", new Dictionary<string, string?>());
        var policy = email.Get<EmailRecipientPolicy>();
        policy.Restricted.ShouldBeTrue();
        policy.AllowListSize.ShouldBe(0);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Empty_allow_list_sends_nothing(string environment)
    {
        using var email = EmailServices.Build(environment, Settings("true"));
        using var scope = email.Provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        (await sender.SendAsync(Message(SeedLike))).ShouldBe(EmailSendResult.NotAllowed);
        (await sender.SendAsync(Message(RealLooking))).ShouldBe(EmailSendResult.NotAllowed);
        email.Transport.Sent.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Dana Parker <dana@parker.test>")]
    [InlineData("<dana@parker.test>")]
    [InlineData("dana@parker.test\r\nBcc: someone@gmail.com")]
    [InlineData("dana@parker.test\nsomeone@gmail.com")]
    [InlineData("dana@parker.test;someone@gmail.com")]
    [InlineData("dana@parker.test someone@gmail.com")]
    [InlineData("\"dana@parker.test\"@gmail.com")]
    [InlineData("dana@parker.test@gmail.com")]
    [InlineData("dana@parker.test.gmail.com")]
    [InlineData("dana@parker.test.")]
    [InlineData("dana@parker.tеst")] // Cyrillic "е": a look-alike host
    [InlineData("dana@")]
    [InlineData("@parker.test")]
    [InlineData("")]
    [InlineData("   ")]
    public void Anything_but_one_plain_allowed_address_is_refused(string to)
    {
        var policy = EmailRecipientPolicy.Create(new EmailConfiguration { RecipientAllowList = ["*.test"] }, "Testing");

        var check = policy.Check(to);

        check.Allowed.ShouldBeFalse();
        check.Address.ShouldBeNull();
    }

    [Theory]
    [InlineData("a@x.test, b@gmail.com")]
    [InlineData("Someone <someone@gmail.com>")]
    [InlineData("someone@gmail.com\r\nBcc: other@gmail.com")]
    public void Even_unrestricted_a_value_must_be_one_plain_address(string to)
    {
        var policy = EmailRecipientPolicy.Create(new EmailConfiguration { RestrictRecipients = false }, "Production");

        policy.Restricted.ShouldBeFalse();
        policy.Check(to).Allowed.ShouldBeFalse();
    }

    [Fact]
    public void Matching_is_case_insensitive_and_the_transport_gets_the_parsed_address()
    {
        var policy = EmailRecipientPolicy.Create(new EmailConfiguration { RecipientAllowList = ["*.test", "Leonid@Example.COM"] }, "Testing");

        policy.Check("Parent@PARKER.TEST").ShouldBe(new RecipientCheck(true, "Parent@parker.test", "parker.test"));
        policy.Check(" dana@bss-seed.test ").Allowed.ShouldBeTrue();
        policy.Check("leonid@example.com").Allowed.ShouldBeTrue();
        policy.Check("LEONID@EXAMPLE.COM").Allowed.ShouldBeTrue();
        policy.Check("other@example.com").Allowed.ShouldBeFalse();
    }

    [Fact]
    public void Exact_addresses_and_test_domain_patterns_are_allowed_entries_but_a_pattern_never_opens_a_real_domain()
    {
        var policy = EmailRecipientPolicy.Create(
            new EmailConfiguration
            {
                RecipientAllowList = ["*.test", "*.example.com", "leonid@gmail.com", "*.gmail.com", "*.com", "*", "gmail.com", "Leonid <x@gmail.com>", ""],
            },
            "Testing");

        policy.AllowListSize.ShouldBe(3);
        policy.IgnoredEntries.ShouldBe(6);
        policy.Check("leonid@gmail.com").Allowed.ShouldBeTrue();
        policy.Check("someone@gmail.com").Allowed.ShouldBeFalse();
        policy.Check("someone@mail.example.com").Allowed.ShouldBeTrue();
        policy.Check("someone@outlook.com").Allowed.ShouldBeFalse();
    }

    [Fact]
    public async Task Blocked_recipient_is_a_result_not_an_exception_and_no_transport_is_called()
    {
        using var email = EmailServices.Build("Testing", Settings(null, "*.test"));
        using var scope = email.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message(RealLooking));

        result.Status.ShouldBe(EmailSendStatus.Skipped);
        result.Reason.ShouldBe("NotAllowed");
        email.Transport.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Allowed_recipient_reaches_the_transport_with_the_checked_address()
    {
        using var email = EmailServices.Build("Testing", Settings(null, "*.test"));
        using var scope = email.Provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message(" Parent@PARKER.TEST "));

        email.Transport.Sent.Single().To.ShouldBe("Parent@parker.test");
    }

    [Fact]
    public async Task Logs_hold_the_domain_never_the_address()
    {
        using var email = EmailServices.Build("Testing", Settings(null, "*.test"));
        using var scope = email.Provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        await sender.SendAsync(Message("someone.private@gmail.com"));
        await sender.SendAsync(Message("dana.private@parker.test"));

        email.Logs.Lines.ShouldContain(x => x.Contains("gmail.com"));
        email.Logs.Lines.ShouldContain(x => x.Contains("parker.test"));
        email.Logs.Lines.ShouldNotContain(x => x.Contains("someone.private") || x.Contains("dana.private"));
    }

    [Fact]
    public void Startup_warns_when_RestrictRecipients_false_is_ignored_and_says_restricted_with_the_list_size()
    {
        using var email = EmailServices.Build("Development", Settings("false", "*.test", "*.gmail.com"));

        EmailStartup.Check(
            email.Get<EmailRecipientPolicy>(),
            email.Get<IOptions<EmailConfiguration>>().Value,
            "Development",
            email.Get<IEmailRenderer>(),
            email.Get<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("Bss.Infrastructure.Email"));

        email.Logs.Lines.ShouldContain(x => x.StartsWith("Warning") && x.Contains("RestrictRecipients=false is ignored") && x.Contains("Development"));
        email.Logs.Lines.ShouldContain(x => x.StartsWith("Warning") && x.Contains("1 entries ignored"));
        email.Logs.Lines.ShouldContain(x => x.Contains("recipients restricted to an allow-list of 1 entries"));
    }

    [Fact]
    public void Startup_refuses_Pickup_without_a_folder()
    {
        using var email = EmailServices.Build("Development", new Dictionary<string, string?> { ["Email:Mode"] = "Pickup" });

        Should.Throw<InvalidOperationException>(() => EmailStartup.Check(
            email.Get<EmailRecipientPolicy>(),
            email.Get<IOptions<EmailConfiguration>>().Value,
            "Development",
            email.Get<IEmailRenderer>(),
            email.Get<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("Bss.Infrastructure.Email")));
    }
}
