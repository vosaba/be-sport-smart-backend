using System.Net;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Infrastructure;

/// <summary>A parent account made for one test, and the client signed in as that parent.</summary>
public sealed record TestParent(string Email, string Password, HttpClient Client);

public static class ApiClientExtensions
{
    public const string ApiPrefix = "/api/v1/";

    /// <summary>
    /// Calls a command by its route under /api/v1/, e.g. "core/evaluateComputations" or "identity/getUserInfo".
    /// Commands are POST with a JSON body unless marked [HttpGet].
    /// </summary>
    public static Task<HttpResponseMessage> CallAsync(this HttpClient client, string route, object? body = null)
    {
        var content = new StringContent(JsonConvert.SerializeObject(body ?? new { }), Encoding.UTF8, "application/json");
        return client.PostAsync(ApiPrefix + route.TrimStart('/'), content);
    }

    /// <summary>Calls a command, expects a success status, and returns the JSON answer (null when empty).</summary>
    public static async Task<JToken?> CallForJsonAsync(this HttpClient client, string route, object? body = null)
    {
        using var response = await client.CallAsync(route, body);
        var text = await response.Content.ReadAsStringAsync();

        response.IsSuccessStatusCode.ShouldBeTrue($"{route} answered {(int)response.StatusCode}: {text}");

        return string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text);
    }

    /// <summary>
    /// Signs up a new made-up parent (role User) and signs this client in as them (Identity cookie).
    /// </summary>
    public static async Task<TestParent> SignInAsNewParentAsync(this HttpClient client)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var email = $"parent-{id}@parents.test";
        var password = $"Pw-{id}-a1!";

        await client.CallForJsonAsync("identity/signUp", new { email, password });
        await client.SignInAsync(email, password);

        return new TestParent(email, password, client);
    }

    public static async Task SignInAsync(this HttpClient client, string email, string password)
    {
        using var response = await client.CallAsync("identity/signIn", new { email, password });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }
}
