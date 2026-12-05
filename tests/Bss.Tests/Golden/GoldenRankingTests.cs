using System.Globalization;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Infrastructure.Shared.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Golden;

/// <summary>
/// Ranking parity: every sport entry and metric, for each made-up athlete, through the real evaluate command
/// (as a signed-in parent), compared with results recorded from the current code. Any change to a formula
/// result, a missing-value rule or a parse rule shows up here.
///
/// Recording (only when a change of results is intended and approved):
///   ./test-backend.sh --record-golden     writes fixtures/golden-results.json
/// </summary>
[Collection(GoldenCollection.Name)]
public class GoldenRankingTests(GoldenFixture fixture)
{
    /// <summary>Results may differ by this relative amount (floating-point noise only).</summary>
    public const double RelativeTolerance = 1e-9;

    private static readonly string[] Types = [nameof(ComputationType.Sport), nameof(ComputationType.Metric)];

    [SkippableFact]
    public async Task Results_match_the_recording()
    {
        SkipWhenFixtureMissing();

        var client = fixture.Factory!.CreateHttpsClient();
        await client.SignInAsNewParentAsync();

        var actual = new JObject();
        foreach (var athlete in fixture.Athletes)
        {
            actual[(string)athlete["id"]!] = await EvaluateAsync(client, (JObject)athlete["measureValues"]!);
        }

        if (fixture.RecordTo is not null)
        {
            var recording = new JObject
            {
                ["about"] = "Golden results recorded by Bss.Tests (GoldenRankingTests). Do not edit by hand.",
                ["recordedAt"] = DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture),
                ["relativeTolerance"] = RelativeTolerance,
                ["athletes"] = actual,
            };
            await File.WriteAllTextAsync(fixture.RecordTo, recording.ToString(Formatting.Indented));
            Skip.If(true, $"Recorded {fixture.Athletes.Count} athletes to {fixture.RecordTo}; run again without {GoldenFixture.RecordToVariable} to compare.");
        }

        var expected = (JObject)fixture.Recorded!["athletes"]!;
        var differences = Compare(expected, actual).ToList();

        differences.ShouldBeEmpty(
            $"{differences.Count} golden result(s) differ from {GoldenFixture.ResultsFile}:\n" +
            string.Join("\n", differences.Take(40)));
    }

    [SkippableFact]
    public async Task Every_enabled_sport_entry_and_metric_is_evaluated()
    {
        SkipWhenFixtureMissing();

        var computations = CachedComputations();
        var client = fixture.Factory!.CreateHttpsClient();
        await client.SignInAsNewParentAsync();
        var fullAthlete = (JObject)fixture.Athletes.First()["measureValues"]!;

        foreach (var type in Types)
        {
            var expectedNames = computations
                .Where(x => x.Type.ToString() == type && x.IsExecutableByUser(isSignedIn: true))
                .Select(x => x.Name)
                .ToList();
            expectedNames.ShouldNotBeEmpty();

            var results = (await client.CallForJsonAsync("core/evaluateComputations", new { type, measureValues = fullAthlete }))!;
            results.Select(x => (string)x["name"]!).ShouldBe(expectedNames, ignoreOrder: true);
        }
    }

    [SkippableFact]
    public void Athletes_use_every_enabled_measure()
    {
        SkipWhenFixtureMissing();

        var measures = fixture.Factory!.Services.GetRequiredService<ILocalCacheCollection<Measure>>()
            .GetAll()
            .Where(x => !x.Disabled)
            .Select(x => x.Name);
        var used = fixture.Athletes
            .SelectMany(a => ((JObject)a["measureValues"]!).Properties().Select(p => p.Name))
            .ToHashSet();

        measures.Where(m => !used.Contains(m)).ShouldBeEmpty(
            $"Add these measures to {GoldenFixture.AthletesFile} and record again.");
    }

    [SkippableFact]
    public void Recording_was_made_from_the_same_athletes()
    {
        SkipWhenFixtureMissing();
        Skip.If(fixture.RecordTo is not null, "Recording.");

        var recorded = ((JObject)fixture.Recorded!["athletes"]!).Properties().Select(p => p.Name);
        recorded.ShouldBe(fixture.Athletes.Select(a => (string)a["id"]!), ignoreOrder: true);
    }

    private void SkipWhenFixtureMissing() => Skip.If(fixture.MissingReason is not null, fixture.MissingReason);

    private List<Computation> CachedComputations()
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ILocalCacheCollection<Computation>>().GetAll().ToList();
    }

    private static async Task<JObject> EvaluateAsync(HttpClient client, JObject measureValues)
    {
        var result = new JObject();

        foreach (var type in Types)
        {
            using var response = await client.CallAsync("core/evaluateComputations", new { type, measureValues });
            var key = type == nameof(ComputationType.Sport) ? "sports" : "metrics";
            result[$"{key}Status"] = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                continue;
            }

            var items = JArray.Parse(await response.Content.ReadAsStringAsync());
            var values = items.Select(x => ToDouble(x["result"]!)).ToList();

            // The command ranks by result (ascending; NaN, i.e. "can't tell", first).
            values.ShouldBe(values.OrderBy(x => x).ToList(), $"{type} results are not in ranking order");

            result[key] = new JObject(items.Select(x => new JProperty((string)x["name"]!, Format(ToDouble(x["result"]!)))));
        }

        return result;
    }

    private static IEnumerable<string> Compare(JObject expected, JObject actual)
    {
        foreach (var athlete in expected.Properties().Select(p => p.Name).Union(actual.Properties().Select(p => p.Name)))
        {
            if (expected[athlete] is not JObject e || actual[athlete] is not JObject a)
            {
                yield return $"{athlete}: only in the {(expected[athlete] is null ? "new results" : "recording")}";
                continue;
            }

            foreach (var key in new[] { "sports", "metrics" })
            {
                var expectedStatus = (int?)e[$"{key}Status"];
                var actualStatus = (int?)a[$"{key}Status"];
                if (expectedStatus != actualStatus)
                {
                    yield return $"{athlete}/{key}: status {expectedStatus}, now {actualStatus}";
                    continue;
                }

                var expectedValues = e[key] as JObject ?? [];
                var actualValues = a[key] as JObject ?? [];
                var names = expectedValues.Properties().Select(p => p.Name)
                    .Union(actualValues.Properties().Select(p => p.Name))
                    .OrderBy(x => x, StringComparer.Ordinal);

                foreach (var name in names)
                {
                    var was = (string?)expectedValues[name];
                    var now = (string?)actualValues[name];

                    if (was is null || now is null || !Same(Parse(was), Parse(now)))
                    {
                        yield return $"{athlete}/{key}/{name}: recorded {was ?? "(none)"}, now {now ?? "(none)"}";
                    }
                }
            }
        }
    }

    private static bool Same(double expected, double actual)
    {
        if (double.IsNaN(expected) || double.IsNaN(actual) || double.IsInfinity(expected) || double.IsInfinity(actual))
        {
            return expected.Equals(actual);
        }

        var scale = Math.Max(1, Math.Max(Math.Abs(expected), Math.Abs(actual)));
        return Math.Abs(expected - actual) <= RelativeTolerance * scale;
    }

    // The API writes NaN as the string "NaN"; numbers as JSON numbers.
    private static double ToDouble(JToken token)
        => token.Type == JTokenType.String
            ? double.Parse((string)token!, CultureInfo.InvariantCulture)
            : (double)token;

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double Parse(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}
