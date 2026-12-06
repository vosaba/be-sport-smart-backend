using System.Net;
using Bss.Identity.Models;
using Bss.Identity.PasswordReset;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Bss.Tests.Identity;

/// <summary>G6-C1: an expired reset link (a 2-second lifespan, with the real clock: Identity's token provider reads it).</summary>
[Collection(ShortLifespanPasswordResetCollection.Name)]
public class PasswordResetExpiryTests(ShortLifespanPasswordResetAppFactory factory)
{
    [Fact]
    public async Task An_expired_link_answers_ResetLinkInvalid()
    {
        var client = factory.CreateClientFrom();
        var email = PasswordResetTests.NewEmail();
        await client.CallForJsonAsync("identity/signUp", new { email, password = PasswordResetTests.NewPassword() });

        (await PasswordResetTests.RequestAsync(client, email)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var link = PasswordResetTests.ParseLink(factory.Transport.Sent.Single(x => x.To == email));

        await Task.Delay(ShortLifespanPasswordResetAppFactory.Lifespan + TimeSpan.FromSeconds(1));

        using var response = await PasswordResetTests.ResetAsync(client, link.UserId.ToString(), link.Token, PasswordResetTests.NewPassword());
        await PasswordResetTests.ShouldBeLinkInvalidAsync(response);
    }
}

/// <summary>
/// Development with <c>Email:RestrictRecipients=false</c>: the setting is ignored, so a reset for an address off the
/// allow-list (a copied production user, on this machine) is never sent.
/// </summary>
[Collection(DevelopmentUnrestrictedEmailCollection.Name)]
public class PasswordResetDevelopmentGuardTests(DevelopmentUnrestrictedEmailAppFactory factory)
{
    [Fact]
    public async Task A_known_account_off_the_allow_list_gets_no_reset_email()
    {
        var blocked = $"reset-{Guid.NewGuid():N}@example.com";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            (await users.CreateAsync(new ApplicationUser { UserName = blocked, Email = blocked })).Succeeded.ShouldBeTrue();
        }

        factory.Transport.Clear();
        var failuresBefore = factory.DurableJobs.Failures.Count;

        using var response = await PasswordResetTests.RequestAsync(factory.CreateHttpsClient(), blocked);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        factory.Transport.Sent.ShouldBeEmpty();
        factory.DurableJobs.Failures.Count.ShouldBe(failuresBefore);
        factory.DurableJobs.Enqueued.ShouldContain($"{nameof(PasswordResetEmailJob)}.{nameof(PasswordResetEmailJob.SendAsync)}");
    }
}

/// <summary>G6-C1 with the real durable storage: what Hangfire stores for a reset request holds no address.</summary>
[Collection(DurableJobsCollection.Name)]
public class PasswordResetDurableStorageTests(DurableJobsAppFactory factory)
{
    [Fact]
    public async Task The_stored_job_has_no_address_and_runs()
    {
        var email = PasswordResetTests.NewEmail();

        using (var response = await PasswordResetTests.RequestAsync(factory.CreateHttpsClient(), email))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var rows = await ReadResetJobsAsync();
        var row = rows.ShouldHaveSingleItem();
        row.Invocation.ShouldContain(nameof(PasswordResetEmailJob));
        row.Arguments.ShouldNotContain(email, Case.Insensitive);
        row.Arguments.ShouldNotContain(email.Split('@')[0], Case.Insensitive);
        row.Arguments.ShouldNotContain("@");

        await DurableJobsAppFactory.EventuallyAsync(
            async () => (await factory.ReadJobAsync(row.Id)).State == "Succeeded",
            "the reset job succeeds (no account: nothing sent)");
    }

    private async Task<List<(string Id, string Invocation, string Arguments)>> ReadResetJobsAsync()
    {
        await using var connection = new NpgsqlConnection(factory.Database.CoreConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT id, invocationdata::text, arguments::text FROM {DurableJobsAppFactory.SchemaName}.job WHERE invocationdata::text LIKE @type",
            connection);
        command.Parameters.AddWithValue("type", $"%{nameof(PasswordResetEmailJob)}%");
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(string, string, string)>();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetInt64(0).ToString(), reader.GetString(1), reader.GetString(2)));
        }

        return rows;
    }
}
