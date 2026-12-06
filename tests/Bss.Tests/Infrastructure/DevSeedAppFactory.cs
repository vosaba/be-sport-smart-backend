using Bss.Athletes.Abstractions;
using Bss.Core.Bl.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app with the dev seed turned on (Testing environment), its own databases, a credentials file in a fresh temp
/// folder, and the catalogue as production has it today (shuttle_run, throw and kick NoRestriction), so the tests see
/// the seed's local Facility step. Test contributors record what the seed hands to other modules.
/// </summary>
public class DevSeedAppFactory : BssAppFactory
{
    public DevSeedAppFactory()
        : this("seed")
    {
    }

    /// <summary>For another seed test class on its own database.</summary>
    protected DevSeedAppFactory(string databaseName)
        : base(databaseName)
    {
    }

    public string CredentialsFile { get; } =
        Path.Combine(Directory.CreateTempSubdirectory("bss-seed-").FullName, ".seed-credentials");

    public SeedRecorder Recorder { get; } = new();

    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["DevSeed:Enabled"] = "true",
        ["DevSeed:CredentialsFile"] = CredentialsFile,
    };

    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services, MeasureAvailability.NoRestriction);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(Recorder);
            services.AddScoped<IDevSeedContributor, RecordingSeedContributor>();
            services.AddScoped<IAccountDataContributor, RecordingAccountDataContributor>();
        });
    }

    public Dictionary<string, string> ReadCredentials()
        => File.ReadAllLines(CredentialsFile)
            .Where(x => !x.StartsWith('#') && x.Contains('='))
            .ToDictionary(x => x[..x.IndexOf('=')], x => x[(x.IndexOf('=') + 1)..]);
}

public sealed class SeedRecorder
{
    public List<DevSeedContext> Contexts { get; } = [];

    public List<(Guid UserId, bool Suppressed)> Deleted { get; } = [];
}

public sealed class RecordingSeedContributor(SeedRecorder recorder) : IDevSeedContributor
{
    public int Order => 10;

    public Task SeedAsync(DevSeedContext context, CancellationToken ct)
    {
        recorder.Contexts.Add(context);
        return Task.CompletedTask;
    }
}

public sealed class RecordingAccountDataContributor(SeedRecorder recorder, NotificationSuppression suppression) : IAccountDataContributor
{
    public string Section => "test";

    public Task<object?> ExportAsync(Guid userId, CancellationToken ct) => Task.FromResult<object?>(null);

    public Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        recorder.Deleted.Add((userId, suppression.Suppressed));
        return Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class DevSeedCollection : ICollectionFixture<DevSeedAppFactory>
{
    public const string Name = "DevSeed";
}
