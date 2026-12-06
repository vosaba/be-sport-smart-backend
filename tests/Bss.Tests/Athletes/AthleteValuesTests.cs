using System.Net;
using Bss.Dal;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Athletes;

/// <summary>SaveAthleteValues and GetAthleteValues: what is stored, what is refused, latest and history.</summary>
[Collection(AthletesCollection.Name)]
public class AthleteValuesTests(AthletesAppFactory factory)
{
    private async Task<(HttpClient Client, Guid Id)> NewAthleteAsync(int birthYearsAgo = 12, int birthMonth = 3, string gender = "Female")
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync(NewAthlete(birthYear: DateTime.UtcNow.Year - birthYearsAgo, birthMonth: birthMonth, gender: gender));
        return (parent.Client, id);
    }

    private static async Task<JObject> GetValues(HttpClient client, Guid id, bool history = false)
        => (JObject)(await client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = id, includeHistory = history }))!;

    [Fact]
    public async Task Saved_values_come_back_as_latest_with_age_and_gender_from_the_profile()
    {
        var (client, id) = await NewAthleteAsync(birthYearsAgo: 12, birthMonth: 1, gender: "Male");
        var day = Today.AddDays(-3);

        var saved = await client.SaveValuesAsync(id, Value(C.Height, " 148 ", day), Notation(C.Jawline, "NotSure", day), Value(C.Somatotype, "Mesomorph", day));

        var height = saved.Latest(C.Height)!;
        ((string)height["value"]!).ShouldBe("148");
        ((string)height["measuredOn"]!).ShouldBe(Day(day));
        ((string)height["source"]!).ShouldBe("Home");
        height["notation"]!.Type.ShouldBe(JTokenType.Null);

        var jawline = saved.Latest(C.Jawline)!;
        jawline["value"]!.Type.ShouldBe(JTokenType.Null);
        ((string)jawline["notation"]!).ShouldBe("NotSure");

        var age = saved.Latest(C.Age)!;
        ((string)age["source"]!).ShouldBe("Profile");
        age["measuredOn"]!.Type.ShouldBe(JTokenType.Null);
        var expectedAge = Bss.Athletes.Services.AgeRule.Format(Bss.Athletes.Services.AgeRule.HalfYearAge(DateTime.UtcNow.Year - 12, 1, Today));
        ((string)age["value"]!).ShouldBe(expectedAge);
        ((string)saved.Latest(C.Gender)!["value"]!).ShouldBe("Male");
        ((string)saved.Latest(C.Gender)!["source"]!).ShouldBe("Profile");

        // In measure order: age, gender, height, somatotype, jawline.
        saved["latest"]!.Select(x => (string)x["measure"]!).ShouldBe([C.Age, C.Gender, C.Height, C.Somatotype, C.Jawline]);
        saved["history"]!.Type.ShouldBe(JTokenType.Null);

        var read = await GetValues(client, id);
        read["latest"]!.ToString().ShouldBe(saved["latest"]!.ToString());
    }

    [Fact]
    public async Task The_same_measure_on_the_same_day_replaces_that_days_row()
    {
        var (client, id) = await NewAthleteAsync();

        await client.SaveValuesAsync(id, Value(C.Height, "150"));
        await client.SaveValuesAsync(id, Value(C.Height, "151"));
        await client.SaveValuesAsync(id, Notation(C.Height, "NotSure", Today.AddDays(-30)));
        await client.SaveValuesAsync(id, Value(C.Height, "145", Today.AddDays(-30)));

        var values = await GetValues(client, id, history: true);
        ((string)values.Latest(C.Height)!["value"]!).ShouldBe("151");
        var history = values["history"]!.Where(x => (string)x["measure"]! == C.Height).ToList();
        history.Select(x => (string)x["value"]!).ShouldBe(["145", "151"]);
        history.Select(x => (string)x["measuredOn"]!).ShouldBe([Day(Today.AddDays(-30)), Day(Today)]);
        history.ShouldAllBe(x => (string)x["source"]! == "Home" && x["createdAt"]!.Type == JTokenType.Date);
    }

    [Fact]
    public async Task The_latest_value_is_the_newest_day_even_when_saved_earlier()
    {
        var (client, id) = await NewAthleteAsync();

        await client.SaveValuesAsync(id, Value(C.Height, "150", Today));
        await client.SaveValuesAsync(id, Value(C.Height, "140", Today.AddDays(-10)));

        ((string)(await GetValues(client, id)).Latest(C.Height)!["value"]!).ShouldBe("150");
    }

    [Fact]
    public async Task GetAthletes_summary_counts_values_and_notations_and_lastHeightOn_ignores_notations()
    {
        var (client, id) = await NewAthleteAsync();
        await client.SaveValuesAsync(id, Value(C.Height, "150", Today.AddDays(-40)), Value(C.Weight, "40", Today.AddDays(-40)));
        await client.SaveValuesAsync(id, Notation(C.Height, "DidntTest", Today), Notation(C.BloodType, "NotSure", Today));

        var latest = (await client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.Single()["latest"]!;

        ((int)latest["valuesCount"]!).ShouldBe(1); // weight
        ((int)latest["notationsCount"]!).ShouldBe(2); // height DNT, blood type NS
        ((string)latest["lastHeightOn"]!).ShouldBe(Day(Today.AddDays(-40)));
        ((int)latest["sharpness"]!).ShouldBe(7 + 15 + 7); // age, gender, weight
    }

    [Fact]
    public async Task Blank_values_are_ignored_and_never_stored()
    {
        var (client, id) = await NewAthleteAsync();

        var saved = await client.SaveValuesAsync(id, Value(C.Height, ""), Value(C.Weight, "   "), new { measure = C.WingSpan, measuredOn = Day() });

        saved.Latest(C.Height).ShouldBeNull();
        saved.Latest(C.Weight).ShouldBeNull();
        saved.Latest(C.WingSpan).ShouldBeNull();
        (await GetValues(client, id, history: true))["history"]!.ShouldBeEmpty();
    }

    public static TheoryData<string, object, string?> Refusals() => new()
    {
        { "FacilityMeasure", Value(C.ShuttleRun, "11.8"), C.ShuttleRun },
        { "FacilityMeasure", Notation(C.Kick, "DidntTest"), C.Kick },
        { "ReadonlyMeasure", Value(C.BoneAge, "12"), C.BoneAge },
        { "ProfileMeasure", Value(C.Age, "12"), C.Age },
        { "ProfileMeasure", Value(C.Gender, "Male"), C.Gender },
        { "UnknownMeasure", Value(C.TempTest, "true"), C.TempTest },
        { "UnknownMeasure", Value("no_such_measure", "1"), "no_such_measure" },
        { "ValueInvalid", Value(C.Height, "abc"), C.Height },
        { "ValueInvalid", Value(C.Height, "300"), C.Height },
        { "ValueInvalid", Value(C.Height, "NaN"), C.Height },
        { "ValueInvalid", Value(C.WingSpan, "Infinity"), C.WingSpan },
        { "ValueInvalid", Value(C.WingSpan, "1e400"), C.WingSpan },
        { "ValueInvalid", Value(C.WingSpan, "151,5"), C.WingSpan },
        { "ValueInvalid", Value(C.Somatotype, "Medium build"), C.Somatotype },
        { "NotationInvalid", Notation(C.Height, "Maybe"), C.Height },
        { "ValueAndNotation", new { measure = C.Height, value = "150", notation = "NotSure", measuredOn = Day() }, C.Height },
        { "MeasuredOnInvalid", Value(C.Height, "150", Today.AddDays(2)), C.Height },
        { "MeasuredOnInvalid", new { measure = C.Height, value = "150" }, C.Height },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task SaveAthleteValues_refuses_with_a_clear_code_and_the_measure(string code, object value, string? measure)
    {
        var (client, id) = await NewAthleteAsync();

        var error = await client.CallForErrorAsync("athletes/saveAthleteValues", new { athleteId = id, values = new[] { value } }, code);

        ((string?)error["errorData"]!["measure"]).ShouldBe(measure);
    }

    [Fact]
    public async Task A_batch_with_one_refused_value_stores_nothing()
    {
        var (client, id) = await NewAthleteAsync();

        await client.CallForErrorAsync("athletes/saveAthleteValues",
            new { athleteId = id, values = new[] { Value(C.Height, "150"), Value(C.ShuttleRun, "12") } }, "FacilityMeasure");

        (await GetValues(client, id, history: true))["history"]!.ShouldBeEmpty();
    }

    [Fact]
    public async Task Dates_from_the_birth_month_to_tomorrow_are_accepted()
    {
        var (client, id) = await NewAthleteAsync(birthYearsAgo: 12, birthMonth: 3);
        var birthMonth = new DateOnly(DateTime.UtcNow.Year - 12, 3, 1);

        await client.SaveValuesAsync(id, Value(C.Height, "150", Today.AddDays(1)));
        await client.SaveValuesAsync(id, Value(C.Height, "60", birthMonth));

        var error = await client.CallForErrorAsync("athletes/saveAthleteValues",
            new { athleteId = id, values = new[] { Value(C.Height, "60", birthMonth.AddDays(-1)) } }, "MeasuredOnInvalid");
        ((string)error["errorData"]!["earliest"]!).ShouldBe(Day(birthMonth));
        ((string)error["errorData"]!["latest"]!).ShouldBe(Day(Today.AddDays(1)));
    }

    [Fact]
    public async Task A_measure_for_signed_in_parents_only_can_be_saved()
    {
        var (client, id) = await NewAthleteAsync();

        var saved = await client.SaveValuesAsync(id, Value(C.Grip, "30"));

        ((string)saved.Latest(C.Grip)!["value"]!).ShouldBe("30");
    }

    [Fact]
    public async Task Too_many_values_or_the_same_measure_and_day_twice_are_refused()
    {
        var (client, id) = await NewAthleteAsync();

        var many = Enumerable.Range(0, 41).Select(i => Value(C.Height, "150", Today.AddDays(-i))).ToArray();
        var error = await client.CallForErrorAsync("athletes/saveAthleteValues", new { athleteId = id, values = many }, "TooManyValues");
        ((string)error["errorData"]!["max"]!).ShouldBe("40");

        await client.CallForErrorAsync("athletes/saveAthleteValues",
            new { athleteId = id, values = new[] { Value(C.Height, "150"), Value(C.Height, "151") } }, "DuplicateValue");
    }

    [Fact]
    public async Task Quick_parallel_saves_of_one_measure_leave_one_row()
    {
        var (client, id) = await NewAthleteAsync();

        var saves = Enumerable.Range(0, 8)
            .Select(i => client.CallAsync("athletes/saveAthleteValues", new { athleteId = id, values = new[] { Value(C.Height, $"{150 + i}") } }))
            .ToList();
        var responses = await Task.WhenAll(saves);

        foreach (var response in responses)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            response.Dispose();
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        (await db.AthleteMeasureValues.CountAsync(x => x.AthleteId == id && x.MeasureName == C.Height)).ShouldBe(1);
    }
}
