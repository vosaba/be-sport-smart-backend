using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bss.Notifications.Data;

/// <summary>
/// The notifications module's tables. Resolves to the same scoped <c>CoreDbContext</c> instance as every other
/// module's interface (01-base B2 "One unit of work"), so an outbox row is saved in the same SaveChanges as the
/// change that causes it.
/// </summary>
public interface INotificationsDbContext
{
    IQueryable<EmailOutboxItem> EmailOutboxItems { get; }

    void Push<T>(T entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the next due Pending email (<c>FOR UPDATE SKIP LOCKED</c>): another dispatcher run never gets the same
    /// row while this transaction holds it. Call inside <see cref="BeginTransactionAsync"/>.
    /// </summary>
    Task<EmailOutboxItem?> ClaimNextDueEmailAsync(DateTime now, CancellationToken cancellationToken = default);
}
