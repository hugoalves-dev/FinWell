using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinWell.Infrastructure.Persistence;

internal sealed class WorkspaceConfig : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> b) => b.HasIndex(x => x.OwnerEmail).IsUnique();
}

internal sealed class LedgerAccountConfig : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> b) =>
        b.HasIndex(x => new { x.WorkspaceId, x.SystemCode }).IsUnique().HasFilter("\"SystemCode\" IS NOT NULL");
}

internal sealed class JournalEntryConfig : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> b)
    {
        b.HasMany(x => x.Postings).WithOne().HasForeignKey(x => x.JournalEntryId);
        b.HasIndex(x => new { x.WorkspaceId, x.EffectiveDate });
        b.HasOne<JournalEntry>().WithMany().HasForeignKey(x => x.ReversalOfId);
    }
}

internal sealed class PostingConfig : IEntityTypeConfiguration<Posting>
{
    public void Configure(EntityTypeBuilder<Posting> b)
    {
        b.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.LedgerAccountId);
        b.HasIndex(x => new { x.LedgerAccountId, x.EffectiveDate }).IncludeProperties(x => x.AmountCents);
    }
}

internal sealed class AccountConfig : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> b)
    {
        b.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.LedgerAccountId);
        b.Property(x => x.Name).HasMaxLength(120);
        b.Ignore(x => x.IsCash);
        b.Ignore(x => x.IsLiability);
    }
}

internal sealed class CategoryConfig : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.LedgerAccountId);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentId);
        b.Property(x => x.Name).HasMaxLength(120);
    }
}

internal sealed class TransactionConfig : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.CounterAccountId);
        b.HasOne<JournalEntry>().WithMany().HasForeignKey(x => x.JournalEntryId);
        b.HasMany(x => x.Splits).WithOne().HasForeignKey(x => x.TransactionId);
        b.HasIndex(x => new { x.WorkspaceId, x.PostedOn });
        b.HasIndex(x => new { x.AccountId, x.PostedOn });
        b.Property(x => x.Notes).HasMaxLength(4000);
    }
}

internal sealed class TransactionSplitConfig : IEntityTypeConfiguration<TransactionSplit>
{
    public void Configure(EntityTypeBuilder<TransactionSplit> b)
    {
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        b.HasIndex(x => x.CategoryId);
    }
}

internal sealed class HolidayConfig : IEntityTypeConfiguration<Holiday>
{
    public void Configure(EntityTypeBuilder<Holiday> b) => b.HasIndex(x => new { x.WorkspaceId, x.Date }).IsUnique();
}

internal sealed class CreditCardConfig : IEntityTypeConfiguration<CreditCard>
{
    public void Configure(EntityTypeBuilder<CreditCard> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.HasIndex(x => x.AccountId).IsUnique();
        b.Property(x => x.LastDigits).HasMaxLength(4);
        b.ToTable(t => t.HasCheckConstraint("CK_CreditCard_Days", "\"ClosingDay\" BETWEEN 1 AND 31 AND \"DueDay\" BETWEEN 1 AND 31"));
    }
}

internal sealed class CardPurchaseConfig : IEntityTypeConfiguration<CardPurchase>
{
    public void Configure(EntityTypeBuilder<CardPurchase> b)
    {
        b.HasOne<CreditCard>().WithMany().HasForeignKey(x => x.CardId);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        b.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId);
        b.HasMany(x => x.Installments).WithOne().HasForeignKey(x => x.PurchaseId);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.CardId, x.Status });
        b.ToTable(t => t.HasCheckConstraint("CK_CardPurchase_Positive", "\"TotalCents\" > 0 AND \"InstallmentCount\" >= 1"));
    }
}

internal sealed class InstallmentConfig : IEntityTypeConfiguration<Installment>
{
    public void Configure(EntityTypeBuilder<Installment> b)
    {
        b.HasIndex(x => new { x.PurchaseId, x.Number }).IsUnique();
        b.HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId);
        b.HasIndex(x => x.StatementId);
    }
}

internal sealed class StatementConfig : IEntityTypeConfiguration<Statement>
{
    public void Configure(EntityTypeBuilder<Statement> b)
    {
        b.HasOne<CreditCard>().WithMany().HasForeignKey(x => x.CardId);
        b.HasIndex(x => new { x.CardId, x.Month }).IsUnique();
        b.HasIndex(x => new { x.WorkspaceId, x.DueDate });
        b.Property(x => x.Version).IsRowVersion();
    }
}

internal sealed class StatementPaymentConfig : IEntityTypeConfiguration<StatementPayment>
{
    public void Configure(EntityTypeBuilder<StatementPayment> b)
    {
        b.HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId);
        b.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId);
    }
}

internal sealed class StatementAdjustmentConfig : IEntityTypeConfiguration<StatementAdjustment>
{
    public void Configure(EntityTypeBuilder<StatementAdjustment> b) =>
        b.HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId);
}

internal sealed class BudgetMonthConfig : IEntityTypeConfiguration<BudgetMonth>
{
    public void Configure(EntityTypeBuilder<BudgetMonth> b) => b.HasIndex(x => new { x.WorkspaceId, x.Month }).IsUnique();
}

internal sealed class BudgetLineConfig : IEntityTypeConfiguration<BudgetLine>
{
    public void Configure(EntityTypeBuilder<BudgetLine> b)
    {
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        b.HasIndex(x => new { x.WorkspaceId, x.Month, x.CategoryId }).IsUnique();
    }
}

internal sealed class ReservationBucketConfig : IEntityTypeConfiguration<ReservationBucket>
{
    public void Configure(EntityTypeBuilder<ReservationBucket> b)
    {
        b.HasIndex(x => new { x.WorkspaceId, x.Kind, x.TargetId }).IsUnique();
        b.Property(x => x.Version).IsRowVersion();
    }
}

internal sealed class ReservationMovementConfig : IEntityTypeConfiguration<ReservationMovement>
{
    public void Configure(EntityTypeBuilder<ReservationMovement> b)
    {
        b.HasOne<ReservationBucket>().WithMany().HasForeignKey(x => x.FromBucketId);
        b.HasOne<ReservationBucket>().WithMany().HasForeignKey(x => x.ToBucketId);
        b.ToTable(t => t.HasCheckConstraint("CK_ReservationMovement_Positive", "\"AmountCents\" > 0"));
    }
}

internal sealed class ScheduleConfig : IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Schedule> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
    }
}

internal sealed class OccurrenceConfig : IEntityTypeConfiguration<Occurrence>
{
    public void Configure(EntityTypeBuilder<Occurrence> b)
    {
        b.HasOne<Schedule>().WithMany().HasForeignKey(x => x.ScheduleId);
        b.HasIndex(x => new { x.ScheduleId, x.KeyDate }).IsUnique();
        b.HasIndex(x => new { x.WorkspaceId, x.Status, x.ExpectedOn });
    }
}

internal sealed class LoanConfig : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.HasMany(x => x.Installments).WithOne().HasForeignKey(x => x.LoanId);
        b.Property(x => x.MonthlyRate).HasPrecision(12, 8);
    }
}

internal sealed class LoanInstallmentConfig : IEntityTypeConfiguration<LoanInstallment>
{
    public void Configure(EntityTypeBuilder<LoanInstallment> b) => b.HasIndex(x => new { x.LoanId, x.Number }).IsUnique();
}

internal sealed class GoalConfig : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> b) => b.HasOne<ReservationBucket>().WithMany().HasForeignKey(x => x.BucketId);
}

internal sealed class ScenarioConfig : IEntityTypeConfiguration<Scenario>
{
    public void Configure(EntityTypeBuilder<Scenario> b) => b.Property(x => x.OverridesJson).HasColumnType("jsonb");
}

internal sealed class ImportBatchConfig : IEntityTypeConfiguration<ImportBatch>
{
    public void Configure(EntityTypeBuilder<ImportBatch> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.Property(x => x.RowsJson).HasColumnType("jsonb");
    }
}

internal sealed class ExternalRecordConfig : IEntityTypeConfiguration<ExternalRecord>
{
    public void Configure(EntityTypeBuilder<ExternalRecord> b)
    {
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        b.HasIndex(x => new { x.WorkspaceId, x.Source, x.AccountId, x.ExternalId }).IsUnique();
        b.HasIndex(x => new { x.WorkspaceId, x.Status });
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
    }
}

internal sealed class ExternalConnectionConfig : IEntityTypeConfiguration<ExternalConnection>
{
    public void Configure(EntityTypeBuilder<ExternalConnection> b)
    {
        b.HasIndex(x => new { x.Provider, x.ExternalItemId }).IsUnique();
        b.Property(x => x.AccountMapJson).HasColumnType("jsonb");
    }
}

internal sealed class InboxMessageConfig : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> b)
    {
        b.HasIndex(x => new { x.Provider, x.EventId }).IsUnique();
        b.HasIndex(x => x.ProcessedAt);
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
    }
}

internal sealed class IdempotencyRecordConfig : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.HasIndex(x => new { x.WorkspaceId, x.Key }).IsUnique();
        b.Property(x => x.ResponseBody);
    }
}

internal sealed class PendingActionConfig : IEntityTypeConfiguration<PendingAction>
{
    public void Configure(EntityTypeBuilder<PendingAction> b)
    {
        // Kept as text: the approval re-checks a hash of the exact proposed bytes (jsonb would normalize them).
        b.Property(x => x.PayloadJson).HasColumnType("text");
        b.Property(x => x.ImpactJson).HasColumnType("jsonb");
        b.Property(x => x.ResultJson).HasColumnType("jsonb");
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.WorkspaceId, x.Status });
    }
}

internal sealed class AuditEventConfig : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.Property(x => x.DataJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
    }
}
