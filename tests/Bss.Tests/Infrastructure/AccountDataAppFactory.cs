using System.Collections.Concurrent;
using Bss.Athletes.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with <see cref="AthletesTestCatalogue"/>, own databases, and a probe contributor standing in for later
/// groups' contributors (G5, G6): it runs after the athletes section and can be told to fail once for a user, so the
/// tests see what a failure halfway through an account deletion leaves behind.
/// </summary>
public class AccountDataAppFactory() : BssAppFactory("accountdata")
{
    public AccountDataProbe Probe { get; } = new();

    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(Probe);
            services.AddScoped<IAccountDataContributor, ProbeAccountDataContributor>();
        });
    }
}

public sealed class AccountDataProbe
{
    /// <summary>Users whose next delete fails (once).</summary>
    public ConcurrentDictionary<Guid, bool> FailOnce { get; } = new();

    /// <summary>Every delete call, in order.</summary>
    public ConcurrentQueue<Guid> DeleteCalls { get; } = new();
}

/// <summary>Section "probe", after the athletes section: exports an empty list; its delete can fail once.</summary>
public sealed class ProbeAccountDataContributor(AccountDataProbe probe) : IAccountDataContributor
{
    public const string Name = "probe";

    public string Section => Name;

    public int Order => IAccountDataContributor.AthletesOrder + 1000;

    public Task<object?> ExportAsync(Guid userId, CancellationToken ct) => Task.FromResult<object?>(Array.Empty<object>());

    public Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        probe.DeleteCalls.Enqueue(userId);
        if (probe.FailOnce.TryRemove(userId, out _))
        {
            throw new InvalidOperationException("The probe contributor failed on purpose.");
        }

        return Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class AccountDataCollection : ICollectionFixture<AccountDataAppFactory>
{
    public const string Name = "AccountData";
}
