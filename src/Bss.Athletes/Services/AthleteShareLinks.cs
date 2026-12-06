using System.Data.Common;
using System.Globalization;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Bss.Athletes.Services;

/// <summary>
/// Read-only links to an athlete's card (G6-C5). Ownership is the caller's job (commands load the athlete with
/// <see cref="AthleteAccess"/>; the dev seed passes its own athlete). Only the SHA-256 of a code is stored, so a code
/// is returned once, by <see cref="CreateAsync"/>, and can't be shown again: "a new link" replaces it.
/// Never logs a code, a hash or a name.
/// </summary>
public sealed class AthleteShareLinks(IAthletesDbContext dbContext, ShareCodes codes, TimeProvider timeProvider)
{
    private const string UniqueViolation = "23505";

    /// <summary>The athlete's working link, or null when none is on.</summary>
    public Task<AthleteShareLink?> GetActiveAsync(Guid athleteId, CancellationToken ct)
        => dbContext.AthleteShareLinks
            .Where(x => x.AthleteId == athleteId && x.RevokedAt == null)
            .SingleOrDefaultAsync(ct);

    /// <summary>
    /// Creates a link with a new code and returns the code (the only time it is ever available). With a link already
    /// on: <paramref name="replace"/> false refuses with <see cref="AthleteErrorCodes.ShareLinkActive"/> (errorData
    /// <c>createdOn</c>); true turns the old link off and creates the new one in one transaction, so the old code stops
    /// working at once. Two creates at the same moment: one wins, the other gets <c>ShareLinkActive</c>.
    /// </summary>
    public async Task<(string Code, AthleteShareLink Link)> CreateAsync(Athlete athlete, bool replace, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var active = await GetActiveAsync(athlete.Id, ct);
        if (active is not null && !replace)
        {
            throw Active(active);
        }

        var code = codes.NewCode();
        var link = new AthleteShareLink(athlete.Id, ShareCodes.Hash(code), now);

        await using var transaction = await dbContext.BeginTransactionAsync(ct);
        try
        {
            if (active is not null)
            {
                // Saved first: the partial unique index (one active link per athlete) is checked per statement.
                active.Revoke(now);
                await dbContext.SaveChangesAsync(ct);
            }

            dbContext.Push(link);
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: UniqueViolation })
        {
            // Another create for this athlete got in first.
            dbContext.Detach(link);
            if (active is not null)
            {
                dbContext.Detach(active);
            }

            throw new OperationException(
                "A read-only link for this athlete is already on.",
                AthleteErrorCodes.ShareLinkActive,
                new Dictionary<string, string>());
        }

        return (code, link);
    }

    /// <summary>Turns the athlete's link off (the code answers 404 at once). Nothing to turn off: does nothing.</summary>
    public async Task RevokeAsync(Athlete athlete, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var links = await dbContext.AthleteShareLinks
            .Where(x => x.AthleteId == athlete.Id && x.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var link in links)
        {
            link.Revoke(now);
        }

        if (links.Count > 0)
        {
            await dbContext.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// The athlete a working code points to; null for a malformed code (no query at all), an unknown code or a code
    /// whose link is off. The three can't be told apart by the caller.
    /// </summary>
    public async Task<Athlete?> FindAthleteAsync(string? code, CancellationToken ct)
    {
        if (!ShareCodes.IsWellFormed(code))
        {
            return null;
        }

        var hash = ShareCodes.Hash(code!);
        var athleteId = await dbContext.AthleteShareLinks
            .Where(x => x.CodeHash == hash && x.RevokedAt == null)
            .Select(x => (Guid?)x.AthleteId)
            .SingleOrDefaultAsync(ct);

        return athleteId is null
            ? null
            : await dbContext.Athletes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == athleteId, ct);
    }

    private static OperationException Active(AthleteShareLink active)
        => new(
            "A read-only link for this athlete is already on.",
            AthleteErrorCodes.ShareLinkActive,
            new Dictionary<string, string>
            {
                ["createdOn"] = active.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
}
