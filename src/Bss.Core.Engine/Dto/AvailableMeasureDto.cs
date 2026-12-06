using Bss.Core.Bl.Enums;

namespace Bss.Core.Engine.Dto;

public record AvailableMeasureDto 
{
    public required string Name { get; init; } = string.Empty;

    public required MeasureType Type { get; init; }

    public required double? MinValue { get; init; }

    public required double? MaxValue { get; init; }

    public required MeasureAvailability Availability { get; init; }

    public required bool MeasurableByUser { get; init; }

    public required string[] Options { get; init; } = [];

    /// <summary>Measured at a facility (Combine Day), never typed by a parent. Only returned with includeFacility.</summary>
    public bool AtFacility { get; init; }

    /// <summary>
    /// This measure's share of sharpness: a whole number; the points of all measures (facility ones included) add up
    /// to exactly 100.
    /// </summary>
    public int Points { get; init; }
}
