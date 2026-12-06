using Bss.Core.Bl.Models;
using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.AvailableMeasures;
using Bss.Infrastructure.Identity.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

namespace Bss.Core.Engine.Commands.Measures.GetAvailableMeasures;

[AllowAnonymous]
public class GetAvailableMeasuresHandler(
    IUserContext userContext,
    ILogger<GetAvailableMeasuresHandler> logger,
    ILocalCacheCollection<Measure> measuresCacheCollection,
    IAvailableMeasuresService availableMeasures)
{
    public Task<AvailableMeasureDto[]> Handle(GetAvailableMeasuresRequest request)
    {
        if (measuresCacheCollection.IsEmpty)
        {
            logger.LogWarning("Measures cache is empty.");
        }

        return Task.FromResult(availableMeasures.Get(userContext.IsAuthenticated, request.IncludeFacility));
    }
}
