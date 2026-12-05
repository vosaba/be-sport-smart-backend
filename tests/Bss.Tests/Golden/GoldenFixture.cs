using System.Text.RegularExpressions;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Golden;

/// <summary>
/// The golden ranking fixture: production's Measures and Computations (formulas) plus made-up athletes and
/// their recorded results. It lives outside every repo (this backend repo is public), in the folder named by
/// BSS_GOLDEN_FIXTURE_DIR (the run folder's fixtures/, mounted read-only into the `tests` container):
/// - core-config.sql       `pg_dump --data-only --column-inserts -t '"Measures"' -t '"Computations"'`
/// - golden-athletes.json  made-up athletes (inputs)
/// - golden-results.json   results recorded with BSS_GOLDEN_RECORD_TO (see GoldenRankingTests)
/// When the folder or a file is missing, the golden tests are skipped with a message.
/// </summary>
public sealed class GoldenFixture : IAsyncLifetime
{
    public const string DirectoryVariable = "BSS_GOLDEN_FIXTURE_DIR";
    public const string RecordToVariable = "BSS_GOLDEN_RECORD_TO";
    public const string ConfigFile = "core-config.sql";
    public const string AthletesFile = "golden-athletes.json";
    public const string ResultsFile = "golden-results.json";

    public string? Directory { get; } = Environment.GetEnvironmentVariable(DirectoryVariable);

    public string? RecordTo { get; } = Environment.GetEnvironmentVariable(RecordToVariable);

    /// <summary>Why the golden tests can't run (null when they can).</summary>
    public string? MissingReason { get; private set; }

    public GoldenAppFactory? Factory { get; private set; }

    public JArray Athletes { get; private set; } = [];

    public JObject? Recorded { get; private set; }

    public async Task InitializeAsync()
    {
        MissingReason = FindMissing();
        if (MissingReason is not null)
        {
            return;
        }

        Athletes = (JArray)JObject.Parse(await File.ReadAllTextAsync(PathOf(AthletesFile)))["athletes"]!;

        if (RecordTo is null)
        {
            Recorded = JObject.Parse(await File.ReadAllTextAsync(PathOf(ResultsFile)));
        }

        var script = await File.ReadAllTextAsync(PathOf(ConfigFile));
        Factory = new GoldenAppFactory(StripPsqlMetaCommands(script));
        await Factory.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }
    }

    private string PathOf(string file) => Path.Combine(Directory!, file);

    private string? FindMissing()
    {
        const string Help =
            "The golden fixture stays out of the public repo: it is the run folder's fixtures/ " +
            "(~/projects/run/be-sport-smart), mounted by the `tests` compose service.";

        if (string.IsNullOrWhiteSpace(Directory))
        {
            return $"Golden fixture not configured: {DirectoryVariable} is not set. {Help}";
        }

        foreach (var file in new[] { ConfigFile, AthletesFile })
        {
            if (!File.Exists(PathOf(file)))
            {
                return $"Golden fixture incomplete: {PathOf(file)} not found. {Help}";
            }
        }

        if (RecordTo is null && !File.Exists(PathOf(ResultsFile)))
        {
            return $"Golden results not recorded yet: {PathOf(ResultsFile)} not found. " +
                $"Record them with {RecordToVariable} (./test-backend.sh --record-golden).";
        }

        return null;
    }

    // pg_dump 13.22+ writes psql-only lines (\restrict, \unrestrict) that a database driver can't run.
    private static string StripPsqlMetaCommands(string script)
        => Regex.Replace(script, @"^\\(un)?restrict\b.*$", string.Empty, RegexOptions.Multiline);
}

/// <summary>The app with the golden fixture's measures and computations in its own database.</summary>
public sealed class GoldenAppFactory(string coreConfigScript) : BssAppFactory("golden")
{
    protected override Task SeedCoreAsync() => Database.ExecuteOnCoreAsync(coreConfigScript);
}

[CollectionDefinition(Name)]
public sealed class GoldenCollection : ICollectionFixture<GoldenFixture>
{
    public const string Name = "Golden";
}
