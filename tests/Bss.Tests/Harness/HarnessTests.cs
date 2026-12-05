using System.Net;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bss.Tests.Harness;

/// <summary>Checks the test harness itself: the factory, the startup jobs and the client helpers.</summary>
[Collection(AppCollection.Name)]
public class HarnessTests(BssAppFactory factory)
{
    [Fact]
    public void App_runs_in_the_Testing_environment()
    {
        factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName.ShouldBe(BssAppFactory.TestingEnvironment);
    }

    [Fact]
    public void Startup_jobs_ran_without_failures()
    {
        factory.Jobs.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task Measures_are_available_right_after_start()
    {
        var client = factory.CreateHttpsClient();

        var measures = await client.CallForJsonAsync("core/getAvailableMeasures");

        measures.ShouldNotBeNull();
        measures.Select(x => (string?)x["name"]).ShouldContain(TestCatalogue.Height);
    }

    [Fact]
    public async Task Engine_is_ready_right_after_start()
    {
        var client = factory.CreateHttpsClient();

        var results = await client.CallForJsonAsync("core/evaluateComputations", new
        {
            type = "Sport",
            measureValues = new Dictionary<string, string> { ["height"] = "150", ["age"] = "10", ["gender"] = "Male" },
        });

        results.ShouldNotBeNull();
        var sprint = results.Single(x => (string?)x["name"] == TestCatalogue.SprintSport);
        ((double)sprint["result"]!).ShouldBe(16);
    }

    [Fact]
    public async Task Signed_in_parent_and_a_second_client_keep_their_own_sessions()
    {
        var first = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var second = factory.CreateHttpsClient();

        var firstInfo = await first.Client.CallForJsonAsync("identity/getUserInfo");
        firstInfo!["email"]!.ToString().ShouldBe(first.Email);
        firstInfo["roles"]!.Select(x => x.ToString()).ShouldBe(["User"]);

        using (var signedOut = await second.CallAsync("identity/getUserInfo"))
        {
            signedOut.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var secondParent = await second.SignInAsNewParentAsync();
        (await second.CallForJsonAsync("identity/getUserInfo"))!["email"]!.ToString().ShouldBe(secondParent.Email);
        (await first.Client.CallForJsonAsync("identity/getUserInfo"))!["email"]!.ToString().ShouldBe(first.Email);
    }

    [Fact]
    public async Task Signed_in_parent_can_evaluate_user_only_metrics()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        var results = await parent.Client.CallForJsonAsync("core/evaluateComputations", new
        {
            type = "Metric",
            measureValues = new Dictionary<string, string> { ["height"] = "200", ["weight"] = "80" },
        });

        var bmi = results!.Single(x => (string?)x["name"] == TestCatalogue.BmiMetric);
        ((double)bmi["result"]!).ShouldBe(20);
    }

    [Fact]
    public void No_email_is_sent_by_the_harness()
    {
        factory.Email.Sent.ShouldBeEmpty();
    }
}
