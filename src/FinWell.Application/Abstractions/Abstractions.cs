using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FinWell.Application.Abstractions;

/// <summary>Unit of work over the single transactional database. Not a generic repository.</summary>
public interface IFinWellDb
{
    DbSet<Workspace> Workspaces { get; }
    DbSet<LedgerAccount> LedgerAccounts { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<Posting> Postings { get; }
    DbSet<Account> Accounts { get; }
    DbSet<Category> Categories { get; }
    DbSet<Transaction> Transactions { get; }
    DbSet<TransactionSplit> TransactionSplits { get; }
    DbSet<Holiday> Holidays { get; }
    DbSet<CreditCard> CreditCards { get; }
    DbSet<CardPurchase> CardPurchases { get; }
    DbSet<Installment> Installments { get; }
    DbSet<Statement> Statements { get; }
    DbSet<StatementPayment> StatementPayments { get; }
    DbSet<StatementAdjustment> StatementAdjustments { get; }
    DbSet<BudgetMonth> BudgetMonths { get; }
    DbSet<BudgetLine> BudgetLines { get; }
    DbSet<ReservationBucket> ReservationBuckets { get; }
    DbSet<ReservationMovement> ReservationMovements { get; }
    DbSet<Schedule> Schedules { get; }
    DbSet<Occurrence> Occurrences { get; }
    DbSet<Loan> Loans { get; }
    DbSet<LoanInstallment> LoanInstallments { get; }
    DbSet<Goal> Goals { get; }
    DbSet<Scenario> Scenarios { get; }
    DbSet<ImportBatch> ImportBatches { get; }
    DbSet<ExternalRecord> ExternalRecords { get; }
    DbSet<ExternalConnection> ExternalConnections { get; }
    DbSet<InboxMessage> InboxMessages { get; }
    DbSet<JobRun> JobRuns { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<PendingAction> PendingActions { get; }
    DbSet<AuditEvent> AuditEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Starts a transaction unless one is already active (then returns null).</summary>
    Task<IDbContextTransaction?> BeginTransactionIfNoneAsync(CancellationToken ct = default);

    bool IsUniqueViolation(Exception exception);

    /// <summary>Discards tracked changes after a failed save.</summary>
    void ClearChanges();
}

public enum Channel { Web, Mcp, Job, System }

/// <summary>Who is acting and in which workspace. Scoped per request or job run.</summary>
public sealed class RequestContext
{
    public Guid WorkspaceId { get; private set; }
    public string Actor { get; private set; } = "anonymous";
    public Channel Channel { get; private set; } = Channel.System;
    public bool IsAuthenticated => WorkspaceId != Guid.Empty;

    public void Set(Guid workspaceId, string actor, Channel channel)
    {
        WorkspaceId = workspaceId;
        Actor = actor;
        Channel = channel;
    }
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Today in the configured financial time zone (default America/Sao_Paulo).</summary>
    DateOnly Today { get; }
}
