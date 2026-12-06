using Bss.Tests.Infrastructure;
using static Bss.Tests.Infrastructure.AthleteApi;

namespace Bss.Tests.Athletes;

/// <summary>Children's names never reach error answers or the logs (ExceptionMiddleware logs every error message).</summary>
[Collection(AthletesCollection.Name)]
public class AthletePrivacyTests(AthletesAppFactory factory)
{
    [Fact]
    public async Task A_refused_CreateAthlete_doesnt_echo_the_name_in_the_answer_or_the_logs()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var marker = "Zq" + Guid.NewGuid().ToString("N")[..10];

        var bodies = new List<string>
        {
            (await parent.Client.CallForErrorAsync("athletes/createAthlete", NewAthlete(name: marker + new string('x', 40)), "NameInvalid")).ToString(),
            (await parent.Client.CallForErrorAsync("athletes/createAthlete", NewAthlete(name: marker, colour: "gold"), "ColourInvalid")).ToString(),
            (await parent.Client.CallForErrorAsync("athletes/createAthlete", NewAthlete(name: marker, birthYear: DateTime.UtcNow.Year - 2), "AgeOutOfRange")).ToString(),
            (await parent.Client.CallForErrorAsync("athletes/createAthlete", NewAthlete(name: marker, consentVersion: null), "ConsentRequired")).ToString(),
        };

        var id = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: marker));
        bodies.Add((await parent.Client.CallForErrorAsync("athletes/updateAthlete",
            new { athleteId = id, name = marker, birthYear = 2010, birthMonth = 1, gender = "Nope", colour = "red", plays = Array.Empty<object>() },
            "GenderInvalid")).ToString());

        bodies.ShouldAllBe(x => !x.Contains(marker, StringComparison.OrdinalIgnoreCase));
        factory.Logs.Lines.ShouldNotContain(x => x.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }
}
