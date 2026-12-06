using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Microsoft.Extensions.Logging;

namespace Bss.Athletes.Services;

/// <summary>
/// Runs every <see cref="IAccountDataContributor"/> in <see cref="IAccountDataContributor.Order"/> (then by section).
/// Delete: one transaction on the shared core database, one SaveChanges at the end, commit; if any contributor throws,
/// the transaction rolls back and nothing is removed. Logs the user id and section names only.
/// </summary>
internal sealed class AccountData(
    IEnumerable<IAccountDataContributor> contributors,
    IAthletesDbContext dbContext,
    ILogger<AccountData> logger) : IAccountData
{
    public async Task<IReadOnlyDictionary<string, object?>> ExportAsync(Guid userId, CancellationToken ct)
    {
        // Dictionary keeps insertion order while nothing is removed: the file lists the sections in Order.
        var sections = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var contributor in Ordered())
        {
            sections[contributor.Section] = await contributor.ExportAsync(userId, ct);
        }

        return sections;
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        var ordered = Ordered();

        await using var transaction = await dbContext.BeginTransactionAsync(ct);
        var section = string.Empty;
        try
        {
            foreach (var contributor in ordered)
            {
                section = contributor.Section;
                await contributor.DeleteAsync(userId, ct);
            }

            section = "(save)";
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (Exception exception)
        {
            // The transaction rolls back when disposed. The exception goes on to the caller.
            logger.LogWarning("Account data of user {UserId}: deletion failed in section {Section} ({Error}); nothing was removed.",
                userId, section, exception.GetType().Name);
            throw;
        }
    }

    private List<IAccountDataContributor> Ordered()
    {
        var ordered = contributors
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Section, StringComparer.Ordinal)
            .ToList();

        var duplicate = ordered.GroupBy(x => x.Section, StringComparer.Ordinal).FirstOrDefault(x => x.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Two account data contributors use the section '{duplicate.Key}'.");
        }

        return ordered;
    }
}
