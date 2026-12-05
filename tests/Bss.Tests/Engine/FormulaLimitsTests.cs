using System.Diagnostics;
using System.Net;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Bl.Services.ComputationAnalyzers;
using Bss.Core.Engine.Services.ComputationEngines;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Engine;

/// <summary>
/// B1: a runaway formula (endless loop, deep recursion, memory hog, slow built-ins) stops at the engine's limits
/// and surfaces as an evaluation error (<see cref="OperationException"/>); the engine keeps working for the next
/// request. Formulas are admin-authored, but one mistake used to hang the shared engine (it evaluates under a lock)
/// or crash the whole process (stack overflow).
///
/// Most tests run on a fresh engine of the app's own type, so a runaway formula never touches the app's engine.
/// Each evaluation runs on a pool thread (like a request) with a watchdog, so an engine without limits fails the
/// test instead of hanging the run.
/// </summary>
[Collection(AppCollection.Name)]
public class FormulaLimitsTests(BssAppFactory factory)
{
    /// <summary>How long a stopped formula may take, at most: the engine's time limit plus scheduling slack.</summary>
    private static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(3);

    /// <summary>After this the evaluation counts as hung.</summary>
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

    private const string Normal = "(context) => context.measures.height / 2";

    [Theory]
    [InlineData("(context) => { while (true) {} }")]
    [InlineData("(context) => { for (;;) {} }")]
    [InlineData("(context) => { do {} while (true); }")]
    [InlineData("(context) => { let i = 0; while (i >= 0) { i++; } return i; }")]
    public async Task Endless_loop_stops_within_the_time_limit(string formula)
    {
        var engine = NewEngine(formula);

        var (error, elapsed) = await EvaluateExpectingErrorAsync(engine);

        elapsed.ShouldBeLessThan(StopsWithin);
        error.InnerException.ShouldNotBeNull();
        await ShouldStillWorkAsync(engine);
    }

    [Fact]
    public async Task Slow_formula_with_few_statements_stops_at_the_time_limit()
    {
        // Each statement scans a large array several times: few statements, a lot of time (seconds without a limit).
        var engine = NewEngine("""
            (context) => {
              const values = new Array(50000).fill(0);
              let found = 0;
              for (let i = 0; i < 30000; i++) {
                found += values.indexOf(1) + values.lastIndexOf(1) + (values.includes(1) ? 1 : 0);
              }
              return found;
            }
            """);

        var (error, elapsed) = await EvaluateExpectingErrorAsync(engine);

        error.InnerException.ShouldBeOfType<TimeoutException>();
        elapsed.ShouldBeLessThan(StopsWithin);
        await ShouldStillWorkAsync(engine);
    }

    [Fact]
    public async Task Deep_recursion_stops_at_the_recursion_limit()
    {
        var engine = NewEngine("(context) => { const down = (n) => down(n + 1) + 1; return down(0); }");

        var (error, _) = await EvaluateExpectingErrorAsync(engine);

        error.InnerException.ShouldBeOfType<Jint.Runtime.RecursionDepthOverflowException>();
        await ShouldStillWorkAsync(engine);
    }

    [Fact]
    public async Task Moderate_recursion_still_works_after_repeated_overflows()
    {
        var engine = NewEngine(
            ("test_overflow", "(context) => { const down = (n) => down(n + 1) + 1; return down(0); }"),
            ("test_depth_20", "(context) => { const down = (n) => n >= 20 ? n : down(n + 1); return down(0); }"));

        for (var i = 0; i < 5; i++)
        {
            await EvaluateExpectingErrorAsync(engine, "test_overflow");
            (await EvaluateAsync(engine, "test_depth_20")).ShouldBe(20);
        }
    }

    [Theory]
    [InlineData("(context) => { const keep = []; for (let i = 0; i < 64; i++) { keep.push('x'.repeat(1 << 20) + i); } return keep.length; }")]
    [InlineData("(context) => new Array(30000000).fill(0).length")]
    public async Task Memory_hungry_formula_stops_at_the_memory_limit(string formula)
    {
        var engine = NewEngine(formula);

        var (error, elapsed) = await EvaluateExpectingErrorAsync(engine);

        error.InnerException.ShouldBeOfType<Jint.Runtime.MemoryLimitExceededException>();
        elapsed.ShouldBeLessThan(StopsWithin);
        await ShouldStillWorkAsync(engine);
    }

    /// <summary>
    /// eval and the Function constructor start a nested script run, which resets the time, statement and memory
    /// counters: a formula could slip past every limit through them. No formula needs them.
    /// </summary>
    [Theory]
    [InlineData("(context) => eval('1 + 1')")]
    [InlineData("(context) => new Function('return 1')()")]
    [InlineData("(context) => (() => 0).constructor('return 1')()")]
    public async Task Formula_cannot_compile_code_from_strings(string formula)
    {
        var engine = NewEngine(formula);

        await EvaluateExpectingErrorAsync(engine);
        await ShouldStillWorkAsync(engine);
    }

    [Fact]
    public async Task Limits_count_per_evaluation_not_per_engine()
    {
        // About 40,000 statements each: many evaluations in a row, and a pause longer than the time limit.
        var engine = NewEngine(
            ("test_busy", "(context) => { let sum = 0; for (let i = 0; i < 20000; i++) { sum += i; } return sum; }"),
            ("test_normal", Normal));

        for (var i = 0; i < 10; i++)
        {
            (await EvaluateAsync(engine, "test_busy")).ShouldBe(199990000);
        }

        await Task.Delay(TimeSpan.FromSeconds(1.2));
        (await EvaluateAsync(engine, "test_normal")).ShouldBe(75);
    }

    [Fact]
    public async Task Endless_loop_in_a_formula_does_not_hang_the_request_or_the_engine()
    {
        var admin = factory.CreateHttpsClient();
        await admin.SignInAsNewAdminAsync(factory);
        var name = $"test_endless_{Guid.NewGuid():N}"[..24];

        await admin.CallForJsonAsync("core/admin/createComputation", new
        {
            type = "Metric",
            engine = "Js",
            name,
            formula = "(context) => { while (context.measures.nickname) {} return 0; }",
            disabled = false,
        });

        try
        {
            var stopwatch = Stopwatch.StartNew();
            using (var response = await WithWatchdog(admin.CallAsync("core/evaluateComputation", new
            {
                name,
                measureValues = new Dictionary<string, string> { [TestCatalogue.Nickname] = "loop" },
            })))
            {
                stopwatch.Elapsed.ShouldBeLessThan(StopsWithin);
                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            // The same (shared) engine answers the next request.
            var results = await admin.CallForJsonAsync("core/evaluateComputations", new
            {
                type = "Sport",
                measureValues = new Dictionary<string, string> { [TestCatalogue.Height] = "150", [TestCatalogue.Age] = "10", [TestCatalogue.Gender] = "Male" },
            });
            ((double)results!.Single(x => (string?)x["name"] == TestCatalogue.SprintSport)["result"]!).ShouldBe(16);
        }
        finally
        {
            await DeleteComputationAsync(admin, name);
        }
    }

    [Fact]
    public async Task Formula_check_on_create_stops_an_endless_loop_in_the_formula_source()
    {
        var admin = factory.CreateHttpsClient();
        await admin.SignInAsNewAdminAsync(factory);
        var name = $"test_iife_{Guid.NewGuid():N}"[..20];

        var stopwatch = Stopwatch.StartNew();
        using var response = await WithWatchdog(admin.CallAsync("core/admin/createComputation", new
        {
            type = "Metric",
            engine = "Js",
            name,
            // Runs while the formula is checked (an immediately invoked function), not when it is evaluated.
            formula = "(() => { while (true) {} })()",
            disabled = false,
        }));

        stopwatch.Elapsed.ShouldBeLessThan(StopsWithin);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private IComputationEngine NewEngine(string formula) => NewEngine(("test_formula", formula), ("test_normal", Normal));

    /// <summary>A fresh engine of the app's own type (with its options), holding only the given metrics.</summary>
    private IComputationEngine NewEngine(params (string Name, string Formula)[] metrics)
    {
        var appEngine = factory.Services.GetRequiredService<IServiceFactory<IComputationEngine>>().GetService(ComputationEngine.Js);
        var engine = (IComputationEngine)ActivatorUtilities.CreateInstance(factory.Services, appEngine.GetType());

        var computations = new List<Computation>();
        foreach (var (name, formula) in metrics)
        {
            var computation = new Computation(name, ComputationType.Metric, ComputationEngine.Js, Guid.Empty, false, ComputationAvailability.User);
            computation.SetFormula(formula, _ => Task.FromResult(new ComputationRequirements([], [])), _ => Task.CompletedTask)
                .GetAwaiter().GetResult();
            computations.Add(computation);
        }

        engine.RefreshContext(computations);
        return engine;
    }

    private static readonly MeasureValue[] Measures =
    [
        new(TestCatalogue.Height, MeasureType.Number, "150"),
        new(TestCatalogue.Nickname, MeasureType.String, "loop"),
    ];

    private static async Task<double> EvaluateAsync(IComputationEngine engine, string name = "test_normal")
    {
        var computation = engine.Context.Single(x => x.Name == name);
        return await WithWatchdog(Task.Run(() => engine.Evaluate<double>(computation, Measures)));
    }

    private static async Task<(OperationException Error, TimeSpan Elapsed)> EvaluateExpectingErrorAsync(
        IComputationEngine engine, string name = "test_formula")
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await EvaluateAsync(engine, name);
            throw new ShouldAssertException($"{name} should have stopped with an evaluation error, but returned {result}.");
        }
        catch (OperationException error)
        {
            return (error, stopwatch.Elapsed);
        }
    }

    private static async Task ShouldStillWorkAsync(IComputationEngine engine)
        => (await EvaluateAsync(engine, "test_normal")).ShouldBe(75);

    private static async Task<T> WithWatchdog<T>(Task<T> task)
    {
        if (await Task.WhenAny(task, Task.Delay(Watchdog)) != task)
        {
            throw new ShouldAssertException($"The call still runs after {Watchdog.TotalSeconds} s: it hangs.");
        }

        return await task;
    }

    private async Task DeleteComputationAsync(HttpClient admin, string name)
    {
        var computations = await admin.CallForJsonAsync("core/admin/getComputations", new { });
        var id = computations!.Single(x => (string?)x["name"] == name)["id"]!.ToString();
        await admin.CallForJsonAsync("core/admin/deleteComputation", new { id });
    }
}
