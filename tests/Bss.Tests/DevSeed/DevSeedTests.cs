using System.Net;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Models;
using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Dal;
using Bss.DevSeed.Services;
using Bss.Identity.Models;
using Bss.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.DevSeed;

/// <summary>
/// The dev seed on its own test database, with a fixed clock (never the real seed day). One test class: the tests
/// build on each other's state in a fixed order (first run, second run, reseed).
/// </summary>
[Collection(DevSeedCollection.Name)]
[TestCaseOrderer("Bss.Tests.DevSeed.ByNameOrderer", "Bss.Tests")]
public class DevSeedTests(DevSeedAppFactory factory)
{
    private const string Dana = "dana.parker@bss-seed.test";
    private const string NewParent = "new.parent@bss-seed.test";
    private const string Staff = "staff@bss-seed.test";
    private static readonly DateOnly SeedDay = new(2026, 12, 5);

    private async Task<DevSeedContext> RunSeedAsync(bool reseed, DateOnly day)
    {
        using var clock = factory.Clock.Set(day);
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DevSeedRunner>().RunAsync(reseed, CancellationToken.None);
    }

    private async Task<HttpClient> SignInAsync(string emailKey, string passwordKey)
    {
        var credentials = factory.ReadCredentials();
        var client = factory.CreateHttpsClient();
        await client.SignInAsync(credentials[emailKey], credentials[passwordKey]);
        return client;
    }

    private async Task<Dictionary<string, int>> CountRowsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return new Dictionary<string, int>
        {
            ["users"] = await users.Users.CountAsync(),
            ["athletes"] = await core.Athletes.CountAsync(),
            ["values"] = await core.AthleteMeasureValues.CountAsync(),
        };
    }

    [Fact]
    public async Task T1_the_first_run_creates_the_accounts_the_family_and_marks_the_facility_measures()
    {
        // A real parent who must never be touched by the seed.
        var other = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var otherAthlete = await other.Client.CreateAthleteIdAsync(NewAthlete(name: "Leo"));
        await other.Client.SaveValuesAsync(otherAthlete, Value(C.Height, "150"));

        var context = await RunSeedAsync(reseed: false, SeedDay);

        context.Today.ShouldBe(SeedDay);
        context.IsReseed.ShouldBeFalse();
        context.Athletes.Keys.ShouldBe(["Leo", "Mia", "Ava"], ignoreOrder: true);
        factory.Recorder.Contexts.Count.ShouldBe(1);

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            (await users.GetRolesAsync((await users.FindByEmailAsync(Dana))!)).ShouldBe(["User"]);
            (await users.GetRolesAsync((await users.FindByEmailAsync(NewParent))!)).ShouldBe(["User"]);
            (await users.GetRolesAsync((await users.FindByEmailAsync(Staff))!)).ShouldBe(["Admin"]);
            (await users.FindByEmailAsync(Dana))!.Id.ShouldBe(context.ParentUserId);

            var measures = scope.ServiceProvider.GetRequiredService<ICoreDbContext>().Measures;
            (await measures.Where(x => x.Availability == MeasureAvailability.Facility).Select(x => x.Name).ToListAsync())
                .ShouldBe([C.ShuttleRun, C.Throw, C.Kick], ignoreOrder: true);
        }

        // The measure list for parents no longer offers the facility tests; with includeFacility it does.
        var guest = factory.CreateHttpsClient();
        var visible = await guest.CallForJsonAsync("core/getAvailableMeasures", new { });
        visible!.Select(x => (string)x["name"]!).ShouldNotContain(C.ShuttleRun);
        var all = await guest.CallForJsonAsync("core/getAvailableMeasures", new { includeFacility = true });
        all!.Single(x => (string?)x["name"] == C.ShuttleRun)["atFacility"]!.Value<bool>().ShouldBeTrue();

        // Dana signs in with the generated password and sees the family; only Ava is due.
        var dana = await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
        var family = (await dana.CallForJsonAsync("athletes/getAthletes"))!;
        var remeasure = (int)family["remeasureAfterDays"]!;
        var byName = family["athletes"]!.ToDictionary(x => (string)x["athlete"]!["name"]!);
        byName.Keys.ShouldBe(["Leo", "Mia", "Ava"]);
        ((string)byName["Leo"]["athlete"]!["colour"]!).ShouldBe("blue");
        ((string)byName["Leo"]["athlete"]!["plays"]![0]!["position"]!).ShouldBe("volleyball_setter");

        // Every seeded play is a sport catalogue entry (B4 checks them on create and update; the seed writes directly).
        var catalog = factory.Services.GetRequiredService<ISportCatalogService>().Get(isSignedIn: true);
        foreach (var play in byName.Values.SelectMany(x => x["athlete"]!["plays"]!))
        {
            var sport = catalog.FindSport((string)play["sport"]!);
            sport.ShouldNotBeNull();
            if (play["position"]!.Type != JTokenType.Null)
            {
                sport.FindPosition((string)play["position"]!).ShouldNotBeNull();
            }
        }
        ((int)byName["Mia"]["athlete"]!["birthMonth"]!).ShouldBe(8);
        ((string)byName["Ava"]["athlete"]!["gender"]!).ShouldBe("Female");

        var due = byName.Where(x => SeedDay.DayNumber - DateOnly.Parse((string)x.Value["latest"]!["lastHeightOn"]!).DayNumber > remeasure)
            .Select(x => x.Key).ToList();
        due.ShouldBe(["Ava"]);
        ((string)byName["Leo"]["latest"]!["lastHeightOn"]!).ShouldBe("2026-09-12");
        ((string)byName["Ava"]["latest"]!["lastHeightOn"]!).ShouldBe("2026-09-05");

        var ava = (JObject)(await dana.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = context.Athletes["Ava"].Id, includeHistory = true }))!;
        ava["history"]!.Where(x => (string?)x["measure"] == C.Height).Select(x => (string)x["measuredOn"]!)
            .ShouldBe(["2026-02-07", "2026-06-06", "2026-09-05"]);
        ((string)ava.Latest(C.WingSpan)!["notation"]!).ShouldBe("NotSure");
        var mia = (JObject)(await dana.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = context.Athletes["Mia"].Id }))!;
        ((string)mia.Latest(C.LongJump)!["measuredOn"]!).ShouldBe("2026-09-20");
        ((string)mia.Latest(C.Age)!["value"]!).ShouldBe("11");

        // The second parent has no athletes; the staff account signs in.
        var second = await SignInAsync("SEED_NEW_PARENT_EMAIL", "SEED_NEW_PARENT_PASSWORD");
        (await second.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.ShouldBeEmpty();
        await SignInAsync("SEED_STAFF_EMAIL", "SEED_STAFF_PASSWORD");

        // The other parent's athlete is as it was.
        var otherValues = (JObject)(await other.Client.CallForJsonAsync("athletes/getAthleteValues", new { athleteId = otherAthlete }))!;
        ((string)otherValues.Latest(C.Height)!["value"]!).ShouldBe("150");
    }

    /// <summary>Another parent's athlete with a read-only link (T1b), checked again after the reseed (T5b).</summary>
    private static Guid _otherLinkedAthlete;

    private async Task<List<AthleteShareLink>> LinksAsync(Guid athleteId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AthleteShareLinks.AsNoTracking()
            .Where(x => x.AthleteId == athleteId).ToListAsync();
    }

    [Fact]
    public async Task T1b_Leos_read_only_link_is_on_from_the_seed_day_and_a_second_run_touches_no_link()
    {
        var other = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        _otherLinkedAthlete = await other.Client.CreateAthleteIdAsync(NewAthlete(name: "Leo"));
        var otherCode = (string)(await other.Client.CallForJsonAsync("athletes/createAthleteShareLink", new { athleteId = _otherLinkedAthlete }))!["code"]!;
        var otherBefore = (await LinksAsync(_otherLinkedAthlete)).ShouldHaveSingleItem();

        var first = factory.Recorder.Contexts[0];
        var leoLink = (await LinksAsync(first.Athletes["Leo"].Id)).ShouldHaveSingleItem();
        leoLink.RevokedAt.ShouldBeNull();
        DateOnly.FromDateTime(leoLink.CreatedAt).ShouldBe(SeedDay);
        (await LinksAsync(first.Athletes["Mia"].Id)).ShouldBeEmpty();
        (await LinksAsync(first.Athletes["Ava"].Id)).ShouldBeEmpty();

        await RunSeedAsync(reseed: false, SeedDay.AddDays(3));

        (await LinksAsync(first.Athletes["Leo"].Id)).ShouldHaveSingleItem().Id.ShouldBe(leoLink.Id);
        var otherAfter = (await LinksAsync(_otherLinkedAthlete)).ShouldHaveSingleItem();
        (otherAfter.Id, otherAfter.CreatedAt, otherAfter.RevokedAt).ShouldBe((otherBefore.Id, otherBefore.CreatedAt, otherBefore.RevokedAt));
        using var open = await factory.CreateHttpsClient().CallAsync("athletes/getSharedAthlete", new { code = otherCode });
        open.StatusCode.ShouldBe(HttpStatusCode.OK);

        var dana = await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
        var state = (await dana.CallForJsonAsync("athletes/getAthleteShareLink", new { athleteId = first.Athletes["Leo"].Id }))!;
        ((bool)state["active"]!).ShouldBeTrue();
    }

    [Fact]
    public async Task T2_a_second_run_adds_nothing_and_keeps_the_passwords()
    {
        var before = await CountRowsAsync();
        var credentials = factory.ReadCredentials();

        var context = await RunSeedAsync(reseed: false, SeedDay.AddDays(10));

        (await CountRowsAsync()).ShouldBe(before);
        factory.ReadCredentials().ShouldBe(credentials);
        context.IsReseed.ShouldBeFalse();
        factory.Recorder.Deleted.ShouldBeEmpty();
    }

    [Fact]
    public void T3_the_credentials_file_is_owner_only_and_no_password_is_logged()
    {
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(factory.CredentialsFile).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var credentials = factory.ReadCredentials();
        credentials.Keys.ShouldBe(
            ["SEED_NEW_PARENT_EMAIL", "SEED_NEW_PARENT_PASSWORD", "SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD", "SEED_STAFF_EMAIL", "SEED_STAFF_PASSWORD"],
            ignoreOrder: true);
        credentials["SEED_PARENT_PASSWORD"].ShouldNotBe(credentials["SEED_STAFF_PASSWORD"]);

        foreach (var password in credentials.Where(x => x.Key.EndsWith("_PASSWORD")).Select(x => x.Value))
        {
            factory.Logs.Lines.ShouldNotContain(x => x.Contains(password));
        }
    }

    [Fact]
    public async Task T4_a_lost_credentials_file_gets_new_passwords_for_the_seed_accounts_only()
    {
        var before = factory.ReadCredentials();
        File.WriteAllText(factory.CredentialsFile, string.Empty);

        await RunSeedAsync(reseed: false, SeedDay);

        var after = factory.ReadCredentials();
        after["SEED_PARENT_PASSWORD"].ShouldNotBe(before["SEED_PARENT_PASSWORD"]);
        await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
    }

    [Fact]
    public async Task T5_reseed_recreates_the_accounts_dated_from_the_new_day_and_leaves_others_alone()
    {
        var other = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var otherAthlete = await other.Client.CreateAthleteIdAsync(NewAthlete(name: "Mia"));
        var credentials = factory.ReadCredentials();
        var first = factory.Recorder.Contexts[0];
        var later = SeedDay.AddDays(40);

        // Over the API, as the seed staff account (Admin).
        HttpClient staff;
        JToken answer;
        using (factory.Clock.Set(later))
        {
            staff = await SignInAsync("SEED_STAFF_EMAIL", "SEED_STAFF_PASSWORD");
            answer = (await staff.CallForJsonAsync("devSeed/reseed"))!;

            // The old staff session ended with the account.
            using var old = await staff.CallAsync("identity/getUserInfo");
            old.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        ((string)answer["seedDay"]!).ShouldBe("2027-01-14");
        var newParentId = (Guid)answer["parentUserId"]!;
        newParentId.ShouldNotBe(first.ParentUserId);
        ((JObject)answer["athletes"]!).Properties().Select(x => x.Name).ShouldBe(["Leo", "Mia", "Ava"], ignoreOrder: true);

        // Every account data contributor deleted the old seed accounts, with notifications suppressed.
        factory.Recorder.Deleted.Select(x => x.UserId).ShouldBe([first.ParentUserId, first.SecondParentUserId, first.StaffUserId], ignoreOrder: true);
        factory.Recorder.Deleted.ShouldAllBe(x => x.Suppressed);
        factory.Recorder.Contexts.Last().IsReseed.ShouldBeTrue();

        using (var scope = factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            (await core.Athletes.CountAsync(x => x.ParentUserId == first.ParentUserId)).ShouldBe(0);
            (await core.Athletes.CountAsync(x => x.ParentUserId == newParentId)).ShouldBe(3);
            (await core.Athletes.CountAsync(x => x.Id == otherAthlete)).ShouldBe(1);
        }

        // Same passwords; dates moved with the seed day, so still only Ava is due.
        factory.ReadCredentials().ShouldBe(credentials);
        var dana = await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
        var family = (await dana.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!;
        family.Select(x => (string)x["latest"]!["lastHeightOn"]!).ShouldBe(["2026-10-22", "2026-10-22", "2026-10-15"]);

        (await other.Client.CallForJsonAsync("athletes/getAthletes"))!["athletes"]!.Count().ShouldBe(1);
    }

    [Fact]
    public async Task T5b_after_a_reseed_the_new_Leo_has_a_new_link_and_other_links_are_untouched()
    {
        var oldLeo = factory.Recorder.Contexts[0].Athletes["Leo"].Id;
        var newContext = factory.Recorder.Contexts.Last();
        newContext.IsReseed.ShouldBeTrue();

        (await LinksAsync(oldLeo)).ShouldBeEmpty();
        var link = (await LinksAsync(newContext.Athletes["Leo"].Id)).ShouldHaveSingleItem();
        link.RevokedAt.ShouldBeNull();
        DateOnly.FromDateTime(link.CreatedAt).ShouldBe(newContext.Today);
        (await LinksAsync(_otherLinkedAthlete)).ShouldHaveSingleItem().RevokedAt.ShouldBeNull();
    }

    [Fact]
    public async Task T6_reseed_is_for_Admin_only()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();

        using var response = await parent.Client.CallAsync("devSeed/reseed");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task T7_the_seed_parent_is_named_Dana_Parker_and_a_rename_survives_the_next_start()
    {
        var dana = await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
        var account = (await dana.CallForJsonAsync("identity/getAccount"))!;
        ((string?)account["displayName"]).ShouldBe("Dana Parker");
        ((string?)account["email"]).ShouldBe(Dana);
        ((bool)account["hasPassword"]!).ShouldBeTrue();

        // Only the seed parent gets a name.
        var second = await SignInAsync("SEED_NEW_PARENT_EMAIL", "SEED_NEW_PARENT_PASSWORD");
        (await second.CallForJsonAsync("identity/getAccount"))!["displayName"]!.Type.ShouldBe(JTokenType.Null);

        // A rename survives a find-or-create run (a restart); a reseed brings the name back.
        await dana.CallForJsonAsync("identity/updateProfile", new { displayName = "Dana P." });
        await RunSeedAsync(reseed: false, SeedDay);
        ((string?)(await dana.CallForJsonAsync("identity/getAccount"))!["displayName"]).ShouldBe("Dana P.");

        await RunSeedAsync(reseed: true, SeedDay);
        dana = await SignInAsync("SEED_PARENT_EMAIL", "SEED_PARENT_PASSWORD");
        ((string?)(await dana.CallForJsonAsync("identity/getAccount"))!["displayName"]).ShouldBe("Dana Parker");
    }

    [Theory]
    [InlineData(true, "Development", true)]
    [InlineData(true, "Testing", true)]
    [InlineData(true, "Production", false)]
    [InlineData(true, "Staging", false)]
    [InlineData(false, "Development", false)]
    [InlineData(false, "Testing", false)]
    public void The_gate_opens_only_when_enabled_in_Development_or_Testing(bool enabled, string environment, bool open)
        => DevSeedGate.IsAllowed(enabled, environment).ShouldBe(open);
}

/// <summary>Runs a class's tests in name order (T1, T2 ...), for tests that build on each other's state.</summary>
public sealed class ByNameOrderer : Xunit.Sdk.ITestCaseOrderer
{
    public IEnumerable<TTestCase> OrderTestCases<TTestCase>(IEnumerable<TTestCase> testCases)
        where TTestCase : Xunit.Abstractions.ITestCase
        => testCases.OrderBy(x => x.TestMethod.Method.Name, StringComparer.Ordinal);
}
