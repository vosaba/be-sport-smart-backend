using Bss.Core.Engine.Services.MeasurePoints;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Engine;

/// <summary>
/// Scorecard API on GetAvailableMeasures (01-base B2): facility measures hidden by default, returned flagged with
/// includeFacility; whole-number points per measure that add up to exactly 100.
/// </summary>
[Collection(AthletesCollection.Name)]
public class MeasurePointsTests(AthletesAppFactory factory)
{
    // See AthletesTestCatalogue: 14 uses; height 3, gender 2, nine measures 1 each, the rest 0.
    // 100 × 3/14 = 21.43, 100 × 2/14 = 14.29, 100 × 1/14 = 7.14: floors add up to 98; the two points left go to the
    // largest remainders (height .43, gender .29).
    private static readonly Dictionary<string, int> ExpectedPoints = new()
    {
        [C.Age] = 7, [C.Gender] = 15, [C.Height] = 22, [C.WingSpan] = 7, [C.Weight] = 7, [C.Somatotype] = 7,
        [C.Jawline] = 0, [C.BloodType] = 0, [C.RestingHr] = 7, [C.LongJump] = 7, [C.ShuttleRun] = 7, [C.Throw] = 7,
        [C.Kick] = 7, [C.BoneAge] = 0, [C.Grip] = 0,
    };

    [Fact]
    public async Task By_default_facility_measures_are_not_returned()
    {
        var measures = await Measures(factory.CreateHttpsClient(), includeFacility: null);

        var names = measures.Select(x => (string)x["name"]!).ToList();
        names.ShouldNotContain(C.ShuttleRun);
        names.ShouldNotContain(C.Throw);
        names.ShouldNotContain(C.Kick);
        names.ShouldContain(C.Height);
        measures.ShouldAllBe(x => (bool)x["atFacility"]! == false);
    }

    [Fact]
    public async Task With_includeFacility_they_come_flagged_atFacility_and_not_measurable()
    {
        var measures = await Measures(factory.CreateHttpsClient(), includeFacility: true);

        foreach (var name in new[] { C.ShuttleRun, C.Throw, C.Kick })
        {
            var measure = measures.Single(x => (string?)x["name"] == name);
            ((bool)measure["atFacility"]!).ShouldBeTrue();
            ((bool)measure["measurableByUser"]!).ShouldBeFalse();
        }

        measures.Where(x => (bool)x["atFacility"]!).Count().ShouldBe(3);
    }

    [Fact]
    public async Task Points_are_the_share_of_sport_entries_and_add_up_to_100()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var measures = await Measures(parent.Client, includeFacility: true);

        var points = measures.ToDictionary(x => (string)x["name"]!, x => (int)x["points"]!);
        points.ShouldBe(ExpectedPoints, ignoreOrder: true);
        points.Values.Sum().ShouldBe(100);
    }

    [Fact]
    public async Task Guests_get_the_same_points_for_the_measures_they_see()
    {
        var guest = await Measures(factory.CreateHttpsClient(), includeFacility: true);

        guest.Select(x => (string)x["name"]!).ShouldNotContain(C.Grip);
        guest.Select(x => (string)x["name"]!).ShouldNotContain(C.BoneAge);
        foreach (var measure in guest)
        {
            ((int)measure["points"]!).ShouldBe(ExpectedPoints[(string)measure["name"]!]);
        }
    }

    [Fact]
    public void Service_points_match_and_disabled_measures_get_none()
    {
        using var scope = factory.Services.CreateScope();
        var points = scope.ServiceProvider.GetRequiredService<IMeasurePointsService>().GetPoints();

        points.ShouldBe(ExpectedPoints, ignoreOrder: true);
        points.ContainsKey(C.TempTest).ShouldBeFalse();
    }

    [Fact]
    public void Sharpness_is_the_sum_of_the_points_of_the_measures_with_a_value()
    {
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IMeasurePointsService>();

        service.GetSharpness([]).ShouldBe(0);
        service.GetSharpness([C.Age, C.Gender, C.Height]).ShouldBe(7 + 15 + 22);
        service.GetSharpness([C.Height, C.Height, "unknown"]).ShouldBe(22);
        service.GetSharpness(ExpectedPoints.Keys).ShouldBe(100);
    }

    [Theory]
    [InlineData(new[] { 1, 1, 1 }, new[] { 34, 33, 33 })]
    [InlineData(new[] { 1, 1, 1, 1, 1, 1 }, new[] { 17, 17, 17, 17, 16, 16 })]
    [InlineData(new[] { 0, 3, 0, 3 }, new[] { 0, 50, 0, 50 })]
    [InlineData(new[] { 2, 1 }, new[] { 67, 33 })]
    [InlineData(new[] { 1, 2 }, new[] { 33, 67 })]
    [InlineData(new[] { 5 }, new[] { 100 })]
    [InlineData(new[] { 0, 0 }, new[] { 0, 0 })]
    public void Largest_remainder_rounding_breaks_ties_by_order(int[] weights, int[] expected)
    {
        var named = weights.Select((w, i) => ($"m{i}", w)).ToList();

        var result = MeasurePointsService.LargestRemainder(named, 100);

        named.Select(x => result[x.Item1]).ShouldBe(expected);
    }

    [Fact]
    public void Largest_remainder_always_sums_to_the_total()
    {
        var random = new Random(20261205);
        for (var run = 0; run < 500; run++)
        {
            var weights = Enumerable.Range(0, random.Next(1, 20)).Select(i => ($"m{i}", random.Next(0, 50))).ToList();
            if (weights.All(x => x.Item2 == 0))
            {
                continue;
            }

            MeasurePointsService.LargestRemainder(weights, 100).Values.Sum().ShouldBe(100);
        }
    }

    [Theory]
    [InlineData("Infinity")]
    [InlineData("1e400")]
    [InlineData("NaN")]
    public void A_measure_without_a_maximum_refuses_infinite_values(string value)
    {
        var service = factory.Services.GetRequiredService<IMeasureValueService>();

        Should.Throw<OperationException>(() => service
            .GetValidMeasureValues(new Dictionary<string, string> { [C.WingSpan] = value })
            .ToList());
    }

    [Fact]
    public async Task Error_answers_keep_todays_fields_and_add_code_and_errorData()
    {
        var client = factory.CreateHttpsClient();

        var body = await client.CallForErrorAsync("core/evaluateComputations", new
        {
            type = "Sport",
            measureValues = new Dictionary<string, string> { [C.Gender] = "male" },
        }, OperationErrorCodes.InvalidRequest);

        body.Properties().Select(x => x.Name).ShouldBe(
            ["errorCode", "errorMessage", "errorDetails", "detail", "code", "errorData"], ignoreOrder: true);
        body["errorData"].ShouldBeOfType<JObject>();
    }

    private static async Task<List<JToken>> Measures(HttpClient client, bool? includeFacility)
    {
        object body = includeFacility is null ? new { } : new { includeFacility };
        return (await client.CallForJsonAsync("core/getAvailableMeasures", body))!.ToList();
    }
}
