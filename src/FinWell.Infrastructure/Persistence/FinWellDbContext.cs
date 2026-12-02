using System.Linq.Expressions;
using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FinWell.Infrastructure.Persistence;

public sealed class FinWellDbContext(DbContextOptions<FinWellDbContext> options, RequestContext request, IClock clock)
    : DbContext(options), IFinWellDb
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<Posting> Postings => Set<Posting>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionSplit> TransactionSplits => Set<TransactionSplit>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<CreditCard> CreditCards => Set<CreditCard>();
    public DbSet<CardPurchase> CardPurchases => Set<CardPurchase>();
    public DbSet<Installment> Installments => Set<Installment>();
    public DbSet<Statement> Statements => Set<Statement>();
    public DbSet<StatementPayment> StatementPayments => Set<StatementPayment>();
    public DbSet<StatementAdjustment> StatementAdjustments => Set<StatementAdjustment>();
    public DbSet<BudgetMonth> BudgetMonths => Set<BudgetMonth>();
    public DbSet<BudgetLine> BudgetLines => Set<BudgetLine>();
    public DbSet<ReservationBucket> ReservationBuckets => Set<ReservationBucket>();
    public DbSet<ReservationMovement> ReservationMovements => Set<ReservationMovement>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Occurrence> Occurrences => Set<Occurrence>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanInstallment> LoanInstallments => Set<LoanInstallment>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<Scenario> Scenarios => Set<Scenario>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ExternalRecord> ExternalRecords => Set<ExternalRecord>();
    public DbSet<ExternalConnection> ExternalConnections => Set<ExternalConnection>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<PendingAction> PendingActions => Set<PendingAction>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    /// <summary>Used by the global query filter; evaluated per query.</summary>
    internal Guid CurrentWorkspaceId => request.WorkspaceId;

    public async Task<IDbContextTransaction?> BeginTransactionIfNoneAsync(CancellationToken ct = default) =>
        Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;

    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public void ClearChanges() => ChangeTracker.Clear();

    async Task<int> IFinWellDb.SaveChangesAsync(CancellationToken ct) => await SaveChangesAsync(ct);

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is JournalEntry or Posting or AuditEvent && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Ledger and audit records are append-only.");

            if (entry is { State: EntityState.Added, Entity: Entity e })
            {
                if (e.WorkspaceId == Guid.Empty) e.WorkspaceId = request.WorkspaceId;
                if (e.WorkspaceId == Guid.Empty) throw new InvalidOperationException("No workspace in context.");
                if (e.CreatedAt == default) e.CreatedAt = now;
            }
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        var enums = typeof(Entity).Assembly.GetTypes()
            .Concat(typeof(Domain.DomainException).Assembly.GetTypes())
            .Where(t => t.IsEnum && t.IsPublic);
        foreach (var t in enums)
        {
            builder.Properties(t).HaveConversion<string>().HaveMaxLength(40);
            builder.Properties(typeof(Nullable<>).MakeGenericType(t)).HaveConversion<string>().HaveMaxLength(40);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinWellDbContext).Assembly);

        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType).Where(t => t.IsAssignableTo(typeof(Entity))))
        {
            var param = Expression.Parameter(type, "e");
            var body = Expression.Equal(
                Expression.Property(param, nameof(Entity.WorkspaceId)),
                Expression.Property(Expression.Constant(this), nameof(CurrentWorkspaceId)));
            modelBuilder.Entity(type).HasQueryFilter(Expression.Lambda(body, param));
            modelBuilder.Entity(type).HasIndex(nameof(Entity.WorkspaceId));
            // Ids are generated client-side (UUIDv7); new entities reached through navigations must be inserted.
            modelBuilder.Entity(type).Property(nameof(Entity.Id)).ValueGeneratedNever();
        }

        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
