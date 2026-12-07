using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Dto;
using Bss.CombineDay.Models;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>
/// A ticket's coach results (G5-C7). The values themselves live in the athlete's value rows (written by B2's
/// <c>IAthleteValueWriter</c> with source Coach); a ticket's results are its athlete's Coach rows of the facility
/// measures on the ticket's <see cref="CombineDayTicket.ResultsMeasuredOn"/>. "Every facility measure" is read from the
/// measure list (enabled measures flagged <see cref="MeasureAvailability.Facility"/>: shuttle run, throw and kick), so
/// adding or removing one changes what "all results are in" means.
/// </summary>
public sealed class CombineDayResults(IAthletesDbContext athletesDb, ILocalCacheCollection<Measure> measures)
{
    /// <summary>The facility measures in the measure list's order.</summary>
    public IReadOnlyList<Measure> FacilityMeasures()
        => measures.GetAll()
            .Where(x => !x.Disabled && x.Availability.HasFlag(MeasureAvailability.Facility))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>Every ticket's results (no results yet: <see cref="CombineDayTicketResultsDto.None"/>), by ticket id.</summary>
    public async Task<Dictionary<Guid, CombineDayTicketResultsDto>> ForTicketsAsync(
        IEnumerable<CombineDayTicket> tickets, CancellationToken ct)
    {
        var list = tickets.ToList();
        var facility = FacilityMeasures();
        var names = facility.Select(x => x.Name).ToList();
        var measured = list.Where(x => x.AthleteId != null && x.ResultsMeasuredOn != null).ToList();

        var rows = new List<AthleteMeasureValue>();
        if (measured.Count > 0 && names.Count > 0)
        {
            var athleteIds = measured.Select(x => x.AthleteId!.Value).Distinct().ToList();
            var days = measured.Select(x => x.ResultsMeasuredOn!.Value).Distinct().ToList();
            rows = await athletesDb.AthleteMeasureValues
                .AsNoTracking()
                .Where(x => athleteIds.Contains(x.AthleteId)
                    && x.Source == ValueSource.Coach
                    && names.Contains(x.MeasureName)
                    && days.Contains(x.MeasuredOn))
                .ToListAsync(ct);
        }

        return list.Distinct().ToDictionary(x => x.Id, x => Of(x, facility, rows));
    }

    /// <summary>
    /// The results the parent sees: only Completed tickets have them ("Mia's results are in"); partial results stay
    /// with staff until the last one is in.
    /// </summary>
    public Task<Dictionary<Guid, CombineDayTicketResultsDto>> ForParentAsync(IEnumerable<CombineDayRequest> requests, CancellationToken ct)
        => ForTicketsAsync(requests.SelectMany(x => x.Tickets).Where(x => x.Status == CombineDayTicketStatus.Completed), ct);

    /// <summary>The facility measures (by name) that have a Coach row for this athlete on this day.</summary>
    public async Task<HashSet<string>> EnteredAsync(Guid athleteId, DateOnly measuredOn, CancellationToken ct)
    {
        var names = FacilityMeasures().Select(x => x.Name).ToList();
        var entered = await athletesDb.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => x.AthleteId == athleteId && x.Source == ValueSource.Coach && x.MeasuredOn == measuredOn && names.Contains(x.MeasureName))
            .Select(x => x.MeasureName)
            .ToListAsync(ct);
        return entered.ToHashSet(StringComparer.Ordinal);
    }

    private static CombineDayTicketResultsDto Of(CombineDayTicket ticket, IReadOnlyList<Measure> facility, List<AthleteMeasureValue> rows)
    {
        if (ticket.AthleteId is not { } athleteId || ticket.ResultsMeasuredOn is not { } day)
        {
            return CombineDayTicketResultsDto.None(facility.Count) with { MeasuredOn = ticket.ResultsMeasuredOn };
        }

        var values = facility
            .Select(measure => rows.FirstOrDefault(x => x.AthleteId == athleteId && x.MeasuredOn == day && x.MeasureName == measure.Name))
            .Where(x => x is not null && (x.Value is not null || x.Notation is not null))
            .Select(x => new CombineDayResultValueDto
            {
                Measure = x!.MeasureName,
                Value = x.Value,
                Notation = x.Notation,
                MeasuredOn = x.MeasuredOn,
            })
            .ToArray();

        return new CombineDayTicketResultsDto
        {
            MeasuredOn = day,
            Entered = values.Length,
            Needed = facility.Count,
            Values = values,
        };
    }
}
