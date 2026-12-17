using FinWell.Application.Model;
using FinWell.Domain.Calendar;

namespace FinWell.Application.Cards;

public sealed record CreateCardRequest(
    string Name, string Issuer, long LimitCents, int ClosingDay, int DueDay,
    string? LastDigits = null, ShiftPolicy DueShift = ShiftPolicy.Next, string? Color = null);

public sealed record UpdateCardRequest(
    string Name, string Issuer, long LimitCents, int ClosingDay, int DueDay,
    string? LastDigits, ShiftPolicy DueShift, CardStatus Status, string? Color);

public sealed record IssuerLimitRequest(long AvailableCents, DateOnly On);

public sealed record PurchaseRequest(
    DateOnly PurchasedOn,
    long TotalCents,
    int InstallmentCount,
    string Description,
    Guid CategoryId,
    string? Merchant = null,
    string? FirstStatementMonth = null,
    BudgetCompetence BudgetCompetence = BudgetCompetence.Purchase,
    bool Planned = false,
    string? Notes = null,
    IReadOnlyList<long>? InstallmentAmounts = null);

public sealed record CorrectPurchaseCycleRequest(string ExpectedFirstStatementMonth, string FirstStatementMonth, string Reason);

public sealed record CancelPurchaseRequest(string Reason, DateOnly? Date = null);

public sealed record PayStatementRequest(Guid FromAccountId, long AmountCents, DateOnly PaidOn);

public sealed record AdjustmentRequest(AdjustmentKind Kind, long AmountCents, string Description, DateOnly On, Guid? CategoryId = null);

public sealed record PreviewInstallmentDto(int Number, long AmountCents, string StatementMonth, DateOnly ClosingDate, DateOnly DueDate);

/// <summary>Impact of a purchase before confirming: debt and limit change; cash does not change.</summary>
public sealed record PurchasePreviewDto(
    IReadOnlyList<PreviewInstallmentDto> Installments,
    string FirstStatementMonth,
    string SuggestedFirstStatementMonth,
    bool PurchaseOnClosingDay,
    long DebtBeforeCents,
    long DebtAfterCents,
    long AvailableLimitBeforeCents,
    long AvailableLimitAfterCents,
    long CashImpactCents,
    bool ExceedsLimit);

public sealed record InstallmentDto(Guid Id, int Number, long AmountCents, Guid StatementId, string StatementMonth, bool Cancelled);

public sealed record PurchaseDto(
    Guid Id, Guid CardId, PurchaseStatus Status, DateOnly PurchasedOn, long TotalCents, int InstallmentCount,
    string Description, string? Merchant, Guid CategoryId, string FirstStatementMonth, BudgetCompetence BudgetCompetence,
    IReadOnlyList<InstallmentDto> Installments, Guid? TransactionId);

public enum StatementCycleState { Open, Closed }

public enum StatementSettlement { NothingDue, Unpaid, PartiallyPaid, Paid, Credit }

public sealed record StatementSummaryDto(
    Guid Id, Guid CardId, string Month, DateOnly PeriodStart, DateOnly ClosingDate, DateOnly DueDate,
    long TotalCents, long PaidCents, long OpenCents, StatementCycleState CycleState, StatementSettlement Settlement, bool Overdue);

public sealed record StatementItemDto(Guid InstallmentId, Guid PurchaseId, string Description, string? Merchant, DateOnly PurchasedOn, int Number, int Count, long AmountCents);

public sealed record StatementPaymentDto(Guid Id, Guid TransactionId, long AmountCents, DateOnly PaidOn, bool Reversed);

public sealed record StatementAdjustmentDto(Guid Id, AdjustmentKind Kind, long AmountCents, string Description, DateOnly On);

public sealed record StatementDto(
    Guid Id, Guid CardId, string CardName, string Month, DateOnly PeriodStart, DateOnly ClosingDate, DateOnly DueDate,
    long TotalCents, long PaidCents, long OpenCents, StatementCycleState CycleState, StatementSettlement Settlement, bool Overdue,
    long CoverageCents, long UncoveredCents,
    IReadOnlyList<StatementItemDto> Items, IReadOnlyList<StatementPaymentDto> Payments, IReadOnlyList<StatementAdjustmentDto> Adjustments);

public sealed record CardDto(
    Guid Id, Guid AccountId, string Name, string Issuer, string? LastDigits, int ClosingDay, int DueDay, ShiftPolicy DueShift,
    CardStatus Status, string? Color, long LimitCents, long DebtCents, long AvailableLimitEstimatedCents,
    long? IssuerAvailableLimitCents, DateOnly? IssuerAvailableLimitOn, long? LimitDivergenceCents,
    StatementSummaryDto? CurrentStatement, StatementSummaryDto? NextStatement, long OverdueCents);

/// <summary>Extension points used by the budget module (reservations follow card events).</summary>
public interface ICardEventsHandler
{
    Task OnPurchaseConfirmedAsync(CardPurchase purchase, Statement firstStatement, CancellationToken ct);

    Task OnStatementPaidAsync(Statement statement, long amountCents, DateOnly paidOn, CancellationToken ct);
}
