using System.Net;
using System.Security.Cryptography;
using System.Text;
using Bss.Athletes.Abstractions;
using Bss.Athletes.Services;
using Bss.Dal;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using static Bss.Tests.Infrastructure.AthleteApi;
using C = Bss.Tests.Infrastructure.AthletesTestCatalogue;

namespace Bss.Tests.Athletes;

/// <summary>
/// G6-C5: the read-only link. A parent creates, reads the state of and turns off a link per athlete; anyone with the
/// code reads that athlete's card without signing in, and nothing more; only the code's SHA-256 is stored.
/// </summary>
[Collection(ShareLinkCollection.Name)]
public class ShareLinkTests(ShareLinkAppFactory factory)
{
    private const string Get = "athletes/getAthleteShareLink";
    private const string Create = "athletes/createAthleteShareLink";
    private const string Revoke = "athletes/revokeAthleteShareLink";
    private const string Shared = "athletes/getSharedAthlete";

    private static readonly int ThisYear = DateTime.UtcNow.Year;

    private sealed record Family(TestParent Parent, Guid LeoId, Guid MiaId, string LeoName, string MiaName);

    /// <summary>A parent with Leo (14, plays volleyball as setter, several values) and Mia (11).</summary>
    private async Task<Family> NewFamilyAsync()
    {
        var parent = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var leoName = "Leo" + Guid.NewGuid().ToString("N")[..8];
        var miaName = "Mia" + Guid.NewGuid().ToString("N")[..8];

        var leo = await parent.Client.CreateAthleteIdAsync(NewAthlete(
            name: leoName, birthYear: ThisYear - 14, birthMonth: 1, gender: "Male",
            plays: [new { sport = "volleyball", position = C.Setter }]));
        await parent.Client.SaveValuesAsync(leo,
            Value(C.Height, "168", Today.AddDays(-40)),
            Value(C.Weight, "55", Today.AddDays(-40)),
            Value(C.WingSpan, "171", Today.AddDays(-40)),
            Notation(C.BloodType, "NotSure", Today.AddDays(-40)),
            Value(C.Grip, "31", Today.AddDays(-40)));
        await parent.Client.SaveValuesAsync(leo, Value(C.Height, "172", Today.AddDays(-5)));

        var mia = await parent.Client.CreateAthleteIdAsync(NewAthlete(name: miaName, birthYear: ThisYear - 11, gender: "Female", colour: "red"));
        await parent.Client.SaveValuesAsync(mia, Value(C.Height, "149"), Value(C.LongJump, "333"));

        return new Family(parent, leo, mia, leoName, miaName);
    }

    private static async Task<string> CreateLinkAsync(HttpClient client, Guid athleteId, bool replace = false)
    {
        var created = (JObject)(await client.CallForJsonAsync(Create, new { athleteId, replace }))!;
        return (string)created["code"]!;
    }

    /// <summary>GetSharedAthlete from a client that has never signed in (no cookie).</summary>
    private async Task<HttpResponseMessage> OpenAsync(object? code)
        => await factory.CreateHttpsClient().CallAsync(Shared, new { code });

    private async Task<JObject> OpenOkAsync(string code)
    {
        using var response = await OpenAsync(code);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return JObject.Parse(text);
    }

    private async Task<string> OpenNotFoundAsync(object? code)
    {
        using var response = await OpenAsync(code);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound, text);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.GetValues("X-Robots-Tag").Single().ShouldBe("noindex, nofollow");
        return text;
    }

    private static string NewUnknownCode() => new ShareCodes(new CryptoShareCodeRandom()).NewCode();

    // ---- Codes ----

    [Fact]
    public void The_app_makes_codes_from_the_cryptographic_random_source()
    {
        using var scope = factory.Services.CreateScope();

        scope.ServiceProvider.GetRequiredService<IShareCodeRandom>().ShouldBeOfType<CryptoShareCodeRandom>();
    }

    [Fact]
    public async Task The_database_keeps_only_the_SHA256_of_the_code()
    {
        var family = await NewFamilyAsync();
        var code = await CreateLinkAsync(family.Parent.Client, family.LeoId);

        using var scope = factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var link = await core.AthleteShareLinks.SingleAsync(x => x.AthleteId == family.LeoId);
        link.CodeHash.ShouldBe(SHA256.HashData(Encoding.ASCII.GetBytes(code)));

        var row = await core.Database
            .SqlQuery<string>($"""SELECT row_to_json(t)::text AS "Value" FROM "AthleteShareLinks" t WHERE t."AthleteId" = {family.LeoId}""")
            .SingleAsync();
        row.ShouldNotContain(code);
        row.ShouldNotContain(code.Replace('-', '+').Replace('_', '/'));
    }

    // ---- The parent's commands ----

    [Fact]
    public async Task Create_answers_the_code_once_and_the_state_never_shows_it()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;

        var none = (JObject)(await client.CallForJsonAsync(Get, new { athleteId = family.LeoId }))!;
        none.Properties().Select(x => x.Name).ShouldBe(["active", "createdAt"]);
        ((bool)none["active"]!).ShouldBeFalse();
        none["createdAt"]!.Type.ShouldBe(JTokenType.Null);

        using var response = await client.CallAsync(Create, new { athleteId = family.LeoId });
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var created = JObject.Parse(text);
        created.Properties().Select(x => x.Name).ShouldBe(["code", "createdAt"]);
        var code = (string)created["code"]!;
        code.Length.ShouldBe(22);
        ((DateTime)created["createdAt"]!).ShouldBe(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        var state = (JObject)(await client.CallForJsonAsync(Get, new { athleteId = family.LeoId }))!;
        state.Properties().Select(x => x.Name).ShouldBe(["active", "createdAt"]);
        ((bool)state["active"]!).ShouldBeTrue();
        ((DateTime)state["createdAt"]!).ShouldBe((DateTime)created["createdAt"]!);
        state.ToString().ShouldNotContain(code);
    }

    [Fact]
    public async Task Create_twice_keeps_the_link_revoke_stops_it_at_once_and_a_new_link_has_a_new_code()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;
        var first = await CreateLinkAsync(client, family.LeoId);

        // A second create without replace keeps the link that is on.
        var refused = await client.CallForErrorAsync(Create, new { athleteId = family.LeoId }, AthleteErrorCodes.ShareLinkActive);
        ((string?)refused["errorData"]!["createdOn"]).ShouldBe(Day(DateOnly.FromDateTime(DateTime.UtcNow)));
        refused.ToString().ShouldNotContain(first);
        await OpenOkAsync(first);

        // Revoke: 204, empty body, the code answers 404 at once.
        using (var revoked = await client.CallAsync(Revoke, new { athleteId = family.LeoId }))
        {
            revoked.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await revoked.Content.ReadAsStringAsync()).ShouldBeEmpty();
        }

        await OpenNotFoundAsync(first);
        ((bool)(await client.CallForJsonAsync(Get, new { athleteId = family.LeoId }))!["active"]!).ShouldBeFalse();

        // Idempotent.
        using (var again = await client.CallAsync(Revoke, new { athleteId = family.LeoId }))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // A new link: a new code; the old one stays off.
        var second = await CreateLinkAsync(client, family.LeoId);
        second.ShouldNotBe(first);
        await OpenOkAsync(second);
        await OpenNotFoundAsync(first);
    }

    [Fact]
    public async Task Replace_turns_the_old_link_off_and_answers_a_new_code()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;
        var first = await CreateLinkAsync(client, family.LeoId);

        var second = await CreateLinkAsync(client, family.LeoId, replace: true);

        second.ShouldNotBe(first);
        await OpenNotFoundAsync(first);
        await OpenOkAsync(second);

        using var scope = factory.Services.CreateScope();
        var links = await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AthleteShareLinks
            .Where(x => x.AthleteId == family.LeoId).ToListAsync();
        links.Count.ShouldBe(2);
        links.Count(x => x.RevokedAt == null).ShouldBe(1);
    }

    [Fact]
    public async Task Parent_B_cant_read_create_or_revoke_parent_As_link()
    {
        var a = await NewFamilyAsync();
        var b = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var code = await CreateLinkAsync(a.Parent.Client, a.LeoId);

        foreach (var (route, body) in new (string, object)[]
                 {
                     (Get, new { athleteId = a.LeoId }),
                     (Create, new { athleteId = a.LeoId }),
                     (Create, new { athleteId = a.LeoId, replace = true }),
                     (Create, new { athleteId = a.MiaId }),
                     (Revoke, new { athleteId = a.LeoId }),
                 })
        {
            using var response = await b.Client.CallAsync(route, body);
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{route}: {text}");
            text.ShouldNotContain(code);
        }

        // A's link still works, and B made none for Mia.
        await OpenOkAsync(code);
        ((bool)(await a.Parent.Client.CallForJsonAsync(Get, new { athleteId = a.LeoId }))!["active"]!).ShouldBeTrue();
        ((bool)(await a.Parent.Client.CallForJsonAsync(Get, new { athleteId = a.MiaId }))!["active"]!).ShouldBeFalse();
    }

    [Theory]
    [InlineData(Get)]
    [InlineData(Create)]
    [InlineData(Revoke)]
    public async Task The_parents_commands_need_a_signed_in_parent(string route)
    {
        var family = await NewFamilyAsync();

        using var response = await factory.CreateHttpsClient().CallAsync(route, new { athleteId = family.LeoId });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ---- What the link shows ----

    [Fact]
    public async Task The_link_answers_exactly_the_card_with_weight_private_and_nothing_of_the_parent_or_a_sibling()
    {
        var family = await NewFamilyAsync();
        var code = await CreateLinkAsync(family.Parent.Client, family.LeoId);

        using var response = await OpenAsync(code);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.GetValues("X-Robots-Tag").Single().ShouldBe("noindex, nofollow");
        var shared = JObject.Parse(text);

        shared.Properties().Select(x => x.Name).ShouldBe(["athlete", "measures", "values", "sports", "sharpness", "profileWarnings"]);

        var athlete = (JObject)shared["athlete"]!;
        athlete.Properties().Select(x => x.Name).ShouldBe(["name", "age", "gender", "colour", "plays"]);
        ((string?)athlete["name"]).ShouldBe(family.LeoName);
        ((int)athlete["age"]!).ShouldBe(AgeRule.AgeYears(ThisYear - 14, 1, DateOnly.FromDateTime(DateTime.UtcNow)));
        ((string?)athlete["gender"]).ShouldBe("Male");
        ((string?)athlete["colour"]).ShouldBe("blue");
        var play = (JObject)athlete["plays"]!.ShouldHaveSingleItem();
        play.Properties().Select(x => x.Name).ShouldBe(["sport", "position"]);
        ((string?)play["sport"]).ShouldBe("volleyball");
        ((string?)play["position"]).ShouldBe(C.Setter);

        // No key anywhere that names an id, a birth date, the parent or a growth metric.
        string[] forbidden = ["id", "athleteId", "birthMonth", "birthYear", "email", "parent", "parentUserId", "userId",
            "bmi", "bmi_at_18", "height_at_18", "metrics", "history", "consentGivenAt", "consentVersion", "code", "codeHash"];
        var keys = shared.Descendants().OfType<JProperty>().Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        keys.Intersect(forbidden, StringComparer.OrdinalIgnoreCase).ShouldBeEmpty();
        foreach (var notThere in new[] { family.LeoId.ToString(), family.MiaId.ToString(), family.MiaName, family.Parent.Email, code, "\"bmi", "height_at_18" })
        {
            text.ShouldNotContain(notThere, Case.Insensitive);
        }

        // Values: the latest entry per measure only; weight private; age and gender from the profile.
        var values = shared["values"]!.Cast<JObject>().ToDictionary(x => (string)x["measure"]!);
        values.Keys.ShouldBe([C.Age, C.Gender, C.Height, C.WingSpan, C.Weight, C.BloodType, C.Grip], ignoreOrder: true);

        values[C.Height].Properties().Select(x => x.Name).ShouldBe(["measure", "value", "source", "measuredOn"]);
        ((string?)values[C.Height]["value"]).ShouldBe("172");
        ((string?)values[C.Height]["source"]).ShouldBe("Home");
        ((string?)values[C.Height]["measuredOn"]).ShouldBe(Day(Today.AddDays(-5)));

        values[C.Weight].Properties().Select(x => x.Name).ShouldBe(["measure", "hidden"]);
        ((bool)values[C.Weight]["hidden"]!).ShouldBeTrue();
        text.ShouldNotContain("\"55\"");

        values[C.BloodType].Properties().Select(x => x.Name).ShouldBe(["measure", "notation", "source", "measuredOn"]);
        ((string?)values[C.BloodType]["notation"]).ShouldBe("NotSure");

        values[C.Age].Properties().Select(x => x.Name).ShouldBe(["measure", "value", "source"]);
        ((string?)values[C.Age]["source"]).ShouldBe("Profile");
        ((string?)values[C.Gender]["source"]).ShouldBe("Profile");
        ((string?)values[C.Gender]["value"]).ShouldBe("Male");

        // The User-availability measure is listed and shown, as for the owner.
        ((string?)values[C.Grip]["value"]).ShouldBe("31");
    }

    [Fact]
    public async Task Sports_sharpness_warnings_and_measures_equal_what_the_owner_gets()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;

        // Also an athlete whose age is outside the formulas' range (profileWarnings).
        var young = await client.CreateAthleteIdAsync(NewAthlete(name: "Sam", birthYear: ThisYear - 6, birthMonth: 1));
        await client.SaveValuesAsync(young, Value(C.Height, "118"));

        var ownerMeasures = (await client.CallForJsonAsync("core/getAvailableMeasures", new { includeFacility = true }))!;
        var guestMeasures = (await factory.CreateHttpsClient().CallForJsonAsync("core/getAvailableMeasures", new { includeFacility = true }))!;
        guestMeasures.Select(x => (string?)x["name"]).ShouldNotContain(C.Grip, "the anonymous list drops User measures; the link must not");

        foreach (var athleteId in new[] { family.LeoId, young })
        {
            var code = await CreateLinkAsync(client, athleteId);
            var shared = await OpenOkAsync(code);
            var owner = (JObject)(await client.CallForJsonAsync("athletes/evaluateAthlete", new { athleteId }))!;

            JToken.DeepEquals(shared["sports"], owner["sports"]).ShouldBeTrue();
            ((JArray)shared["sports"]!).Count.ShouldBe(C.Sports.Length);
            ((int)shared["sharpness"]!).ShouldBe((int)owner["sharpness"]!);
            JToken.DeepEquals(shared["profileWarnings"], owner["profileWarnings"]).ShouldBeTrue();
            JToken.DeepEquals(shared["measures"], ownerMeasures).ShouldBeTrue();
            shared["measures"]!.Select(x => (string?)x["name"]).ShouldContain(C.Grip);
            shared["measures"]!.Where(x => (bool)x["atFacility"]!).Select(x => (string?)x["name"])
                .ShouldBe([C.ShuttleRun, C.Throw, C.Kick], ignoreOrder: true);
        }

        ((JArray)(await OpenOkAsync(await CreateLinkAsync(client, young, replace: true)))["profileWarnings"]!)
            .Select(x => (string?)x).ShouldBe([ProfileWarnings.AgeOutOfRange]);
    }

    // ---- What a wrong code gets ----

    [Fact]
    public async Task Malformed_unknown_revoked_and_deleted_athlete_codes_get_the_same_404()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;

        var revoked = await CreateLinkAsync(client, family.LeoId);
        await client.CallAsync(Revoke, new { athleteId = family.LeoId });

        var deleted = await CreateLinkAsync(client, family.MiaId);
        await OpenOkAsync(deleted);
        using (var response = await client.CallAsync("athletes/deleteAthlete", new { athleteId = family.MiaId }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var bodies = new List<string>
        {
            await OpenNotFoundAsync("not-a-code"),
            await OpenNotFoundAsync(null),
            await OpenNotFoundAsync(NewUnknownCode()),
            await OpenNotFoundAsync(revoked),
            await OpenNotFoundAsync(deleted),
        };

        bodies.Distinct().ShouldHaveSingleItem();
        bodies[0].ShouldNotContain(revoked);
        bodies[0].ShouldNotContain(deleted);
    }

    [Fact]
    public async Task Deleting_the_athlete_deletes_the_link()
    {
        var family = await NewFamilyAsync();
        await CreateLinkAsync(family.Parent.Client, family.MiaId);
        await family.Parent.Client.CallForJsonAsync(Revoke, new { athleteId = family.MiaId });
        await CreateLinkAsync(family.Parent.Client, family.MiaId);

        await family.Parent.Client.CallForJsonAsync("athletes/deleteAthlete", new { athleteId = family.MiaId });

        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AthleteShareLinks.CountAsync(x => x.AthleteId == family.MiaId))
            .ShouldBe(0);
    }

    [Fact]
    public async Task A_malformed_code_is_refused_before_any_database_query()
    {
        var good = NewUnknownCode();
        object?[] malformed =
        [
            null, "", good[..21], good + "A", good[..21] + "+", good[..21] + "/", good[..21] + "=", good + "\n",
            " " + good[..21], good[..21] + "é", "' OR 1=1 --xxxxxxxxxxxx", new string('A', 4000),
        ];

        foreach (var code in malformed)
        {
            var before = factory.DbCommandsLogged;
            await OpenNotFoundAsync(code);
            factory.DbCommandsLogged.ShouldBe(before, $"a query ran for {code?.ToString()?.Length} characters");
        }

        // The check above can see a query: a well-formed unknown code does reach the database.
        var beforeWellFormed = factory.DbCommandsLogged;
        await OpenNotFoundAsync(good);
        factory.DbCommandsLogged.ShouldBeGreaterThan(beforeWellFormed);
    }

    [Fact]
    public async Task Codes_hashes_names_and_emails_never_reach_the_logs()
    {
        var family = await NewFamilyAsync();
        var client = family.Parent.Client;
        var codes = new List<string> { await CreateLinkAsync(client, family.LeoId) };
        await client.CallForErrorAsync(Create, new { athleteId = family.LeoId }, AthleteErrorCodes.ShareLinkActive);
        await OpenOkAsync(codes[0]);
        codes.Add(await CreateLinkAsync(client, family.LeoId, replace: true));
        await OpenNotFoundAsync(codes[0]);
        await OpenOkAsync(codes[1]);
        await client.CallForJsonAsync(Revoke, new { athleteId = family.LeoId });
        await OpenNotFoundAsync(codes[1]);
        var unknown = NewUnknownCode();
        await OpenNotFoundAsync(unknown);
        codes.Add(unknown);

        var lines = factory.Logs.Lines.ToList();
        lines.ShouldNotBeEmpty();
        foreach (var code in codes)
        {
            var hash = SHA256.HashData(Encoding.ASCII.GetBytes(code));
            foreach (var secret in new[]
                     {
                         code, code[..8], Convert.ToHexString(hash)[..12], Convert.ToHexString(hash).ToLowerInvariant()[..12],
                         Convert.ToBase64String(hash)[..12],
                     })
            {
                lines.ShouldNotContain(x => x.Contains(secret, StringComparison.Ordinal), $"a log line holds {secret.Length} characters of a code or its hash");
            }
        }

        foreach (var personal in new[] { family.LeoName, family.MiaName, family.Parent.Email })
        {
            lines.ShouldNotContain(x => x.Contains(personal, StringComparison.OrdinalIgnoreCase));
        }
    }

    // ---- Download my data, account deletion ----

    [Fact]
    public async Task Export_lists_the_parents_links_without_codes_or_hashes_and_nothing_of_another_parent()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var codes = new List<string>
        {
            await CreateLinkAsync(a.Parent.Client, a.LeoId),
            await CreateLinkAsync(a.Parent.Client, a.LeoId, replace: true),
            await CreateLinkAsync(a.Parent.Client, a.MiaId),
        };
        await a.Parent.Client.CallForJsonAsync(Revoke, new { athleteId = a.MiaId });
        var bCode = await CreateLinkAsync(b.Parent.Client, b.LeoId);

        var text = (await a.Parent.Client.CallForJsonAsync("identity/exportMyData"))!.ToString();
        var section = JObject.Parse(text)["sections"]!["shareLinks"]!.Cast<JObject>().ToList();

        section.Count.ShouldBe(3);
        section.ShouldAllBe(x => x.Properties().Select(p => p.Name).SequenceEqual(new[] { "athleteId", "active", "createdAt", "revokedAt" }));
        section.Where(x => (Guid)x["athleteId"]! == a.LeoId).Select(x => (bool)x["active"]!).ShouldBe([false, true]);
        var mia = section.Single(x => (Guid)x["athleteId"]! == a.MiaId);
        ((bool)mia["active"]!).ShouldBeFalse();
        ((DateTime)mia["revokedAt"]!).ShouldBe(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        using var scope = factory.Services.CreateScope();
        var hashes = await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AthleteShareLinks
            .Where(x => x.AthleteId == a.LeoId || x.AthleteId == a.MiaId).Select(x => x.CodeHash).ToListAsync();
        foreach (var secret in codes.Concat([bCode]).Concat(hashes.SelectMany(h => new[] { Convert.ToBase64String(h), Convert.ToHexString(h) })))
        {
            text.ShouldNotContain(secret, Case.Insensitive);
        }

        text.ShouldNotContain(b.LeoId.ToString());
    }

    [Fact]
    public async Task The_contributor_deletes_the_parents_links_only_and_a_second_run_does_nothing()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var aCode = await CreateLinkAsync(a.Parent.Client, a.LeoId);
        await CreateLinkAsync(a.Parent.Client, a.MiaId);
        await a.Parent.Client.CallForJsonAsync(Revoke, new { athleteId = a.MiaId });
        var bCode = await CreateLinkAsync(b.Parent.Client, b.LeoId);
        var aUserId = await UserIdAsync(a.Parent.Client);

        for (var run = 0; run < 2; run++)
        {
            using var scope = factory.Services.CreateScope();
            var contributor = scope.ServiceProvider.GetServices<IAccountDataContributor>().Single(x => x.Section == "shareLinks");
            contributor.Order.ShouldBeLessThan(IAccountDataContributor.AthletesOrder);
            await contributor.DeleteAsync(aUserId, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<CoreDbContext>().SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            (await core.AthleteShareLinks.CountAsync(x => x.AthleteId == a.LeoId || x.AthleteId == a.MiaId)).ShouldBe(0);
            (await core.Athletes.CountAsync(x => x.Id == a.LeoId)).ShouldBe(1, "the athletes section deletes athletes, not this one");
        }

        await OpenNotFoundAsync(aCode);
        await OpenOkAsync(bCode);
    }

    [Fact]
    public async Task Deleting_the_account_turns_its_links_off_and_leaves_other_parents_links()
    {
        var a = await NewFamilyAsync();
        var b = await NewFamilyAsync();
        var aCode = await CreateLinkAsync(a.Parent.Client, a.LeoId);
        var bCode = await CreateLinkAsync(b.Parent.Client, b.LeoId);

        using (var response = await a.Parent.Client.CallAsync("identity/deleteAccount", new { password = a.Parent.Password }))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        }

        await OpenNotFoundAsync(aCode);
        await OpenOkAsync(bCode);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AthleteShareLinks.CountAsync(x => x.AthleteId == a.LeoId))
            .ShouldBe(0);
    }

    [Fact]
    public async Task Swagger_lists_the_four_commands()
    {
        var swagger = (await factory.CreateHttpsClient().GetStringAsync("/swagger/v1/swagger.json"));

        foreach (var route in new[] { Get, Create, Revoke, Shared })
        {
            swagger.ShouldContain($"\"/api/v1/{route}\"");
        }
    }

    private static async Task<Guid> UserIdAsync(HttpClient client)
        => (Guid)(await client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;
}
