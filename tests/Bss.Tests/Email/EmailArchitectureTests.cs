using System.Reflection;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Jobs.Configurations;
using Bss.Notifications.Jobs;
using Bss.Tests.Infrastructure;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SendGrid;

namespace Bss.Tests.Email;

/// <summary>
/// G5-C2: the guard sits inside the one <see cref="IEmailSender"/>, and no code path can reach a transport (or the
/// SendGrid client) past it.
/// </summary>
[Collection(EmailCollection.Name)]
public class EmailArchitectureTests(EmailAppFactory factory)
{
    private static readonly Type[] AppTypes = typeof(Program).Assembly.GetReferencedAssemblies()
        .Where(x => x.Name!.StartsWith("Bss.", StringComparison.Ordinal))
        .Select(Assembly.Load)
        .Append(typeof(Program).Assembly)
        .Append(typeof(Bss.Notifications.Module).Assembly)
        .Append(typeof(Bss.SendGrid.Module).Assembly)
        .Append(typeof(IEmailSender).Assembly)
        .Distinct()
        .SelectMany(x => x.GetTypes())
        .ToArray();

    [Fact]
    public void The_registered_IEmailSender_is_the_guard_and_it_is_the_only_one()
    {
        using var scope = factory.Services.CreateScope();
        var senders = scope.ServiceProvider.GetServices<IEmailSender>().ToList();

        senders.ShouldHaveSingleItem().GetType().Name.ShouldBe("GuardedEmailSender");
    }

    [Fact]
    public void No_transport_is_an_IEmailSender()
    {
        using var scope = factory.Services.CreateScope();
        var transports = scope.ServiceProvider.GetServices<IEmailTransport>().ToList();

        transports.Select(x => x.Mode).ShouldBe([EmailMode.Pickup, EmailMode.Off, EmailMode.SendGrid], ignoreOrder: true);
        transports.ShouldAllBe(x => !(x is IEmailSender));

        AppTypes.Where(t => typeof(IEmailSender).IsAssignableFrom(t) && !t.IsInterface)
            .Select(t => t.Name)
            .ShouldBe(["GuardedEmailSender"]);
        AppTypes.Where(t => typeof(IEmailTransport).IsAssignableFrom(t) && !t.IsInterface)
            .ShouldAllBe(t => !typeof(IEmailSender).IsAssignableFrom(t));
    }

    [Fact]
    public void Only_the_guard_takes_a_transport_and_only_the_SendGrid_transport_and_the_old_admin_notice_take_the_SendGrid_client()
    {
        static bool Takes(Type type, Type dependency) => type
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .SelectMany(c => c.GetParameters())
            .Any(p => p.ParameterType == dependency
                || (p.ParameterType.IsGenericType && p.ParameterType.GetGenericArguments().Contains(dependency)));

        AppTypes.Where(t => Takes(t, typeof(IEmailTransport))).Select(t => t.Name)
            .ShouldBe(["GuardedEmailSender"]);

        AppTypes.Where(t => Takes(t, typeof(ISendGridClient))).Select(t => t.Name).Order()
            .ShouldBe(["NotificationService", "SendGridEmailTransport"]);
    }

    [Fact]
    public void Dispatch_and_cleanup_are_durable_cron_jobs_and_Hangfire_never_retries_the_dispatcher()
    {
        var jobs = factory.Services.GetRequiredService<IOptions<JobsConfiguration>>().Value.CronJobs;

        var dispatch = jobs.Single(x => x.Name == nameof(EmailDispatchJob));
        dispatch.CronExpression.ShouldBe("* * * * *");
        dispatch.Storage.ShouldBe(Bss.Infrastructure.Jobs.Abstractions.JobStorageKind.Durable);
        jobs.Single(x => x.Name == nameof(EmailOutboxCleanupJob)).Storage.ShouldBe(Bss.Infrastructure.Jobs.Abstractions.JobStorageKind.Durable);

        typeof(EmailDispatchJob).GetCustomAttribute<AutomaticRetryAttribute>()!.Attempts.ShouldBe(0);
    }
}

/// <summary>The app as configured in the repo (no allow-list): nothing is sent, not even to a .test address.</summary>
[Collection(AppCollection.Name)]
public class DefaultEmailConfigurationTests(BssAppFactory factory)
{
    [Fact]
    public async Task With_the_repo_defaults_nothing_is_sent_and_SendGrid_is_never_called()
    {
        factory.Email.Clear();
        using var scope = factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        var message = new EmailMessage("dana.parker@bss-seed.test", "S", "<p>h</p>", "t", "default-test", EmailCategory.Staff);
        (await sender.SendAsync(message)).ShouldBe(EmailSendResult.NotAllowed);
        (await sender.SendAsync(message with { To = "someone@gmail.com" })).ShouldBe(EmailSendResult.NotAllowed);

        factory.Email.Calls.ShouldBeEmpty();
    }
}
