using Bss.CombineDay.Models;

namespace Bss.CombineDay.Data;

/// <summary>
/// The Combine Day tables. Resolves to the same scoped <c>CoreDbContext</c> instance as every other module's interface
/// (01-base B2 "One unit of work"), so a ticket change, the athlete's deletion, notifications and outbox emails are
/// saved in one SaveChanges.
/// </summary>
public interface ICombineDayDbContext
{
    IQueryable<CombineDayRequest> CombineDayRequests { get; }

    IQueryable<CombineDayTicket> CombineDayTickets { get; }

    void Push<T>(T entity);

    void Delete<T>(T entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
