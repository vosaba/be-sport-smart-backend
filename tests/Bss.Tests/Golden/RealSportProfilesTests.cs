using System.Diagnostics;
using System.Globalization;
using System.Text;
using Bss.Core.Engine.Services.SportProfiles;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Xunit.Abstractions;

namespace Bss.Tests.Golden;

/// <summary>
/// Sport profiles (G2-C2) on production's formulas (the golden fixture's config tables; skipped without it): every one
/// of the 33 rows and 18 positions uses at least one measure, and a run takes under 15 s while evaluation stays
/// responsive. The level table goes to the test output only (run with `--logger "console;verbosity=detailed"`),
/// never to a file in this public repo.
/// </summary>
[Collection(GoldenCollection.Name)]
public class RealSportProfilesTests(GoldenFixture fixture, ITestOutputHelper output)
{
    [SkippableFact]
    public async Task Every_real_sport_uses_at_least_one_measure_and_a_run_takes_under_15_seconds()
    {
        Skip.If(fixture.MissingReason is not null, fixture.MissingReason);
        var app = fixture.Factory!;
        var service = app.Services.GetRequiredService<ISportProfileService>();
        var client = app.CreateHttpsClient();

        // A run, with one evaluation timed while it runs (a guest's evaluation, the first golden athlete).
        var athlete = fixture.Athletes[0]["measureValues"]!;
        var run = Task.Run(() => service.RefreshAsync(CancellationToken.None));
        await Task.Delay(500);
        var evaluation = Stopwatch.StartNew();
        await client.CallForJsonAsync("core/evaluateComputations", new { type = "Sport", measureValues = athlete });
        evaluation.Stop();
        var runDuringEvaluation = !run.IsCompleted;
        var result = await run;

        output.WriteLine($"Run: {result.Outcome}, {result.Duration.TotalSeconds:0.0} s. One evaluation during the run: " +
            $"{evaluation.ElapsedMilliseconds} ms (run still going: {runDuringEvaluation}).");

        result.Outcome.ShouldBe(SportProfilesRunOutcome.Published);
        result.Duration.ShouldBeLessThan(TimeSpan.FromSeconds(15));
        evaluation.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));

        var catalog = (await client.CallForJsonAsync("core/getSportCatalog"))!;
        ((bool)catalog["profilesReady"]!).ShouldBeTrue();

        var entries = catalog["sports"]!
            .SelectMany(x => x["positions"]!.Select(p => ((string)x["key"]! + " / " + (string)p["key"]!, p)).Prepend(((string)x["key"]!, x)))
            .ToList();
        entries.Count.ShouldBe(33 + 18);
        foreach (var (name, entry) in entries)
        {
            entry["uses"]!.Type.ShouldBe(JTokenType.Array, name);
            entry["uses"]!.ShouldNotBeEmpty(name);
        }

        var measures = (await client.CallForJsonAsync("core/getAvailableMeasures", new { includeFacility = true }))!
            .Select(x => (Name: (string)x["name"]!, Points: (int)x["points"]!))
            .ToList();
        output.WriteLine(LevelTable(entries, measures));
        output.WriteLine(PointsCheck(entries, measures));
    }

    /// <summary>One line per row and position: the level per measure (in measure order), then "what counts most".</summary>
    private static string LevelTable(List<(string Name, JToken Entry)> entries, List<(string Name, int Points)> measures)
    {
        var text = new StringBuilder();
        text.AppendLine("Levels (3 a lot, 2 some, 1 a little, . not used); measures in order:");
        text.AppendLine(string.Join(", ", measures.Select((x, i) => $"{i + 1} {x.Name}")));
        text.AppendLine($"{"sport / position",-48} {string.Join(" ", measures.Select((_, i) => (i + 1).ToString(CultureInfo.InvariantCulture).PadLeft(2)))}   counts most");
        foreach (var (name, entry) in entries)
        {
            var levels = entry["uses"]!.ToDictionary(x => (string)x["measure"]!, x => (int)x["level"]!);
            var cells = measures.Select(x => (levels.TryGetValue(x.Name, out var level) ? level.ToString(CultureInfo.InvariantCulture) : ".").PadLeft(2));
            text.AppendLine($"{name,-48} {string.Join(" ", cells)}   {string.Join(" · ", entry["countsMost"]!.Select(x => (string)x!))}");
        }

        return text.ToString();
    }

    /// <summary>Measures with sharpness points but level 0 everywhere, and the reverse (G2-C2 risks).</summary>
    private static string PointsCheck(List<(string Name, JToken Entry)> entries, List<(string Name, int Points)> measures)
    {
        var used = entries.SelectMany(x => x.Entry["uses"]!.Select(u => (string)u["measure"]!)).ToHashSet();
        var pointsNotUsed = measures.Where(x => x.Points > 0 && !used.Contains(x.Name)).Select(x => x.Name).ToList();
        var usedNoPoints = measures.Where(x => x.Points == 0 && used.Contains(x.Name)).Select(x => x.Name).ToList();
        return $"Points but level 0 everywhere: {(pointsNotUsed.Count == 0 ? "none" : string.Join(", ", pointsNotUsed))}. " +
            $"Used but 0 points: {(usedNoPoints.Count == 0 ? "none" : string.Join(", ", usedNoPoints))}.";
    }
}
