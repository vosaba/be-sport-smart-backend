using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Engine;

/// <summary>
/// G6-C3: a guest sees one projected number. The metric rows (made-up formulas from <see cref="C"/>, never the
/// production ones) start with the default availability User; the admin command UpdateComputation, sent the row as
/// GetComputation(s) gives it with only the availability changed, opens `height_at_18` to guests and leaves the
/// formula and type as they were. `bmi` and `bmi_at_18` stay for signed-in users.
/// </summary>
[Collection(AthletesCollection.Name)]
public class GuestProjectedHeightTests(AthletesAppFactory factory)
{
    private static readonly string[] MetricNames = [C.HeightAt18, C.Bmi, C.BmiAt18];

    private static readonly Dictionary<string, string> Values = new()
    {
        [C.Age] = "11", [C.Gender] = "Female", [C.Height] = "148", [C.Weight] = "38",
    };

    [Fact]
    public async Task A_guest_gets_height_at_18_and_no_BMI_once_the_metric_is_opened()
    {
        var admin = await factory.CreateHttpsClient().SignInAsNewAdminAsync(factory);
        var guest = factory.CreateHttpsClient();

        (await GuestMetricsAsync(guest)).ShouldBeEmpty("every metric starts as User: nothing for a guest");

        await SetAvailabilityAsync(admin.Client, C.HeightAt18, "NoRestriction");
        try
        {
            var metrics = await GuestMetricsAsync(guest);

            metrics.Keys.ToArray().ShouldBe([C.HeightAt18], "only the opened metric reaches a guest, never BMI");
            metrics[C.HeightAt18].ShouldBe(178, "the made-up formula is height + 30");
            (await AvailabilityOfAsync(C.Bmi)).ShouldBe(ComputationAvailability.User);
            (await AvailabilityOfAsync(C.BmiAt18)).ShouldBe(ComputationAvailability.User);
        }
        finally
        {
            await SetAvailabilityAsync(admin.Client, C.HeightAt18, "User");
        }

        (await GuestMetricsAsync(guest)).ShouldBeEmpty("setting it back to User closes it again");
    }

    [Fact]
    public async Task An_update_built_from_the_read_row_leaves_formula_and_type_as_they_were()
    {
        var admin = await factory.CreateHttpsClient().SignInAsNewAdminAsync(factory);
        var before = await ReadRowAsync(admin.Client, C.HeightAt18);

        await SetAvailabilityAsync(admin.Client, C.HeightAt18, "NoRestriction");
        try
        {
            var after = await ReadRowAsync(admin.Client, C.HeightAt18);

            after.ToString().ShouldBe(before.ToString(), "only the availability may change, and it is not part of the row read");
            ((string)after["formula"]!).ShouldBe("(context) => context.measures.height + 30");
            ((string)after["type"]!).ShouldBe("Metric");
            (await AvailabilityOfAsync(C.HeightAt18)).ShouldBe(ComputationAvailability.NoRestriction);
        }
        finally
        {
            await SetAvailabilityAsync(admin.Client, C.HeightAt18, "User");
        }

        (await AvailabilityOfAsync(C.HeightAt18)).ShouldBe(ComputationAvailability.User);
    }

    /// <summary>The numbers a guest (no cookie) gets for the three metrics, by name.</summary>
    private static async Task<Dictionary<string, double>> GuestMetricsAsync(HttpClient guest)
    {
        var result = (JArray)(await guest.CallForJsonAsync("core/evaluateComputations", new
        {
            type = "Metric",
            names = MetricNames,
            measureValues = Values,
        }))!;

        return result.ToDictionary(x => (string)x["name"]!, x => (double)x["result"]!);
    }

    /// <summary>GetComputations, narrowed to one name (the admin read; it carries no availability).</summary>
    private static async Task<JObject> ReadRowAsync(HttpClient admin, string name)
    {
        var rows = (JArray)(await admin.CallForJsonAsync("core/admin/getComputations", new { name, type = "Metric" }))!;
        var row = (JObject)rows.Single(x => (string?)x["name"] == name);
        var single = (JObject)(await admin.CallForJsonAsync("core/admin/getComputation", new { id = (Guid)row["id"]! }))!;
        single.ToString().ShouldBe(row.ToString(), "GetComputation and GetComputations give the same row");
        return single;
    }

    /// <summary>The row as GetComputation gives it, sent back unchanged except for the availability.</summary>
    private static async Task SetAvailabilityAsync(HttpClient admin, string name, string availability)
    {
        var row = await ReadRowAsync(admin, name);
        await admin.CallForJsonAsync("core/admin/updateComputation", new
        {
            id = (Guid)row["id"]!,
            type = (string)row["type"]!,
            engine = (string)row["engine"]!,
            name = (string)row["name"]!,
            formula = (string)row["formula"]!,
            disabled = (bool)row["disabled"]!,
            availability,
        });
    }

    private async Task<ComputationAvailability> AvailabilityOfAsync(string name)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        return (await db.Computations.AsNoTracking().SingleAsync(x => x.Name == name)).Availability;
    }
}
