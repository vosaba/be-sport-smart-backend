using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Athletes;

/// <summary>EvaluateAthlete and the evaluation service behind it.</summary>
[Collection(AthletesCollection.Name)]
public class AthleteEvaluationTests(AthletesAppFactory factory)
{
    private static async Task<JObject> Evaluate(HttpClient client, Guid id)
        => (JObject)(await client.CallForJsonAsync("athletes/evaluateAthlete", new { athleteId = id }))!;

    private static double Result(JObject evaluation, string area, string name)
        => (double)evaluation[area]!.Single(x => (string?)x["name"] == name)["result"]!;

    [Fact]
    public async Task One_response_with_sports_metrics_and_sharpness_that_equals_the_stateless_evaluation()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var birthYear = DateTime.UtcNow.Year - 12;
        var id = await parent.Client.CreateAthleteIdAsync(NewAthlete(birthYear: birthYear, birthMonth: 1, gender: "Male"));
        await parent.Client.SaveValuesAsync(id,
            Value(C.Height, "150", Today.AddDays(-5)), Value(C.Weight, "40", Today.AddDays(-5)), Value(C.WingSpan, "152"),
            Value(C.Somatotype, "Mesomorph"), Value(C.LongJump, "160"), Value(C.RestingHr, "70"), Notation(C.BloodType, "NotSure"));

        var evaluation = await Evaluate(parent.Client, id);

        ((Guid)evaluation["athleteId"]!).ShouldBe(id);
        evaluation["profileWarnings"]!.ShouldBeEmpty();
        evaluation["sports"]!.Select(x => (string)x["name"]!).ShouldBe(C.Sports, ignoreOrder: true);
        evaluation["metrics"]!.Select(x => (string)x["name"]!).ShouldBe([C.Bmi, C.BmiAt18, C.HeightAt18], ignoreOrder: true);
        ((int)evaluation["sharpness"]!).ShouldBe(7 + 15 + 22 + 7 + 7 + 7 + 7 + 7); // age gender height wing weight somatotype jump pulse

        var age = AgeRule.Format(AgeRule.HalfYearAge(birthYear, 1, Today));
        var measureValues = new Dictionary<string, string>
        {
            [C.Age] = age, [C.Gender] = "Male", [C.Height] = "150", [C.Weight] = "40", [C.WingSpan] = "152",
            [C.Somatotype] = "Mesomorph", [C.LongJump] = "160", [C.RestingHr] = "70",
        };
        var sports = (await parent.Client.CallForJsonAsync("core/evaluateComputations", new { type = "Sport", measureValues }))!;
        var metrics = (await parent.Client.CallForJsonAsync("core/evaluateComputations", new { type = "Metric", measureValues, names = new[] { C.Bmi, C.BmiAt18, C.HeightAt18 } }))!;

        evaluation["sports"]!.ToString().ShouldBe(sports.ToString());
        evaluation["metrics"]!.ToString().ShouldBe(metrics.ToString());
        Result(evaluation, "sports", C.Setter).ShouldBe(300 - 150 - double.Parse(age, System.Globalization.CultureInfo.InvariantCulture));
        double.IsNaN(Result(evaluation, "sports", C.Sprint)).ShouldBeTrue(); // shuttle run is a coach measure
        ((string)evaluation["sports"]!.First(x => (string?)x["name"] == C.Sprint)["result"]!).ShouldBe("NaN");
    }

    [Fact]
    public async Task A_latest_notation_leaves_the_measure_missing()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        await parent.Client.SaveValuesAsync(id, Value(C.Height, "150", Today.AddDays(-20)), Value(C.WingSpan, "150", Today.AddDays(-20)));

        double.IsNaN(Result(await Evaluate(parent.Client, id), "sports", C.Swimming)).ShouldBeFalse();

        await parent.Client.SaveValuesAsync(id, Notation(C.Height, "NotSure"));
        var evaluation = await Evaluate(parent.Client, id);

        double.IsNaN(Result(evaluation, "sports", C.Swimming)).ShouldBeTrue();
        ((int)evaluation["sharpness"]!).ShouldBe(7 + 15 + 7); // height NS doesn't count
    }

    [Fact]
    public async Task An_age_outside_the_options_is_left_out_with_a_warning()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync(NewAthlete(birthYear: DateTime.UtcNow.Year - 6, birthMonth: DateTime.UtcNow.Month));
        await parent.Client.SaveValuesAsync(id, Value(C.Height, "120"), Value(C.WingSpan, "121"));

        var evaluation = await Evaluate(parent.Client, id);

        evaluation["profileWarnings"]!.Select(x => (string)x!).ShouldBe(["ageOutOfRange"]);
        double.IsNaN(Result(evaluation, "sports", C.Setter)).ShouldBeTrue(); // needs age
        double.IsNaN(Result(evaluation, "sports", C.Swimming)).ShouldBeFalse(); // doesn't
        ((int)evaluation["sharpness"]!).ShouldBe(7 + 15 + 22 + 7); // the age box is still filled from the profile

        var values = (JObject)(await parent.Client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = id }))!;
        ((string)values.Latest(C.Age)!["value"]!).ShouldBe("6");
        ((string)values.Latest(C.Age)!["source"]!).ShouldBe("Profile");
    }

    [Fact]
    public async Task An_athlete_who_ages_out_keeps_working_and_can_still_be_edited()
    {
        var created = new DateOnly(2026, 12, 5);
        var parent = factory.CreateHttpsClient();
        Guid id;
        TestParent account;

        using (factory.Clock.Set(created))
        {
            account = await parent.SignInAsNewParentAsync();
            id = await parent.CreateAthleteIdAsync(NewAthlete(birthYear: 2008, birthMonth: 12)); // 18 exactly
            (await Evaluate(parent, id))["profileWarnings"]!.ShouldBeEmpty();
        }

        using (factory.Clock.Set(created.AddMonths(7)))
        {
            await parent.SignInAsync(account.Email, account.Password);

            (await Evaluate(parent, id))["profileWarnings"]!.Select(x => (string)x!).ShouldBe(["ageOutOfRange"]);

            var update = new { athleteId = id, name = "Robin", birthYear = 2008, birthMonth = 12, gender = "Female", colour = "purple", plays = Array.Empty<object>() };
            ((string)(await parent.CallForJsonAsync("athletes/updateAthlete", update))!["colour"]!).ShouldBe("purple");

            await parent.CallForErrorAsync("athletes/updateAthlete",
                new { athleteId = id, name = "Robin", birthYear = 2008, birthMonth = 11, gender = "Female", colour = "purple", plays = Array.Empty<object>() },
                "AgeOutOfRange");
        }
    }

    [Fact]
    public async Task Coach_values_are_written_by_the_writer_shown_as_Coach_and_used_in_evaluation()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();
        await parent.Client.SaveValuesAsync(id, Value(C.LongJump, "160"));
        var before = await Evaluate(parent.Client, id);

        using (var scope = factory.Services.CreateScope())
        {
            var athlete = await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.SingleAsync(x => x.Id == id);
            var writer = scope.ServiceProvider.GetRequiredService<IAthleteValueWriter>();
            await writer.WriteAsync(athlete,
                [new AthleteValueInput(C.ShuttleRun, "11.8", null, Today), new AthleteValueInput(C.Kick, null, "DidntTest", Today)],
                ValueSource.Coach, CancellationToken.None);
        }

        var values = (JObject)(await parent.Client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = id }))!;
        ((string)values.Latest(C.ShuttleRun)!["source"]!).ShouldBe("Coach");
        ((string)values.Latest(C.ShuttleRun)!["measuredOn"]!).ShouldBe(Day());
        ((string)values.Latest(C.Kick)!["notation"]!).ShouldBe("DidntTest");

        var after = await Evaluate(parent.Client, id);
        double.IsNaN(Result(before, "sports", C.Sprint)).ShouldBeTrue();
        Result(after, "sports", C.Sprint).ShouldBe(11.8 * 10 - 16, 1e-9);
        ((int)after["sharpness"]!).ShouldBe((int)before["sharpness"]! + 7);

        // A parent still can't save a facility measure.
        await parent.Client.CallForErrorAsync("athletes/saveAthleteValues",
            new { athleteId = id, values = new[] { Value(C.ShuttleRun, "11") } }, "FacilityMeasure");
    }

    [Fact]
    public async Task The_coach_path_still_refuses_age_and_gender()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var id = await parent.Client.CreateAthleteIdAsync();

        using var scope = factory.Services.CreateScope();
        var athlete = await scope.ServiceProvider.GetRequiredService<IAthletesDbContext>().Athletes.SingleAsync(x => x.Id == id);
        var writer = scope.ServiceProvider.GetRequiredService<IAthleteValueWriter>();

        var error = await Should.ThrowAsync<Bss.Infrastructure.Errors.Abstractions.OperationException>(() =>
            writer.WriteAsync(athlete, [new AthleteValueInput(C.Age, "12", null, Today)], ValueSource.Coach, CancellationToken.None));
        error.ErrorCode.ShouldBe(AthleteErrorCodes.ProfileMeasure);
    }
}
