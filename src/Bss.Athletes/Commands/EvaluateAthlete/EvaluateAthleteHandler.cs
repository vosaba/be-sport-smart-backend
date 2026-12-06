using Bss.Athletes.Abstractions;
using Bss.Athletes.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Athletes.Commands.EvaluateAthlete;

[Authorize(Roles = "User")]
public class EvaluateAthleteHandler(AthleteAccess access, IAthleteEvaluationService evaluationService)
{
    [ProducesResponseType(404)]
    public async Task<EvaluateAthleteResponse> Handle(EvaluateAthleteRequest request)
    {
        var athlete = await access.GetOwnedAsync(request.AthleteId);
        var evaluation = await evaluationService.EvaluateAsync(athlete, CancellationToken.None);

        return new EvaluateAthleteResponse
        {
            AthleteId = athlete.Id,
            Sports = [.. evaluation.Sports],
            Metrics = [.. evaluation.Metrics],
            Sharpness = evaluation.Sharpness,
            ProfileWarnings = [.. evaluation.ProfileWarnings],
        };
    }
}
