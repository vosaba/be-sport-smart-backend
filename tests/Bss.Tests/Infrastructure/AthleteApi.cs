using System.Net;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Infrastructure;

/// <summary>Calls to the athlete commands (/api/v1/athletes/...).</summary>
public static class AthleteApi
{
    public static object NewAthlete(
        string name = "Robin",
        int? birthYear = null,
        int birthMonth = 3,
        string gender = "Female",
        string colour = "blue",
        object[]? plays = null,
        string? consentVersion = "2026-12-placeholder")
        => new
        {
            name,
            birthYear = birthYear ?? DateTime.UtcNow.Year - 12,
            birthMonth,
            gender,
            colour,
            plays = plays ?? [],
            consentVersion,
        };

    public static async Task<JObject> CreateAthleteAsync(this HttpClient client, object? athlete = null)
        => (JObject)(await client.CallForJsonAsync("athletes/createAthlete", athlete ?? NewAthlete()))!;

    public static async Task<Guid> CreateAthleteIdAsync(this HttpClient client, object? athlete = null)
        => (Guid)(await client.CreateAthleteAsync(athlete))["id"]!;

    public static async Task<JObject> SaveValuesAsync(this HttpClient client, Guid athleteId, params object[] values)
        => (JObject)(await client.CallForJsonAsync("athletes/saveAthleteValues", new { athleteId, values }))!;

    public static object Value(string measure, string value, DateOnly? on = null)
        => new { measure, value, measuredOn = Day(on) };

    public static object Notation(string measure, string notation, DateOnly? on = null)
        => new { measure, notation, measuredOn = Day(on) };

    public static string Day(DateOnly? on = null) => (on ?? Today).ToString("yyyy-MM-dd");

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Calls a command expecting a 400 with an error code; returns the body.</summary>
    public static async Task<JObject> CallForErrorAsync(this HttpClient client, string route, object body, string expectedCode)
    {
        using var response = await client.CallAsync(route, body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        var json = JObject.Parse(text);
        ((string?)json["code"]).ShouldBe(expectedCode, text);
        ((string?)json["errorCode"]).ShouldBe(expectedCode, text);
        return json;
    }

    public static JToken? Latest(this JObject values, string measure)
        => values["latest"]!.FirstOrDefault(x => (string?)x["measure"] == measure);
}
