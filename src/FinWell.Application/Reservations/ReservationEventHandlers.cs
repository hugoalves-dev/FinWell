using FinWell.Application.Abstractions;
using FinWell.Application.Cards;
using FinWell.Application.Model;
using FinWell.Application.Transactions;
using FinWell.Domain.Budget;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Reservations;

/// <summary>
/// Explicit reservation rules (FR-03): envelope spending consumes its reserve; card purchases in categories
/// marked "move to bill coverage" move the reserve to the affected statements; paying a statement consumes its coverage.
/// All changes join the caller's unit of work, so they are atomic with the financial operation.
/// </summary>
public sealed class ReservationEventHandlers(IFinWellDb db, ReservationService reservations) : ICardEventsHandler, IExpenseRecordedHandler
{
    public async Task OnExpenseAsync(Transaction transaction, CancellationToken ct)
    {
        var categoryIds = transaction.Splits.Select(s => s.CategoryId).ToList();
        var envelopeIds = await db.Categories
            .Where(c => categoryIds.Contains(c.Id) && (c.Policy == CategoryPolicy.Envelope || c.Policy == CategoryPolicy.SinkingFund))
            .Select(c => c.Id).ToListAsync(ct);
        foreach (var split in transaction.Splits.Where(s => envelopeIds.Contains(s.CategoryId)))
            await reservations.ConsumeAvailableAsync(new BucketTarget(BucketKind.Category, split.CategoryId), split.AmountCents,
                transaction.PostedOn, $"Gasto: {transaction.Description}", transaction.Id, ct);
    }

    public async Task OnPurchaseConfirmedAsync(CardPurchase purchase, Statement firstStatement, CancellationToken ct)
    {
        var category = await db.Categories.FirstAsync(c => c.Id == purchase.CategoryId, ct);
        if (!category.MoveToBillCoverage) return;
        foreach (var installment in purchase.Installments.OrderBy(i => i.Number))
        {
            var moved = await reservations.MoveAvailableAsync(
                new BucketTarget(BucketKind.Category, category.Id),
                new BucketTarget(BucketKind.Statement, installment.StatementId),
                installment.AmountCents, purchase.PurchasedOn, $"Cobertura: {purchase.Description}", purchase.Id, ct);
            if (moved < installment.AmountCents) break;
        }
    }

    public async Task OnStatementPaidAsync(Statement statement, long amountCents, DateOnly paidOn, CancellationToken ct) =>
        await reservations.ConsumeAvailableAsync(new BucketTarget(BucketKind.Statement, statement.Id), amountCents,
            paidOn, "Pagamento de fatura", statement.Id, ct);
}
