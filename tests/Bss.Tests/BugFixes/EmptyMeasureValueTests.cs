using System.Net;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.BugFixes;

/// <summary>
/// Bug fix 2026-12-05: an unanswered measure (empty or blank value) counts as missing. Before the fix the
/// whole evaluation failed with 400 (an empty string is not a number, nor one of a text measure's options).
/// </summary>
[Collection(AppCollection.Name)]
public class EmptyMeasureValueTests(BssAppFactory factory)
{
    [Fact]
    public void MeasureValueService_ignores_empty_and_blank_values()
    {
        var service = factory.Services.GetRequiredService<IMeasureValueService>();

        var values = service.GetValidMeasureValues(new Dictionary<string, string>
        {
            [TestCatalogue.Age] = "10",
            [TestCatalogue.Height] = "",
            [TestCatalogue.Weight] = "   ",
            [TestCatalogue.Gender] = "",
            [TestCatalogue.Coached] = "",
        }).ToList();

        values.Select(x => x.Name).ShouldBe([TestCatalogue.Age]);
    }

    [Fact]
    public async Task Evaluation_with_an_empty_value_treats_the_measure_as_missing()
    {
        var client = factory.CreateHttpsClient();

        using var response = await client.CallAsync("core/evaluateComputations", new
        {
            type = "Sport",
            measureValues = new Dictionary<string, string>
            {
                [TestCatalogue.Age] = "10",
                [TestCatalogue.Gender] = "Male",
                [TestCatalogue.Height] = "",
            },
        });

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);

        // Every test sport needs height, so with height missing each result is NaN (not ranked).
        var results = Newtonsoft.Json.Linq.JArray.Parse(body);
        results.Select(x => (string?)x["name"]).ShouldBe([TestCatalogue.SprintSport, TestCatalogue.ReachSport], ignoreOrder: true);
        results.ShouldAllBe(x => double.IsNaN((double)x["result"]!));
    }
}
