using System.Globalization;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Bl.Services.Js;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Services.ComputationEngines;

/// <summary>
/// Runs the JS formulas. Measure values are data: they go into the script as a native JS object built here and the
/// formula is called with <see cref="Jint.Engine.Invoke(JsValue, object?, object?[])"/>; no measure value and no
/// computation name is ever put into script source. Only the admin-authored formula text is parsed as script.
/// No CLR access, and every evaluation runs within <see cref="JsSandbox"/>'s limits.
/// One engine is shared by all requests (a singleton), so every use of it holds <see cref="_sync"/>.
/// </summary>
internal class JsComputationEngine(ILogger<JsComputationEngine> logger) : IComputationEngine
{
    private const string InternalContextModule = "internal_context";
    private readonly Jint.Engine _engine = new(options => options.Strict().ApplyLimits());
    private readonly object _sync = new();
    private ObjectInstance? _internalContext;
    private List<Computation>? _computations;

    private void InitializeEngineInternalContext()
    {
        const string contextModule = @"
            const internal_context = {
                metrics: {},
                scores: {},
                sports: {},
                clearContext: function() {
                    this.metrics = {};
                    this.scores = {};
                    this.sports = {};
                },
                addComputation: function(type, name, formula) {
                    if (typeof this[type] === 'undefined') {
                        throw new Error(`Invalid context area: ${type}`);
                    }
                    this[type][name] = formula;
                }
            };
        ";
        _engine.Execute(contextModule);
        _internalContext = _engine.Evaluate(InternalContextModule).AsObject();
    }

    public bool ContextInitialized => _computations is not null;

    public IEnumerable<Computation> Context
        => _computations ?? throw new OperationException("Context not initialized.");

    public bool ContextEmpty => _computations is not null && _computations.Count > 0;

    public IReadOnlyCollection<string> ContextComputationNames
    {
        get
        {
            lock (_sync)
            {
                return _computations is null ? [] : _computations.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            }
        }
    }

    public void ClearContext()
    {
        lock (_sync)
        {
            if (_computations is null)
            {
                throw new OperationException("Context not initialized.");
            }

            _computations.Clear();
            _engine.Execute("internal_context.clearContext();");
        }
    }

    public void RefreshContext(IEnumerable<Computation> computations)
    {
        lock (_sync)
        {
            if (_computations is null)
            {
                InitializeEngineInternalContext();
            }

            _computations ??= [];

            foreach (var computation in computations)
            {
                var contextArea = computation.Type switch
                {
                    ComputationType.Metric => "metrics",
                    ComputationType.Score => "scores",
                    ComputationType.Sport => "sports",
                    _ => throw new OperationException($"Invalid computation type: {computation.Type}")
                };

                // Names are checked when computations are saved; a row saved before that check is left out
                // (logged by id: the name itself may be anything).
                if (!ComputationName.IsValid(computation.Name))
                {
                    logger.LogError("Computation {Id} skipped: its name is not a plain identifier. {Rule}", computation.Id, ComputationName.Rule);
                    continue;
                }

                try
                {
                    // The formula is admin-authored source (an expression giving a function). It is parsed as a call
                    // argument, as it always was: the parser accepts a trailing `;` there (several formulas end with
                    // one) but not inside plain parentheses. The newlines keep a trailing line comment from
                    // swallowing the closing parenthesis.
                    var formula = _engine.Evaluate($"((formula) => formula)(\n{computation.Formula}\n);");
                    _engine.Invoke(_internalContext!.Get("addComputation"), _internalContext, [contextArea, computation.Name, formula]);
                    _computations.Add(computation);
                }
                catch (Exception ex)
                {
                    throw new OperationException($"Error initializing context for computation: {computation.Name} with type {computation.Type}", ex);
                }
            }
        }
    }

    public async Task<TResult> Evaluate<TResult>(Computation computation, params MeasureValue[] measureValues)
        where TResult : struct
    {
        if (computation.Type == ComputationType.Score)
        {
            throw new OperationException(
                "Score computations are not supported for direct evaluation as they may require additional parameters",
                OperationErrorCodes.InvalidOperation);
        }

        try
        {
            lock (_sync)
            {
                var (area, formula) = GetComputationFunction(computation);
                var context = CreateFormulaContext(measureValues);

                // Called as before: `internal_context.<area>.<name>({ measures, metrics, scores })`.
                var evaluationResult = _engine.Invoke(formula, area, [context]);

                // TODO: add more flexible result handling
                return typeof(TResult) switch
                {
                    Type t when t == typeof(double) => (TResult)(object)evaluationResult.AsNumber(),
                    Type t when t == typeof(bool) => (TResult)(object)evaluationResult.AsBoolean(),
                    Type t when t == typeof(string) => (TResult)(object)evaluationResult.AsString(),
                    _ => throw new OperationException($"Unsupported result type: {typeof(TResult)}"),
                };
            }
        }
        catch (Exception ex)
        {
            throw new OperationException("Error evaluating formula", ex);
        }
    }

    public void Dispose()
    {
        _engine.Dispose();
    }

    /// <summary>The formula's argument: <c>{ measures, metrics, scores }</c>, as a plain JS object.</summary>
    private JsObject CreateFormulaContext(MeasureValue[] measureValues)
    {
        var internalContext = _internalContext ?? throw new OperationException("Context not initialized.");

        var context = new JsObject(_engine);
        context.Set("measures", CreateMeasures(measureValues));
        context.Set("metrics", internalContext.Get("metrics"));
        context.Set("scores", internalContext.Get("scores"));
        return context;
    }

    /// <summary>
    /// The measure values as a plain JS object, one property per measure in the given order. Types and parse
    /// defaults are the ones the engine always had: a number (unparsable: 0), a boolean (unparsable: false) or a
    /// string (the text exactly as given).
    /// </summary>
    private JsObject CreateMeasures(MeasureValue[] measureValues)
    {
        var measures = new JsObject(_engine);

        foreach (var measureValue in measureValues)
        {
            measures.Set(measureValue.Name, ToJsValue(measureValue));
        }

        return measures;
    }

    private JsValue ToJsValue(MeasureValue measureValue)
    {
        switch (measureValue.Type)
        {
            case MeasureType.Boolean:
                if (bool.TryParse(measureValue.Value, out var boolResult))
                {
                    return boolResult ? JsBoolean.True : JsBoolean.False;
                }

                LogDefaultValueUsage(measureValue, "false");
                return JsBoolean.False;
            case MeasureType.Number:
                // The same parse rules as the measure validation (double.TryParse), with the invariant culture.
                if (double.TryParse(measureValue.Value, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var numberResult))
                {
                    return new JsNumber(numberResult);
                }

                LogDefaultValueUsage(measureValue, "0");
                return new JsNumber(0);
            case MeasureType.String:
                return new JsString(measureValue.Value);
            default:
                throw new OperationException($"Unknown measure type '{measureValue.Type}' for measure '{measureValue.Name}'.");
        }
    }

    private void LogDefaultValueUsage(MeasureValue measureValue, string usedValue)
        => logger.LogWarning("Default value set for key '{name}'. Original value: '{value}', Default value: '{usedValue}'", measureValue.Name, measureValue.Value, usedValue);

    /// <summary>The context area object (the call's <c>this</c>, as before) and the computation's own function.</summary>
    private (ObjectInstance Area, JsValue Formula) GetComputationFunction(Computation computation)
    {
        var areaName = computation.Type switch
        {
            ComputationType.Metric => "metrics",
            ComputationType.Sport => "sports",
            _ => throw new OperationException($"Invalid computation type: {computation.Type} for evaluation")
        };

        var internalContext = _internalContext ?? throw new OperationException("Context not initialized.");
        var area = internalContext.Get(areaName).AsObject();

        // Only the area's own entries: a name like `constructor` must not reach Object.prototype.
        var formula = area.GetOwnProperty(computation.Name).Value;
        if (formula is null || formula.IsUndefined())
        {
            throw new OperationException($"Computation is not in the engine context: {computation.Name}");
        }

        return (area, formula);
    }
}
