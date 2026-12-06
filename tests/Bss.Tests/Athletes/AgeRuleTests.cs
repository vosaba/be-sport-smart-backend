using Bss.Athletes.Models;
using Bss.Athletes.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Athletes;

/// <summary>
/// The age rule against tests/fixtures/age-cases.json, the table the frontend tests too (guest card, G6), so the
/// browser and the server always agree.
/// </summary>
[Collection(AthletesCollection.Name)]
public class AgeRuleTests(AthletesAppFactory factory)
{
    public static TheoryData<string, int, int, int, int, string?, bool> Cases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "age-cases.json");
        var data = new TheoryData<string, int, int, int, int, string?, bool>();
        foreach (var c in JObject.Parse(File.ReadAllText(path))["cases"]!)
        {
            data.Add((string)c["today"]!, (int)c["birthYear"]!, (int)c["birthMonth"]!, (int)c["ageInMonths"]!,
                (int)c["ageYears"]!, (string?)c["ageForFormulas"], (bool)c["profileAllowed"]!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_shared_case_gives_the_same_ages(
        string today, int birthYear, int birthMonth, int ageInMonths, int ageYears, string? ageForFormulas, bool profileAllowed)
    {
        var day = DateOnly.Parse(today);

        AgeRule.AgeInMonths(birthYear, birthMonth, day).ShouldBe(ageInMonths);
        AgeRule.AgeYears(birthYear, birthMonth, day).ShouldBe(ageYears);

        using var scope = factory.Services.CreateScope();
        var profileMeasures = scope.ServiceProvider.GetRequiredService<ProfileMeasures>();
        var athlete = new Athlete(Guid.NewGuid(), new AthleteProfile("Case", birthYear, birthMonth, "Female", "blue", []), "test", DateTime.UtcNow);
        profileMeasures.AgeForFormulas(athlete, day).ShouldBe(ageForFormulas);
        _ = profileAllowed;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Create_accepts_exactly_the_cases_marked_profileAllowed(
        string today, int birthYear, int birthMonth, int ageInMonths, int ageYears, string? ageForFormulas, bool profileAllowed)
    {
        _ = (ageInMonths, ageYears, ageForFormulas);
        using var clock = factory.Clock.Set(DateOnly.Parse(today));
        using var scope = factory.Services.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<AthleteProfileRules>();

        if (profileAllowed)
        {
            rules.Check("Case", birthYear, birthMonth, "Female", "blue", [], existing: null).BirthYear.ShouldBe(birthYear);
        }
        else
        {
            Should.Throw<OperationException>(() => rules.Check("Case", birthYear, birthMonth, "Female", "blue", [], existing: null))
                .ErrorCode.ShouldBe(AthleteErrorCodes.AgeOutOfRange);
        }
    }

    [Fact]
    public void The_four_design_examples()
    {
        var today = new DateOnly(2026, 12, 5);

        AgeRule.AgeYears(2012, 3, today).ShouldBe(14);
        AgeRule.AgeYears(2015, 8, today).ShouldBe(11);
        AgeRule.AgeYears(2017, 1, today).ShouldBe(9);
        AgeRule.AgeYears(2020, 3, today).ShouldBe(6);
        AgeRule.Format(AgeRule.HalfYearAge(2012, 3, today)).ShouldBe("14.5");
        AgeRule.Format(AgeRule.HalfYearAge(2015, 8, today)).ShouldBe("11");
        AgeRule.Format(AgeRule.HalfYearAge(2017, 1, today)).ShouldBe("9.5");
        AgeRule.Format(AgeRule.HalfYearAge(2020, 3, today)).ShouldBe("6.5");
    }
}
