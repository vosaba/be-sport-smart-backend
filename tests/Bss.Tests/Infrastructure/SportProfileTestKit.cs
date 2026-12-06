using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Bl.Services.ComputationAnalyzers;
using Bss.Core.Engine.Configuration;
using Bss.Core.Engine.Services.ComputationEngines;
using Bss.Core.Engine.Services.ComputationRequirements;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Core.Engine.Services.SportProfiles;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Sport profile tests (G2-C2) on made-up formulas: fresh engines of the app's own type, made-up measures, and sport
/// profile services of the app's own type built on their own caches (so a test never disturbs the app's).
/// </summary>
public static class SportProfileTestKit
{
    public static readonly string[] AgeOptions =
        [.. Enumerable.Range(16, 21).Select(x => (x / 2.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))];

    // Made-up measures with the production names (the reference athletes key their values by name).
    public static readonly Measure Age = new("age", MeasureType.Number, 5, 18, MeasureAvailability.NoRestriction, Guid.Empty, false, AgeOptions, 1);
    public static readonly Measure Gender = new("gender", MeasureType.String, null, null, MeasureAvailability.NoRestriction, Guid.Empty, false, ["Male", "Female"], 2);
    public static readonly Measure Height = new("height", MeasureType.Number, 50, 250, MeasureAvailability.NoRestriction, Guid.Empty, false, [], 3);
    public static readonly Measure Weight = new("weight", MeasureType.Number, 10, 200, MeasureAvailability.NoRestriction, Guid.Empty, false, [], 5);
    public static readonly Measure Somatotype = new("somatotype", MeasureType.String, null, null, MeasureAvailability.NoRestriction, Guid.Empty, false, ["Endomorph", "Mesomorph", "Ectomorph"], 6);

    /// <summary>No min, no max.</summary>
    public static readonly Measure RestingHr = new("resting_hr", MeasureType.Number, null, null, MeasureAvailability.NoRestriction, Guid.Empty, false, [], 9);

    public static readonly Measure LongJump = new("long_jump", MeasureType.Number, 0, null, MeasureAvailability.NoRestriction, Guid.Empty, false, [], 10);

    /// <summary>Measured by a coach (availability Facility).</summary>
    public static readonly Measure ShuttleRun = new("shuttle_run", MeasureType.Number, 0, null, MeasureAvailability.Facility, Guid.Empty, false, [], 11);

    public static readonly Measure Coached = new("coached", MeasureType.Boolean, null, null, MeasureAvailability.NoRestriction, Guid.Empty, false, [], 20);

    /// <summary>In measure order.</summary>
    public static readonly Measure[] Measures = [Age, Gender, Height, Weight, Somatotype, RestingHr, LongJump, ShuttleRun, Coached];

    public static Computation Sport(string name, string formula, params string[] requires)
    {
        var computation = new Computation(name, ComputationType.Sport, ComputationEngine.Js, Guid.Empty, false, ComputationAvailability.NoRestriction);
        computation.SetFormula(formula, _ => Task.FromResult(new ComputationRequirements([], [.. requires])), _ => Task.CompletedTask)
            .GetAwaiter().GetResult();
        return computation;
    }

    /// <summary>A fresh engine of the app's own type (with its limits), holding the given computations.</summary>
    public static IComputationEngine NewEngine(IServiceProvider services, params Computation[] computations)
    {
        var appEngine = services.GetRequiredService<IServiceFactory<IComputationEngine>>().GetService(ComputationEngine.Js);
        var engine = (IComputationEngine)ActivatorUtilities.CreateInstance(services, appEngine.GetType());
        engine.RefreshContext(computations);
        return engine;
    }

    /// <summary>The result, or NaN when the formula fails (as the profile service evaluates).</summary>
    public static async Task<double> EvaluateOrNaN(IComputationEngine engine, Computation computation, MeasureValue[] values)
    {
        try
        {
            return await engine.Evaluate<double>(computation, values);
        }
        catch (Exception)
        {
            return double.NaN;
        }
    }

    /// <summary>Profiles one made-up formula against <see cref="Measures"/> on a fresh engine.</summary>
    public static async Task<SportProfile?> ProfileAsync(
        IServiceProvider services,
        string formula,
        string[]? requires = null,
        IReadOnlyList<ReferenceAthlete>? athletes = null,
        IReadOnlyList<Measure>? measures = null)
    {
        var sport = Sport("test_sport", formula);
        using var engine = NewEngine(services, sport);
        return await SportProfiler.ProfileAsync(
            sport.Name,
            measures ?? Measures,
            requires ?? [],
            athletes ?? ReferenceAthletes.All,
            values => EvaluateOrNaN(engine, sport, values),
            new SportProfileConfiguration());
    }

    /// <summary>
    /// A sport profile service of the app's own type on its own caches, engine and retry recorder (the app's service
    /// and caches stay untouched). Its log lines, every level, go to <paramref name="logs"/>.
    /// </summary>
    public static ISportProfileService NewService(
        IServiceProvider services,
        TestCache<Measure> measures,
        TestCache<Computation> computations,
        IComputationEngine engine,
        RecordingRetryScheduler retries,
        CapturingLoggerProvider? logs = null)
    {
        var type = services.GetRequiredService<ISportProfileService>().GetType();
        var requirements = new ComputationRequirementService(
            computations, new TestCache<ComputationRequirement>(), Options.Create(new CoreEngineConfiguration()));
        var loggerFactory = LoggerFactory.Create(x => x.SetMinimumLevel(LogLevel.Trace).AddProvider(logs ?? new CapturingLoggerProvider()));
        var logger = Activator.CreateInstance(typeof(Logger<>).MakeGenericType(type), loggerFactory)!;

        return (ISportProfileService)ActivatorUtilities.CreateInstance(
            services, type, measures, computations, requirements, new SingleEngineFactory(engine), retries, logger);
    }
}

/// <summary>An in-memory cache collection for one test.</summary>
public sealed class TestCache<TItem>(IEnumerable<TItem>? items = null) : ILocalCacheCollection<TItem>
{
    private readonly object _lock = new();
    private List<TItem> _items = [.. items ?? []];

    public bool IsEmpty
    {
        get
        {
            lock (_lock)
            {
                return _items.Count == 0;
            }
        }
    }

    public void Add(TItem item)
    {
        lock (_lock)
        {
            _items.Add(item);
        }
    }

    public void AddRange(IEnumerable<TItem> items)
    {
        lock (_lock)
        {
            _items.AddRange(items);
        }
    }

    public void Overwrite(IEnumerable<TItem> items)
    {
        lock (_lock)
        {
            _items = [.. items];
        }
    }

    public void Remove(TItem item)
    {
        lock (_lock)
        {
            _items.Remove(item);
        }
    }

    public TItem? Get(Predicate<TItem> predicate)
    {
        lock (_lock)
        {
            return _items.Find(predicate);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
        }
    }

    public IEnumerable<TItem> GetAll()
    {
        lock (_lock)
        {
            return [.. _items];
        }
    }
}

/// <summary>Every engine name resolves to the one given engine.</summary>
public sealed class SingleEngineFactory(IComputationEngine engine) : IServiceFactory<IComputationEngine>
{
    public IComputationEngine GetService(string name) => engine;

    public IComputationEngine GetService(object name) => engine;
}

/// <summary>
/// A fake engine whose context holds the given names; every evaluation returns 1 after <see cref="Gate"/> opens, and
/// it records how many evaluations ran at once.
/// </summary>
public sealed class GatedEngine(params string[] contextNames) : IComputationEngine
{
    private int _active;
    private int _calls;

    public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Calls => Volatile.Read(ref _calls);

    public int MostAtOnce { get; private set; }

    public bool ContextInitialized => true;

    public bool ContextEmpty => contextNames.Length > 0;

    public IEnumerable<Computation> Context => [];

    public IReadOnlyCollection<string> ContextComputationNames => contextNames;

    public void ClearContext()
    {
    }

    public void RefreshContext(IEnumerable<Computation> computations)
    {
    }

    public async Task<TResult> Evaluate<TResult>(Computation computation, params MeasureValue[] measureValues)
        where TResult : struct
    {
        var active = Interlocked.Increment(ref _active);
        MostAtOnce = Math.Max(MostAtOnce, active);
        Interlocked.Increment(ref _calls);
        try
        {
            await Gate.Task;
            return (TResult)(object)1.0;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    public void Dispose()
    {
    }
}
