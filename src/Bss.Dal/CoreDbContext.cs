using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.Core.Bl.Data;
using Bss.Core.Bl.Models;
using Bss.Notifications.Data;
using Bss.Notifications.Models;
using Bss.UserValues.Data;
using Bss.UserValues.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bss.Dal;

public class CoreDbContext : DbContext, ICoreDbContext, IUserValuesDbContext, IAthletesDbContext, INotificationsDbContext,
    ICombineDayDbContext
{
    public DbSet<Computation> Computations => Set<Computation>();

    public DbSet<Measure> Measures => Set<Measure>();

    public DbSet<UserMeasureValue> UserMeasureValues => Set<UserMeasureValue>();

    public DbSet<Athlete> Athletes => Set<Athlete>();

    public DbSet<AthleteMeasureValue> AthleteMeasureValues => Set<AthleteMeasureValue>();

    public DbSet<AthleteShareLink> AthleteShareLinks => Set<AthleteShareLink>();

    public DbSet<EmailOutboxItem> EmailOutboxItems => Set<EmailOutboxItem>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

    public DbSet<CombineDayRequest> CombineDayRequests => Set<CombineDayRequest>();

    public DbSet<CombineDayTicket> CombineDayTickets => Set<CombineDayTicket>();

    public CoreDbContext(DbContextOptions<CoreDbContext> options)
        : base(options)
    {
    }

    IQueryable<Computation> ICoreDbContext.Computations => Computations.AsQueryable();

    IQueryable<Measure> ICoreDbContext.Measures => Measures.AsQueryable();

    IQueryable<UserMeasureValue> IUserValuesDbContext.UserMeasureValues => UserMeasureValues.AsQueryable();

    IQueryable<Athlete> IAthletesDbContext.Athletes => Athletes.AsQueryable();

    IQueryable<AthleteMeasureValue> IAthletesDbContext.AthleteMeasureValues => AthleteMeasureValues.AsQueryable();

    IQueryable<AthleteShareLink> IAthletesDbContext.AthleteShareLinks => AthleteShareLinks.AsQueryable();

    IQueryable<EmailOutboxItem> INotificationsDbContext.EmailOutboxItems => EmailOutboxItems.AsQueryable();

    IQueryable<Notification> INotificationsDbContext.Notifications => Notifications.AsQueryable();

    IQueryable<NotificationPreference> INotificationsDbContext.NotificationPreferences => NotificationPreferences.AsQueryable();

    IQueryable<CombineDayRequest> ICombineDayDbContext.CombineDayRequests => CombineDayRequests.AsQueryable();

    IQueryable<CombineDayTicket> ICombineDayDbContext.CombineDayTickets => CombineDayTickets.AsQueryable();

    IEnumerable<T> INotificationsDbContext.Staged<T>()
        => ChangeTracker.Entries<T>().Where(x => x.State == EntityState.Added).Select(x => x.Entity);

    void INotificationsDbContext.ClearTracked() => ChangeTracker.Clear();

    Task<IDbContextTransaction> INotificationsDbContext.BeginTransactionAsync(CancellationToken cancellationToken)
        => Database.BeginTransactionAsync(cancellationToken);

    Task<IDbContextTransaction> IAthletesDbContext.BeginTransactionAsync(CancellationToken cancellationToken)
        => Database.BeginTransactionAsync(cancellationToken);

    async Task<EmailOutboxItem?> INotificationsDbContext.ClaimNextDueEmailAsync(DateTime now, CancellationToken cancellationToken)
    {
        if (Database.CurrentTransaction == null)
        {
            throw new InvalidOperationException("Claim outbox emails inside a transaction: the row lock lasts until it ends.");
        }

        var pending = nameof(EmailOutboxStatus.Pending);
        var rows = await EmailOutboxItems
            .FromSql($"""
                SELECT * FROM "EmailOutboxItems"
                WHERE "Status" = {pending} AND "NextAttemptAt" <= {now}
                ORDER BY "NextAttemptAt", "CreatedAt"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);

        return rows.SingleOrDefault();
    }

    public void Delete<T>(T entity)
        => Remove(entity!);

    public void Push<T>(T entity)
        => Add(entity!);

    public void Detach<T>(T entity)
        => Entry(entity!).State = EntityState.Detached;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(CoreDbContext).Assembly,
            x => x.Namespace!.EndsWith(nameof(Core)));
        base.OnModelCreating(modelBuilder);
    }
}