using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.ComputationEvaluation;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;

namespace Bss.Core.Engine.Commands.Computations.EvaluateComputations;

[AllowAnonymous]
public class EvaluateComputationsHandler(
    IUserContext userContext,
    IMeasureValueService measureValueService,
    IComputationEvaluationService computationEvaluationService)
{
    public async Task<ComputationResultDto[]> Handle(EvaluateComputationsRequest request)
    {
        if (!computationEvaluationService.IsReady)
        {
            return await computationEvaluationService.EvaluateAsync(request.Type, userContext.IsAuthenticated, []);
        }

        var measureValues = measureValueService
            .GetValidMeasureValues(request.MeasureValues)
            .ToArray();

        return await computationEvaluationService.EvaluateAsync(
            request.Type,
            userContext.IsAuthenticated,
            measureValues,
            request.Names);
    }
}
