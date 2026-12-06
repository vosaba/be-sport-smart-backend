using Bss.Athletes.Abstractions;
using Bss.Athletes.Models;
using Bss.UserValues.Data;
using Bss.UserValues.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with <see cref="AthletesTestCatalogue"/> (production measure names, made-up formulas), own databases, and a
/// test deletion guard standing in for G5's Combine Day guard.
/// </summary>
public class AthletesAppFactory : BssAppFactory
{
    public AthletesAppFactory()
        : this("athletes")
    {
    }

    /// <summary>For a derived factory with its own databases (one public constructor only: xUnit fixtures need it).</summary>
    protected AthletesAppFactory(string databaseName)
        : base(databaseName)
    {
    }

    public TestDeletionGuard DeletionGuard { get; } = new();

    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(DeletionGuard);
            services.AddScoped<IAthleteDeletionGuard, TestDeletionGuardAdapter>();
        });
    }
}

/// <summary>
/// Like G5's guard: refuses to delete the athletes in <see cref="Open"/> with CombineDayOpen unless the request says
/// to cancel; with the flag it stages a row through another module's DbContext interface, which must be saved in the
/// same SaveChanges as the delete.
/// </summary>
public sealed class TestDeletionGuard
{
    public HashSet<Guid> Open { get; } = [];
}

public sealed class TestDeletionGuardAdapter(TestDeletionGuard guard, IUserValuesDbContext otherModule) : IAthleteDeletionGuard
{
    public const string RequestedOn = "2026-12-05";

    public Task<AthleteDeletionRefusal?> BeforeDeleteAsync(Athlete athlete, bool cancelOpenCombineDay, CancellationToken ct)
    {
        if (!guard.Open.Contains(athlete.Id))
        {
            return Task.FromResult<AthleteDeletionRefusal?>(null);
        }

        if (!cancelOpenCombineDay)
        {
            return Task.FromResult<AthleteDeletionRefusal?>(new AthleteDeletionRefusal(
                "CombineDayOpen", new Dictionary<string, string> { ["requestedOn"] = RequestedOn }));
        }

        otherModule.Push(new UserMeasureValue(athlete.Id, "cancelled-with-delete", "yes"));
        return Task.FromResult<AthleteDeletionRefusal?>(null);
    }
}

[CollectionDefinition(Name)]
public sealed class AthletesCollection : ICollectionFixture<AthletesAppFactory>
{
    public const string Name = "Athletes";
}
