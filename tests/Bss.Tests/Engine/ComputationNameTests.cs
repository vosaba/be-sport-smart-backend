using System.Net;
using Bss.Core.Bl.Data;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Bl.Services.ComputationAnalyzers;
using Bss.Core.Engine.Services.ComputationEngines;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Engine;

/// <summary>
/// B1: computation names are plain identifiers (^[A-Za-z_][A-Za-z0-9_]*$). The engine used to paste the name into
/// the script it ran, so a crafted name was code. Names are checked in the model, so every path that creates or
/// renames a computation (admin commands, sport manager) refuses a bad one.
/// </summary>
[Collection(AppCollection.Name)]
public class ComputationNameTests(BssAppFactory factory)
{
    private const string Formula = "(context) => context.measures.height * 2";

    public static TheoryData<string> BadNames() => new()
    {
        "bad-name",
        "1starts_with_digit",
        "has space",
        "dot.name",
        "quote'name",
        "x'); internal_context.metrics = {}; ('",
        "new\nline",
        "trailing_newline\n",
        "naïve",
        "tab\tname",
    };

    [Theory]
    [MemberData(nameof(BadNames))]
    public async Task Create_refuses_a_bad_name(string name)
    {
        var admin = await AdminAsync();

        using var response = await admin.CallAsync("core/admin/createComputation", new
        {
            type = "Metric", engine = "Js", name, formula = Formula, disabled = false,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        (await StoredNamesAsync()).ShouldNotContain(name);
    }

    [Theory]
    [MemberData(nameof(BadNames))]
    public async Task Create_several_refuses_a_bad_name(string name)
    {
        var admin = await AdminAsync();
        var good = UniqueName("test_batch");

        using var response = await admin.CallAsync("core/admin/createComputations", new
        {
            engine = "Js",
            disabled = false,
            computations = new[]
            {
                new { type = "Metric", name = good, formula = Formula },
                new { type = "Metric", name, formula = Formula },
            },
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        var stored = await StoredNamesAsync();
        stored.ShouldNotContain(name);
        stored.ShouldNotContain(good);
    }

    [Theory]
    [MemberData(nameof(BadNames))]
    public async Task Update_refuses_a_bad_name(string name)
    {
        var admin = await AdminAsync();
        var original = UniqueName("test_rename");
        var id = await CreateAsync(admin, original);

        try
        {
            using var response = await admin.CallAsync("core/admin/updateComputation", new
            {
                id, type = "Metric", engine = "Js", name, formula = Formula, disabled = false,
            });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
            (await StoredNameAsync(id)).ShouldBe(original);
        }
        finally
        {
            await admin.CallForJsonAsync("core/admin/deleteComputation", new { id });
        }
    }

    [Theory]
    [MemberData(nameof(BadNames))]
    public async Task Update_several_refuses_a_bad_name(string name)
    {
        var admin = await AdminAsync();
        var original = UniqueName("test_rename");
        var id = await CreateAsync(admin, original);

        try
        {
            using var response = await admin.CallAsync("core/admin/updateComputations", new
            {
                computations = new[] { new { id, type = "Metric", engine = "Js", name, formula = Formula, disabled = false } },
            });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
            (await StoredNameAsync(id)).ShouldBe(original);
        }
        finally
        {
            await admin.CallForJsonAsync("core/admin/deleteComputation", new { id });
        }
    }

    [Theory]
    [InlineData("_private")]
    [InlineData("Camel_Case_2")]
    [InlineData("x")]
    public async Task Create_and_rename_accept_a_good_name(string name)
    {
        var admin = await AdminAsync();
        var id = await CreateAsync(admin, UniqueName("test_good"));

        try
        {
            var renamed = $"{name}_{Guid.NewGuid():N}"[..(name.Length + 9)];
            await admin.CallForJsonAsync("core/admin/updateComputation", new
            {
                id, type = "Metric", engine = "Js", name = renamed, formula = Formula, disabled = false,
            });

            (await StoredNameAsync(id)).ShouldBe(renamed);
        }
        finally
        {
            await admin.CallForJsonAsync("core/admin/deleteComputation", new { id });
        }
    }

    /// <summary>The sport manager (CreateSport, UpdateSports, SyncSports) builds computations through the same model.</summary>
    [Theory]
    [MemberData(nameof(BadNames))]
    public void Model_refuses_a_bad_name(string name)
    {
        Should.Throw<OperationException>(() =>
            new Computation(name, ComputationType.Sport, ComputationEngine.Js, Guid.Empty, false));
        Should.Throw<OperationException>(() =>
            new Computation(name, ComputationType.Metric, ComputationEngine.Js, Guid.Empty, false, ComputationAvailability.User));

        var computation = new Computation("good_name", ComputationType.Sport, ComputationEngine.Js, Guid.Empty, false);
        Should.Throw<OperationException>(() =>
            computation.Update(ComputationType.Sport, ComputationEngine.Js, name, false, null));
        computation.Name.ShouldBe("good_name");
    }

    /// <summary>
    /// A row saved before names were checked still loads (the check is not in the constructor the database uses),
    /// and the engine skips it instead of failing the whole refresh.
    /// </summary>
    [Fact]
    public async Task Legacy_row_with_a_bad_name_is_skipped_by_the_engine()
    {
        var legacyName = $"legacy-{Guid.NewGuid():N}";
        await factory.Database.ExecuteOnCoreAsync($$"""
            INSERT INTO "Computations" ("Id", "Type", "Name", "Formula", "Engine", "Disabled", "CreatedBy", "CreatedAt",
                "UpdatedAt", "RequiredComputations", "RequiredMeasures", "Availability")
            VALUES ('{{Guid.NewGuid()}}', 0, '{{legacyName}}', '(context) => 1', 0, true, '{{Guid.Empty}}', now(), now(),
                '{}', '{}', 2);
            """);

        Computation legacy;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
            legacy = await db.Computations.AsNoTracking().SingleAsync(x => x.Name == legacyName);
        }

        var good = new Computation("test_good", ComputationType.Metric, ComputationEngine.Js, Guid.Empty, false, ComputationAvailability.User);
        await good.SetFormula(Formula, _ => Task.FromResult(new ComputationRequirements([], [])), _ => Task.CompletedTask);

        var appEngine = factory.Services.GetRequiredService<IServiceFactory<IComputationEngine>>().GetService(ComputationEngine.Js);
        using var engine = (IComputationEngine)ActivatorUtilities.CreateInstance(factory.Services, appEngine.GetType());

        engine.RefreshContext([legacy, good]);

        engine.Context.Select(x => x.Name).ShouldBe(["test_good"]);
        (await engine.Evaluate<double>(good, new MeasureValue(TestCatalogue.Height, MeasureType.Number, "100"))).ShouldBe(200);
    }

    private async Task<HttpClient> AdminAsync()
    {
        var admin = factory.CreateHttpsClient();
        await admin.SignInAsNewAdminAsync(factory);
        return admin;
    }

    private static string UniqueName(string prefix) => $"{prefix}_{Guid.NewGuid():N}";

    private async Task<Guid> CreateAsync(HttpClient admin, string name)
    {
        await admin.CallForJsonAsync("core/admin/createComputation", new
        {
            type = "Metric", engine = "Js", name, formula = Formula, disabled = false,
        });

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        return (await db.Computations.AsNoTracking().SingleAsync(x => x.Name == name)).Id;
    }

    private async Task<List<string>> StoredNamesAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        return await db.Computations.AsNoTracking().Select(x => x.Name).ToListAsync();
    }

    private async Task<string> StoredNameAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ICoreDbContext>();
        return (await db.Computations.AsNoTracking().SingleAsync(x => x.Id == id)).Name;
    }
}
