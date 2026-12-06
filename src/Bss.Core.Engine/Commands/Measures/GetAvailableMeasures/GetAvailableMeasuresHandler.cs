using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.MeasurePoints;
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
    IMeasurePointsService measurePointsService)
{
    public async Task<AvailableMeasureDto[]> Handle(GetAvailableMeasuresRequest request)
    {
        if (measuresCacheCollection.IsEmpty)
        {
            logger.LogWarning("Measures cache is empty.");
        }

        var points = measurePointsService.GetPoints();

        var availableMeasures = measuresCacheCollection
            .GetAll()
            .Where(x => x.IsVisibleForUser(userContext.IsAuthenticated)
                || request.IncludeFacility && IsFacility(x));

        return availableMeasures
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Availability)
            .Select(x => new AvailableMeasureDto
            {
                Name = x.Name,
                Type = x.Type,
                MinValue = x.MinValue,
                MaxValue = x.MaxValue,
                Availability = x.Availability,
                MeasurableByUser = x.IsMeasurableByUser(userContext.IsAuthenticated),
                Options = x.Options,
                AtFacility = IsFacility(x),
                Points = points.TryGetValue(x.Name, out var p) ? p : 0,
            })
            .ToArray();
    }

    private static bool IsFacility(Measure measure)
        => !measure.Disabled && measure.Availability.HasFlag(MeasureAvailability.Facility);
}
