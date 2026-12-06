using Bss.Athletes.Models;

namespace Bss.Athletes.Data;

/// <summary>
/// The athletes' tables. Resolves to the same scoped <c>CoreDbContext</c> instance as every other module's
/// interface, so changes staged by several modules (deletion guards, outbox rows) are saved in one SaveChanges.
/// </summary>
public interface IAthletesDbContext
{
    IQueryable<Athlete> Athletes { get; }

    IQueryable<AthleteMeasureValue> AthleteMeasureValues { get; }

    void Push<T>(T entity);

    void Delete<T>(T entity);

    /// <summary>Stops tracking an entity (used to retry a save after a unique-key race).</summary>
    void Detach<T>(T entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
