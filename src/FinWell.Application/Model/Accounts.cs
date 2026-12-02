using FinWell.Domain.Budget;

namespace FinWell.Application.Model;

public enum AccountKind { Checking, Savings, Wallet, Benefit, CreditCard, Loan, OtherAsset, OtherLiability }

/// <summary>Free = counts towards free cash; Restricted = e.g. meal vouchers, kept apart by default.</summary>
public enum LiquidityScope { Free, Restricted }

public sealed class Account : Entity
{
    public required string Name { get; set; }
    public AccountKind Kind { get; set; }
    public string? Institution { get; set; }
    public LiquidityScope Liquidity { get; set; }
    public Guid LedgerAccountId { get; set; }
    public bool Archived { get; set; }

    public bool IsCash => Kind is AccountKind.Checking or AccountKind.Savings or AccountKind.Wallet or AccountKind.Benefit;
    public bool IsLiability => Kind is AccountKind.CreditCard or AccountKind.Loan or AccountKind.OtherLiability;
}

public enum CategoryKind { Income, Expense }

public sealed class Category : Entity
{
    public required string Name { get; set; }
    public CategoryKind Kind { get; set; }
    public CategoryPolicy Policy { get; set; }
    public bool Rollover { get; set; }
    public bool AllowNegativeRollover { get; set; }

    /// <summary>When a card purchase is confirmed, move this category's envelope reserve to the statement.</summary>
    public bool MoveToBillCoverage { get; set; }

    public Guid LedgerAccountId { get; set; }
    public Guid? ParentId { get; set; }
    public bool Archived { get; set; }
    public string? Color { get; set; }
}

public enum TransactionKind { Income, Expense, Transfer, Adjustment, OpeningBalance, CardPurchase, StatementPayment, LoanPayment }

public enum TransactionStatus { Posted, Reversed }

/// <summary>User-facing movement, backed by exactly one journal entry.</summary>
public sealed class Transaction : Entity
{
    public TransactionKind Kind { get; set; }
    public TransactionStatus Status { get; set; }
    public DateOnly OccurredOn { get; set; }
    public DateOnly PostedOn { get; set; }

    /// <summary>First day of the budget competence month.</summary>
    public DateOnly CompetenceMonth { get; set; }

    public required string Description { get; set; }
    public string? Payee { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CounterAccountId { get; set; }

    /// <summary>Signed effect on AccountId: negative = money/credit leaves, positive = enters.</summary>
    public long AmountCents { get; set; }

    public Guid JournalEntryId { get; set; }
    public Guid? ReversalOfTransactionId { get; set; }
    public Guid? ReversedByTransactionId { get; set; }
    public EntrySource Source { get; set; }
    public string? Notes { get; set; }
    public List<string> Tags { get; set; } = [];
    public List<TransactionSplit> Splits { get; set; } = [];
}

public sealed class TransactionSplit : Entity
{
    public Guid TransactionId { get; set; }
    public Guid CategoryId { get; set; }

    /// <summary>Positive magnitude assigned to the category.</summary>
    public long AmountCents { get; set; }

    public string? Memo { get; set; }
}

public sealed class Holiday : Entity
{
    public DateOnly Date { get; set; }
    public required string Name { get; set; }
    public bool AppliesToBanking { get; set; } = true;
    public bool AppliesToLabor { get; set; } = true;
}
