using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Services;

/// <summary>
/// Section "athletes" of "download my data" and account deletion (G4-C2): every athlete with every value row;
/// deletion removes the parent's athletes (values cascade). Runs last (<see cref="IAccountDataContributor.AthletesOrder"/>),
/// so modules whose rows point at athletes still see them while they clean up. The athlete's id is exported so other
/// sections that name an athlete id (notifications, Combine Day tickets) can be matched to the athlete in the file.
/// </summary>
internal class AthletesAccountDataContributor(IAthletesDbContext dbContext) : IAccountDataContributor
{
    public string Section => "athletes";

    public int Order => IAccountDataContributor.AthletesOrder;

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct)
    {
        var athletes = await dbContext.Athletes
            .AsNoTracking()
            .Where(x => x.ParentUserId == userId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

        var ids = athletes.Select(x => x.Id).ToList();
        var values = await dbContext.AthleteMeasureValues
            .AsNoTracking()
            .Where(x => ids.Contains(x.AthleteId))
            .OrderBy(x => x.MeasureName).ThenBy(x => x.MeasuredOn)
            .ToListAsync(ct);

        return athletes.Select(x => new
        {
            id = x.Id,
            name = x.Name,
            birthYear = x.BirthYear,
            birthMonth = x.BirthMonth,
            gender = x.Gender,
            colour = x.Colour,
            plays = x.Plays.Select(p => new { sport = p.Sport, position = p.Position }).ToArray(),
            consentGivenAt = x.ConsentGivenAt,
            consentVersion = x.ConsentVersion,
            createdAt = x.CreatedAt,
            updatedAt = x.UpdatedAt,
            values = values.Where(v => v.AthleteId == x.Id).Select(v => new
            {
                measure = v.MeasureName,
                value = v.Value,
                notation = v.Notation,
                measuredOn = v.MeasuredOn,
                source = v.Source.ToString(),
                createdAt = v.CreatedAt,
            }).ToArray(),
        }).ToArray();
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        var athletes = await dbContext.Athletes.Where(x => x.ParentUserId == userId).ToListAsync(ct);
        foreach (var athlete in athletes)
        {
            dbContext.Delete(athlete);
        }

        await dbContext.SaveChangesAsync(ct);
    }
}
