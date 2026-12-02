using FinWell.Domain.Calendar;

namespace FinWell.Application.Model;

public enum CardStatus { Active, Blocked, Closed }

/// <summary>Brazilian credit card. Never stores the full number, CVV or credentials.</summary>
public sealed class CreditCard : Entity
{
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    public required string Issuer { get; set; }
    public string? LastDigits { get; set; }
    public long LimitCents { get; set; }
    public long? IssuerAvailableLimitCents { get; set; }
    public DateOnly? IssuerAvailableLimitOn { get; set; }
    public int ClosingDay { get; set; }
    public int DueDay { get; set; }
    public ShiftPolicy DueShift { get; set; } = ShiftPolicy.Next;
    public CardStatus Status { get; set; }
    public string? Color { get; set; }
}

public enum PurchaseStatus { Planned, Confirmed, Cancelled }

/// <summary>Whether the budget counts the whole purchase in its month or each installment in its statement month.</summary>
public enum BudgetCompetence { Purchase, Installment }

public sealed class CardPurchase : Entity
{
    public Guid CardId { get; set; }
    public PurchaseStatus Status { get; set; }
    public DateOnly PurchasedOn { get; set; }
    public long TotalCents { get; set; }
    public int InstallmentCount { get; set; }
    public required string Description { get; set; }
    public string? Merchant { get; set; }
    public Guid CategoryId { get; set; }

    /// <summary>First day of the month of the first statement.</summary>
    public DateOnly FirstStatementMonth { get; set; }

    public bool FirstStatementOverridden { get; set; }
    public BudgetCompetence BudgetCompetence { get; set; }
    public Guid? TransactionId { get; set; }
    public EntrySource Source { get; set; }
    public string? Notes { get; set; }
    public uint Version { get; set; }
    public List<Installment> Installments { get; set; } = [];
}

public sealed class Installment : Entity
{
    public Guid PurchaseId { get; set; }
    public int Number { get; set; }
    public long AmountCents { get; set; }
    public Guid StatementId { get; set; }
    public bool Cancelled { get; set; }
    public Guid? ExternalRecordId { get; set; }
}

public sealed class Statement : Entity
{
    public Guid CardId { get; set; }

    /// <summary>First day of the due month (statement identity).</summary>
    public DateOnly Month { get; set; }

    public DateOnly PeriodStart { get; set; }
    public DateOnly ClosingDate { get; set; }
    public DateOnly DueDate { get; set; }
    public uint Version { get; set; }
}

public sealed class StatementPayment : Entity
{
    public Guid StatementId { get; set; }
    public Guid TransactionId { get; set; }
    public long AmountCents { get; set; }
    public DateOnly PaidOn { get; set; }
    public bool Reversed { get; set; }
}

public enum AdjustmentKind { Credit, Refund, Fee, Interest, Fine, RevolvingCredit, Other }

/// <summary>Explicit change to a statement total (positive increases the bill, negative is a credit).</summary>
public sealed class StatementAdjustment : Entity
{
    public Guid StatementId { get; set; }
    public AdjustmentKind Kind { get; set; }
    public long AmountCents { get; set; }
    public required string Description { get; set; }
    public DateOnly On { get; set; }
    public Guid? TransactionId { get; set; }
}
