using Bss.Athletes.Models;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bss.Athletes.Data;

/// <summary>
/// The athletes' tables. Resolves to the same scoped <c>CoreDbContext</c> instance as every other module's
/// interface, so changes staged by several modules (deletion guards, outbox rows) are saved in one SaveChanges.
/// </summary>
public interface IAthletesDbContext
{
    IQueryable<Athlete> Athletes { get; }

    IQueryable<AthleteMeasureValue> AthleteMeasureValues { get; }

    /// <summary>Read-only links to an athlete's card (G6-C5); only code hashes are stored.</summary>
    IQueryable<AthleteShareLink> AthleteShareLinks { get; }

    void Push<T>(T entity);

    void Delete<T>(T entity);

    /// <summary>Stops tracking an entity (used to retry a save after a unique-key race).</summary>
    void Detach<T>(T entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// A transaction on the shared core database (account deletion runs every contributor in one). Every module's
    /// SaveChanges and ExecuteDelete on the shared context joins it until it ends.
    /// </summary>
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
