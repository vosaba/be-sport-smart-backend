using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.MeasurePoints;
using Bss.Infrastructure.Shared.Abstractions;

namespace Bss.Core.Engine.Services.AvailableMeasures;

/// <summary>
/// The measure list of <c>GetAvailableMeasures</c>, for a given visibility: what a guest or a signed-in parent sees.
/// The shared link (G6-C5) builds it as for the signed-in owner, whoever opens the link, so boxes with
/// <c>User</c> availability are not dropped for the anonymous reader.
/// </summary>
public interface IAvailableMeasuresService
{
    /// <param name="isSignedIn">Build the list as for a signed-in parent (true) or a guest (false).</param>
    /// <param name="includeFacility">Also return the facility measures, flagged <c>atFacility</c>.</param>
    AvailableMeasureDto[] Get(bool isSignedIn, bool includeFacility);
}

internal sealed class AvailableMeasuresService(
    ILocalCacheCollection<Measure> measuresCacheCollection,
    IMeasurePointsService measurePointsService) : IAvailableMeasuresService
{
    public AvailableMeasureDto[] Get(bool isSignedIn, bool includeFacility)
    {
        var points = measurePointsService.GetPoints();

        return measuresCacheCollection
            .GetAll()
            .Where(x => x.IsVisibleForUser(isSignedIn) || includeFacility && IsFacility(x))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Availability)
            .Select(x => new AvailableMeasureDto
            {
                Name = x.Name,
                Type = x.Type,
                MinValue = x.MinValue,
                MaxValue = x.MaxValue,
                Availability = x.Availability,
                MeasurableByUser = x.IsMeasurableByUser(isSignedIn),
                Options = x.Options,
                AtFacility = IsFacility(x),
                Points = points.TryGetValue(x.Name, out var p) ? p : 0,
            })
            .ToArray();
    }

    private static bool IsFacility(Measure measure)
        => !measure.Disabled && measure.Availability.HasFlag(MeasureAvailability.Facility);
}
