using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.ComputationEngines;
using Bss.Core.Engine.Services.ComputationRequirements;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Services.ComputationEvaluation;

/// <summary>
/// Evaluates every computation of a type for already checked measure values: the one path shared by the stateless
/// evaluation command (guests) and the athlete evaluation (signed-in parents), so both give the same results.
/// A computation that can't run (a required measure missing, a formula error) gets <see cref="double.NaN"/>.
/// Results are sorted by value, as the stateless command always answered.
/// </summary>
public interface IComputationEvaluationService
{
    bool IsReady { get; }

    Task<ComputationResultDto[]> EvaluateAsync(
        ComputationType type,
        bool isSignedIn,
        IReadOnlyCollection<MeasureValue> measureValues,
        IReadOnlyCollection<string>? names = null);
}

internal class ComputationEvaluationService(
    ILogger<ComputationEvaluationService> logger,
    IComputationRequirementService computationRequirementService,
    IServiceFactory<IComputationEngine> computationEngineFactory,
    ILocalCacheCollection<Computation> computationCacheCollection)
    : IComputationEvaluationService
{
    public bool IsReady => !computationCacheCollection.IsEmpty;

    public async Task<ComputationResultDto[]> EvaluateAsync(
        ComputationType type,
        bool isSignedIn,
        IReadOnlyCollection<MeasureValue> measureValues,
        IReadOnlyCollection<string>? names = null)
    {
        if (computationCacheCollection.IsEmpty)
        {
            logger.LogWarning("Computation cache is empty.");

            return [];
        }

        var availableComputations = computationCacheCollection
            .GetAll()
            .Where(x => x.Type == type && x.IsExecutableByUser(isSignedIn));

        if (names is { Count: > 0 })
        {
            availableComputations = availableComputations.Where(x => names.Contains(x.Name));
        }

        var values = measureValues.ToArray();
        var computationTasks = availableComputations
            .Select(async x =>
            {
                var result = await TryEvaluateComputation<double>(x, values);
                return new ComputationResultDto
                {
                    Name = x.Name,
                    Result = result ?? double.NaN
                };
            });

        return [.. (await Task.WhenAll(computationTasks)).OrderBy(x => x.Result)];
    }

    private async Task<TResult?> TryEvaluateComputation<TResult>(
        Computation computation,
        MeasureValue[] measureValues)
        where TResult : struct
    {
        try
        {
            if (!computationRequirementService.IsRequiredMeasureProvided(computation, measureValues))
            {
                return null;
            }

            var computationEngine = computationEngineFactory.GetService(computation.Engine);

            return await computationEngine.Evaluate<TResult>(computation, measureValues);
        }
        catch (OperationException ex)
        {
            logger.LogWarning(ex, ex.Message);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, ex.Message);
            return null;
        }
    }
}
