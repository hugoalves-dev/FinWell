using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Domain;
using FinWell.Domain.Cards;
using FinWell.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Cards;

public sealed record StatementTotals(long TotalCents, long PaidCents)
{
    public long OpenCents => TotalCents - PaidCents;
}

/// <summary>Statements (faturas): totals are always derived from installments, adjustments and payments.</summary>
public sealed class StatementService(
    IFinWellDb db, LedgerService ledger, AccountService accounts, AuditService audit, IClock clock,
    IEnumerable<ICardEventsHandler> handlers)
{
    public async Task<Statement> GetOrCreateAsync(CreditCard card, CardCycleRules rules, YearMonth month, CancellationToken ct)
    {
        var key = month.FirstDay;
        var statement = db.Statements.Local.FirstOrDefault(s => s.CardId == card.Id && s.Month == key)
            ?? await db.Statements.FirstOrDefaultAsync(s => s.CardId == card.Id && s.Month == key, ct);
        if (statement is not null) return statement;
        var cycle = rules.For(month);
        statement = new Statement
        {
            CardId = card.Id,
            Month = key,
            PeriodStart = cycle.PeriodStart,
            ClosingDate = cycle.ClosingDate,
            DueDate = cycle.DueDate,
        };
        db.Statements.Add(statement);
        return statement;
    }

    public async Task<Dictionary<Guid, StatementTotals>> TotalsAsync(IReadOnlyCollection<Guid> statementIds, CancellationToken ct)
    {
        var installments = await db.Installments.Where(i => statementIds.Contains(i.StatementId) && !i.Cancelled)
            .GroupBy(i => i.StatementId).Select(g => new { g.Key, Sum = g.Sum(i => i.AmountCents) }).ToListAsync(ct);
        var adjustments = await db.StatementAdjustments.Where(a => statementIds.Contains(a.StatementId))
            .GroupBy(a => a.StatementId).Select(g => new { g.Key, Sum = g.Sum(a => a.AmountCents) }).ToListAsync(ct);
        var payments = await db.StatementPayments.Where(p => statementIds.Contains(p.StatementId) && !p.Reversed)
            .GroupBy(p => p.StatementId).Select(g => new { g.Key, Sum = g.Sum(p => p.AmountCents) }).ToListAsync(ct);

        var totals = statementIds.Distinct().ToDictionary(id => id, _ => (Total: 0L, Paid: 0L));
        foreach (var r in installments) totals[r.Key] = (totals[r.Key].Total + r.Sum, totals[r.Key].Paid);
        foreach (var r in adjustments) totals[r.Key] = (totals[r.Key].Total + r.Sum, totals[r.Key].Paid);
        foreach (var r in payments) totals[r.Key] = (totals[r.Key].Total, totals[r.Key].Paid + r.Sum);
        return totals.ToDictionary(kv => kv.Key, kv => new StatementTotals(kv.Value.Total, kv.Value.Paid));
    }

    public async Task<IReadOnlyList<StatementSummaryDto>> SummariesAsync(Guid? cardId, CancellationToken ct = default)
    {
        var statements = await db.Statements.AsNoTracking()
            .Where(s => cardId == null || s.CardId == cardId)
            .OrderBy(s => s.Month).ToListAsync(ct);
        var totals = await TotalsAsync(statements.Select(s => s.Id).ToList(), ct);
        return statements.Select(s => Summary(s, totals[s.Id])).ToList();
    }

    public StatementSummaryDto Summary(Statement s, StatementTotals t)
    {
        var today = clock.Today;
        return new StatementSummaryDto(
            s.Id, s.CardId, YearMonth.From(s.Month).ToString(), s.PeriodStart, s.ClosingDate, s.DueDate,
            t.TotalCents, t.PaidCents, t.OpenCents,
            today >= s.ClosingDate ? StatementCycleState.Closed : StatementCycleState.Open,
            Settlement(t), today > s.DueDate && t.OpenCents > 0);
    }

    public static StatementSettlement Settlement(StatementTotals t) => t switch
    {
        { OpenCents: < 0 } => StatementSettlement.Credit,
        { TotalCents: <= 0, PaidCents: 0 } => StatementSettlement.NothingDue,
        { OpenCents: 0 } => StatementSettlement.Paid,
        { PaidCents: > 0 } => StatementSettlement.PartiallyPaid,
        _ => StatementSettlement.Unpaid,
    };

    public async Task<StatementDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.Statements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Fatura");
        var card = await db.CreditCards.AsNoTracking().FirstAsync(c => c.Id == s.CardId, ct);
        var totals = (await TotalsAsync([id], ct))[id];
        var summary = Summary(s, totals);

        var items = await (from i in db.Installments.AsNoTracking()
                           join p in db.CardPurchases.AsNoTracking() on i.PurchaseId equals p.Id
                           where i.StatementId == id && !i.Cancelled
                           orderby p.PurchasedOn, p.Description
                           select new StatementItemDto(i.Id, p.Id, p.Description, p.Merchant, p.PurchasedOn, i.Number, p.InstallmentCount, i.AmountCents))
            .ToListAsync(ct);
        var payments = await db.StatementPayments.AsNoTracking().Where(p => p.StatementId == id).OrderBy(p => p.PaidOn)
            .Select(p => new StatementPaymentDto(p.Id, p.TransactionId, p.AmountCents, p.PaidOn, p.Reversed)).ToListAsync(ct);
        var adjustments = await db.StatementAdjustments.AsNoTracking().Where(a => a.StatementId == id).OrderBy(a => a.On)
            .Select(a => new StatementAdjustmentDto(a.Id, a.Kind, a.AmountCents, a.Description, a.On)).ToListAsync(ct);
        var coverage = (await ReservationQueries.BalancesByTargetAsync(db, BucketKind.Statement, [id], ct)).GetValueOrDefault(id);

        return new StatementDto(
            s.Id, s.CardId, card.Name, summary.Month, s.PeriodStart, s.ClosingDate, s.DueDate,
            totals.TotalCents, totals.PaidCents, totals.OpenCents, summary.CycleState, summary.Settlement, summary.Overdue,
            coverage, Math.Max(0, totals.OpenCents - coverage), items, payments, adjustments);
    }

    /// <summary>Paying a statement moves cash to the card liability: no new expense is recorded.</summary>
    public async Task<StatementPaymentDto> PayAsync(Guid statementId, PayStatementRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var amount = Guard.Positive(req.AmountCents, "Valor do pagamento");
        var statement = await db.Statements.FirstOrDefaultAsync(s => s.Id == statementId, ct) ?? throw AppException.NotFound("Fatura");
        var card = await db.CreditCards.FirstAsync(c => c.Id == statement.CardId, ct);
        var cardAccount = await accounts.RequireAsync(card.AccountId, ct);
        var from = await accounts.RequireAsync(req.FromAccountId, ct);
        if (!from.IsCash) throw AppException.Invalid("O pagamento deve sair de uma conta de caixa.");

        var description = $"Pagamento fatura {card.Name} {YearMonth.From(statement.Month)}";
        var entry = ledger.Post(req.PaidOn, description, source,
            [new JournalLine(cardAccount.LedgerAccountId, amount), new JournalLine(from.LedgerAccountId, -amount)]);
        var tx = new Transaction
        {
            Kind = TransactionKind.StatementPayment,
            Status = TransactionStatus.Posted,
            OccurredOn = req.PaidOn,
            PostedOn = req.PaidOn,
            CompetenceMonth = statement.Month,
            Description = description,
            AccountId = from.Id,
            CounterAccountId = cardAccount.Id,
            AmountCents = -amount,
            JournalEntryId = entry.Id,
            Source = source,
        };
        var payment = new StatementPayment { StatementId = statement.Id, TransactionId = tx.Id, AmountCents = amount, PaidOn = req.PaidOn };
        db.Transactions.Add(tx);
        db.StatementPayments.Add(payment);
        foreach (var h in handlers) await h.OnStatementPaidAsync(statement, amount, req.PaidOn, ct);
        audit.Record("statement.pay", nameof(Statement), statement.Id, new { amount, from = from.Id });
        await db.SaveChangesAsync(ct);
        return new StatementPaymentDto(payment.Id, tx.Id, amount, req.PaidOn, false);
    }

    /// <summary>Explicit fee/interest/credit on a statement; never presumes rates.</summary>
    public async Task<StatementAdjustmentDto> AdjustAsync(Guid statementId, AdjustmentRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var magnitude = Guard.Positive(req.AmountCents, "Valor");
        var description = Guard.Text(req.Description, "Descrição");
        var statement = await db.Statements.FirstOrDefaultAsync(s => s.Id == statementId, ct) ?? throw AppException.NotFound("Fatura");
        var card = await db.CreditCards.FirstAsync(c => c.Id == statement.CardId, ct);
        var cardAccount = await accounts.RequireAsync(card.AccountId, ct);
        var increasesBill = req.Kind is not (AdjustmentKind.Credit or AdjustmentKind.Refund);
        var signed = increasesBill ? magnitude : -magnitude;

        Guid counterLedger;
        if (req.CategoryId is { } categoryId)
            counterLedger = (await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId, ct) ?? throw AppException.NotFound("Categoria")).LedgerAccountId;
        else
            counterLedger = (await ledger.SystemAccountAsync(req.Kind switch
            {
                AdjustmentKind.Interest or AdjustmentKind.RevolvingCredit => SystemAccounts.Interest,
                AdjustmentKind.Credit or AdjustmentKind.Refund => SystemAccounts.UncategorizedExpense,
                _ => SystemAccounts.Fees,
            }, ct)).Id;

        var entry = ledger.Post(req.On, $"{description} ({card.Name})", source,
            [new JournalLine(counterLedger, signed), new JournalLine(cardAccount.LedgerAccountId, -signed)]);
        var tx = new Transaction
        {
            Kind = TransactionKind.Adjustment,
            Status = TransactionStatus.Posted,
            OccurredOn = req.On,
            PostedOn = req.On,
            CompetenceMonth = statement.Month,
            Description = description,
            AccountId = cardAccount.Id,
            AmountCents = -signed,
            JournalEntryId = entry.Id,
            Source = source,
        };
        var adjustment = new StatementAdjustment { StatementId = statement.Id, Kind = req.Kind, AmountCents = signed, Description = description, On = req.On, TransactionId = tx.Id };
        db.Transactions.Add(tx);
        db.StatementAdjustments.Add(adjustment);
        audit.Record("statement.adjust", nameof(Statement), statement.Id, new { req.Kind, signed });
        await db.SaveChangesAsync(ct);
        return new StatementAdjustmentDto(adjustment.Id, adjustment.Kind, signed, description, req.On);
    }
}
