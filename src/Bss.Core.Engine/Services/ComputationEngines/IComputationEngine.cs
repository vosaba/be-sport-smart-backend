using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.MeasureValues;

namespace Bss.Core.Engine.Services.ComputationEngines;

public interface IComputationEngine : IDisposable
{
    public bool ContextInitialized { get; }

    public bool ContextEmpty { get; }

    public IEnumerable<Computation> Context { get; }

    /// <summary>
    /// The names of the computations the context holds now (a copy, safe to read while the engine is refreshed).
    /// Empty before the first refresh. <see cref="ContextInitialized"/> is true from the start of the first refresh,
    /// before any computation is added, so it can't tell whether the context is filled; this can.
    /// </summary>
    public IReadOnlyCollection<string> ContextComputationNames { get; }

    public void ClearContext();

    public Task<TResult> Evaluate<TResult>(Computation computation, params MeasureValue[] measureValues)
        where TResult : struct;

    public void RefreshContext(IEnumerable<Computation> computations);
}