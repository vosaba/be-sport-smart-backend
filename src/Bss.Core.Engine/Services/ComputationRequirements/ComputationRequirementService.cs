using Bss.Core.Bl.Models;
using Bss.Core.Engine.Configuration;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.Options;

namespace Bss.Core.Engine.Services.ComputationRequirements;

public interface IComputationRequirementService
{
    bool IsRequiredMeasureProvided(Computation computation, IEnumerable<MeasureValue> measureValues);

    void EnsureRequiredMeasureProvided(Computation computation, IEnumerable<MeasureValue> measureValues);

    IEnumerable<Computation> FilterOutComputationsWithMissingMeasures(IEnumerable<Computation> computations, IEnumerable<MeasureValue> measureValues);

    /// <summary>
    /// The measures a computation reads: its own (<paramref name="inherited"/> false) or also those of the metrics and
    /// scores it uses, all the way down (true). Empty for a computation that isn't in the cache.
    /// </summary>
    IReadOnlyCollection<string> GetMeasureRequirements(Computation computation, bool inherited);

    /// <summary>
    /// The measures <see cref="IsRequiredMeasureProvided"/> checks for a computation under the configured
    /// <see cref="MeasureRequirementsCheckMode"/>: without one of them the computation gets no result. Empty for a
    /// computation that isn't in the cache.
    /// </summary>
    IReadOnlyCollection<string> GetCheckedMeasureRequirements(Computation computation);

    void RefreshMeasureRequirementsCache();
}

public class ComputationRequirementService(
    ILocalCacheCollection<Computation> computationCacheCollection,
    ILocalCacheCollection<ComputationRequirement> computationRequirementCacheCollection,
    IOptions<CoreEngineConfiguration> config)
    : IComputationRequirementService
{
    public bool IsRequiredMeasureProvided(Computation computation, IEnumerable<MeasureValue> measureValues)
    {
        var computationRequirement = GetComputationRequirements()
            .Where(x => x.ComputationName == computation.Name)
            .Single();

        var measureRequirementsToCheck = MeasuresToCheck(computationRequirement);

        return measureRequirementsToCheck.All(x => measureValues.Any(y => y.Name == x));
    }

    public void EnsureRequiredMeasureProvided(Computation computation, IEnumerable<MeasureValue> measureValues)
    {
        var computationRequirement = GetComputationRequirements()
            .Where(x => x.ComputationName == computation.Name)
            .Single();

        var measureRequirementsToCheck = MeasuresToCheck(computationRequirement);

        foreach (var measureRequirement in measureRequirementsToCheck)
        {
            if (!measureValues.Any(x => x.Name == measureRequirement))
            {
                throw new OperationException($"Computation '{computation.Name}' requires measure '{measureRequirement}' to be provided.", OperationErrorCodes.InvalidRequest);
            }
        }
    }

    public IReadOnlyCollection<string> GetMeasureRequirements(Computation computation, bool inherited)
    {
        var requirement = GetComputationRequirements().FirstOrDefault(x => x.ComputationName == computation.Name);
        if (requirement is null)
        {
            return [];
        }

        return inherited ? requirement.InheritMeasureRequirements : requirement.DirectMeasureRequirements;
    }

    public IReadOnlyCollection<string> GetCheckedMeasureRequirements(Computation computation)
    {
        var requirement = GetComputationRequirements().FirstOrDefault(x => x.ComputationName == computation.Name);
        return requirement is null ? [] : MeasuresToCheck(requirement);
    }

    private List<string> MeasuresToCheck(ComputationRequirement requirement) => config.Value.MeasureRequirementsCheckMode switch
    {
        MeasureRequirementsCheckMode.Direct => requirement.DirectMeasureRequirements,
        MeasureRequirementsCheckMode.Inherited => requirement.InheritMeasureRequirements,
        MeasureRequirementsCheckMode.None => [],
        _ => throw new NotImplementedException()
    };

    public IEnumerable<Computation> FilterOutComputationsWithMissingMeasures(IEnumerable<Computation> computations, IEnumerable<MeasureValue> measureValues) 
        => computations.Where(x => IsRequiredMeasureProvided(x, measureValues));

    public void RefreshMeasureRequirementsCache()
    {
        var computations = computationCacheCollection.GetAll();
        var computationRequirements = new List<ComputationRequirement>();

        foreach (var computation in computations)
        {
            var requiredMeasures = GetRequiredMeasuresForComputation(computation, computations);
            computationRequirements.Add(new ComputationRequirement
            {
                ComputationName = computation.Name,
                DirectMeasureRequirements = computation.RequiredMeasures.ToList(),
                InheritMeasureRequirements = requiredMeasures.ToList()
            });
        }

        computationRequirementCacheCollection.Overwrite(computationRequirements);
    }

    private HashSet<string> GetRequiredMeasuresForComputation(
        Computation computation,
        IEnumerable<Computation> allComputations,
        HashSet<string>? visitedComputations = null)
    {
        visitedComputations ??= [];

        if (visitedComputations.Contains(computation.Name))
        {
            return [];
        }

        visitedComputations.Add(computation.Name);

        var requiredMeasures = new HashSet<string>(computation.RequiredMeasures);

        foreach (var requiredComputationName in computation.RequiredComputations)
        {
            var requiredComputation = allComputations.SingleOrDefault(c => c.Name == requiredComputationName);

            if (requiredComputation != null)
            {
                var nestedRequiredMeasures = GetRequiredMeasuresForComputation(requiredComputation, allComputations, visitedComputations);
                requiredMeasures.UnionWith(nestedRequiredMeasures);
            }
        }

        return requiredMeasures;
    }

    private IEnumerable<ComputationRequirement> GetComputationRequirements()
    {
        if (computationRequirementCacheCollection.IsEmpty)
        {
            RefreshMeasureRequirementsCache();
        }

        return computationRequirementCacheCollection.GetAll();
    }
}