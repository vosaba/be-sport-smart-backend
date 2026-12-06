using System.Net;
using System.Text;
using Bss.Infrastructure.RateLimiting;
using Bss.Infrastructure.RateLimiting.Abstractions;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.RateLimiting;

/// <summary>G5-C1: named fixed-window policies per client address, 429 with Retry-After and CORS headers.</summary>
[Collection(RateLimitCollection.Name)]
public class RateLimitTests(RateLimitAppFactory factory)
{
    private const int SignInLimit = 10;

    [Fact]
    public async Task Eleventh_call_in_a_minute_gets_429_with_Retry_After_and_CORS_headers()
    {
        var client = factory.CreateHttpsClient();
        const string address = "203.0.113.10";

        for (var i = 0; i < SignInLimit; i++)
        {
            using var ok = await CallProbeAsync(client, address);
            ok.StatusCode.ShouldBe(HttpStatusCode.OK, $"call {i + 1}");
        }

        using var refused = await CallProbeAsync(client, address, origin: BssAppFactory.AllowedTestOrigin);

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        var retryAfter = int.Parse(refused.Headers.GetValues("Retry-After").Single());
        retryAfter.ShouldBeInRange(1, 60);
        refused.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(BssAppFactory.AllowedTestOrigin);
        var body = JToken.Parse(await refused.Content.ReadAsStringAsync());
        ((string?)body["code"]).ShouldBe(RateLimitPolicies.RejectedErrorCode);
        ((string?)body["errorData"]!["retryAfterSeconds"]).ShouldBe(retryAfter.ToString());
    }

    [Fact]
    public async Task Another_address_is_not_limited()
    {
        var client = factory.CreateHttpsClient();

        await UseUpAsync(client, "203.0.113.20");

        using var other = await CallProbeAsync(client, "203.0.113.21");
        other.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Two_addresses_in_one_IPv6_64_share_a_bucket()
    {
        var client = factory.CreateHttpsClient();

        await UseUpAsync(client, "2001:db8:1:2::1");

        using var sameHome = await CallProbeAsync(client, "2001:db8:1:2:ffff:aaaa:bbbb:2");
        sameHome.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        using var otherHome = await CallProbeAsync(client, "2001:db8:1:3::1");
        otherHome.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_the_address_the_front_end_added_counts()
    {
        // App Service appends the address it sees; earlier values come from the client and are ignored.
        var client = factory.CreateHttpsClient();

        await UseUpAsync(client, "198.51.100.1, 203.0.113.30");

        using var spoofed = await CallProbeAsync(client, "198.51.100.2, 203.0.113.30");
        spoofed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Commands_without_a_policy_are_not_limited()
    {
        var client = factory.CreateHttpsClient();

        for (var i = 0; i < SignInLimit + 5; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/core/getAvailableMeasures")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("X-Forwarded-For", "203.0.113.40");
            using var response = await client.SendAsync(request);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    private static async Task UseUpAsync(HttpClient client, string forwardedFor)
    {
        for (var i = 0; i < SignInLimit; i++)
        {
            using var ok = await CallProbeAsync(client, forwardedFor);
            ok.StatusCode.ShouldBe(HttpStatusCode.OK, $"call {i + 1}");
        }
    }

    private static Task<HttpResponseMessage> CallProbeAsync(HttpClient client, string forwardedFor, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ApiClientExtensions.ApiPrefix + RateLimitAppFactory.ProbeRoute)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (origin != null)
        {
            request.Headers.Add("Origin", origin);
        }

        return client.SendAsync(request);
    }
}

/// <summary>Limits are off in the default test app (every test client shares one address).</summary>
[Collection(AppCollection.Name)]
public class RateLimitOffTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void Partition_key_is_the_IPv4_address_or_the_IPv6_64(string address, string expected)
    {
        ClientAddress.PartitionKey(IPAddress.Parse(address)).ShouldBe(expected);
    }

    [Fact]
    public void Unknown_address_has_its_own_partition()
    {
        ClientAddress.PartitionKey(null).ShouldBe(ClientAddress.Unknown);
    }

    [Fact]
    public void Policies_have_the_scoped_limits()
    {
        RateLimitPolicies.Defaults[RateLimitPolicies.ResetRequest].ShouldBe((5, TimeSpan.FromMinutes(15)));
        RateLimitPolicies.Defaults[RateLimitPolicies.ResetConfirm].ShouldBe((10, TimeSpan.FromMinutes(15)));
        RateLimitPolicies.Defaults[RateLimitPolicies.SignIn].ShouldBe((10, TimeSpan.FromMinutes(1)));
        RateLimitPolicies.Defaults[RateLimitPolicies.SharedLink].ShouldBe((30, TimeSpan.FromMinutes(1)));
        RateLimitPolicies.Defaults[RateLimitPolicies.Unsubscribe].ShouldBe((10, TimeSpan.FromMinutes(1)));
    }
}
