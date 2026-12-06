using System.Net;
using System.Text;
using Bss.Athletes.Services;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.RateLimiting;

/// <summary>G6-C5: GetSharedAthlete takes 30 requests a minute per client address (policy shared-link), then 429.</summary>
[Collection(RateLimitCollection.Name)]
public class SharedLinkRateLimitTests(RateLimitAppFactory factory)
{
    private const int Limit = 30;

    [Fact]
    public async Task The_31st_open_in_a_minute_from_one_address_gets_429_and_another_address_doesnt()
    {
        RateLimitPolicies.Defaults[RateLimitPolicies.SharedLink].ShouldBe((Limit, TimeSpan.FromMinutes(1)));
        var client = factory.CreateHttpsClient();
        var code = new ShareCodes(new CryptoShareCodeRandom()).NewCode();
        const string address = "203.0.113.60";

        for (var i = 0; i < Limit; i++)
        {
            using var response = await OpenAsync(client, address, code);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"open {i + 1}");
        }

        using var refused = await OpenAsync(client, address, code);
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        int.Parse(refused.Headers.GetValues("Retry-After").Single()).ShouldBeInRange(1, 60);
        ((string?)JToken.Parse(await refused.Content.ReadAsStringAsync())["code"]).ShouldBe(RateLimitPolicies.RejectedErrorCode);

        // Malformed codes count too: they are refused after the limiter.
        using var malformed = await OpenAsync(client, address, "x");
        malformed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        using var other = await OpenAsync(client, "203.0.113.61", code);
        other.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, string forwardedFor, string code)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ApiClientExtensions.ApiPrefix + "athletes/getSharedAthlete")
        {
            Content = new StringContent(JsonConvert.SerializeObject(new { code }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }
}
