using System.Text.RegularExpressions;
using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Calendar;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Domain;
using FinWell.Domain.Calendar;
using FinWell.Domain.Cards;
using FinWell.Domain.Ledger;
using FinWell.Domain.Money;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Cards;

/// <summary>Brazilian credit cards: purchases recognize the whole debt at once; installments are assigned to statements.</summary>
public sealed partial class CardService(
    IFinWellDb db, LedgerService ledger, AccountService accounts, CalendarService calendar, StatementService statements,
    AuditService audit, IClock clock, IEnumerable<ICardEventsHandler> handlers)
{
    public async Task<CardDto> CreateAsync(CreateCardRequest req, CancellationToken ct = default)
    {
        Validate(req.ClosingDay, req.DueDay, req.LimitCents, req.LastDigits);
        var account = await accounts.AddAsync(new CreateAccountRequest(Guard.Text(req.Name, "Nome", 120), AccountKind.CreditCard, req.Issuer), ct);
        var card = new CreditCard
        {
            AccountId = account.Id,
            Name = account.Name,
            Issuer = Guard.Text(req.Issuer, "Emissor", 120),
            LastDigits = string.IsNullOrWhiteSpace(req.LastDigits) ? null : req.LastDigits,
            LimitCents = req.LimitCents,
            ClosingDay = req.ClosingDay,
            DueDay = req.DueDay,
            DueShift = req.DueShift,
            Color = req.Color,
        };
        db.CreditCards.Add(card);
        audit.Record("card.create", nameof(CreditCard), card.Id, new { card.Name, card.ClosingDay, card.DueDay });
        await db.SaveChangesAsync(ct);
        return await GetAsync(card.Id, ct);
    }

    /// <summary>
    /// Deletes a card created by mistake, with its account and its (empty) statements. A card with any history (purchases,
    /// postings, payments, imports, recurrences, loans or reservations) is never deleted: it can only be closed.
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var card = await RequireAsync(id, ct);
        var account = await db.Accounts.FirstAsync(a => a.Id == card.AccountId, ct);
        var statementIds = await db.Statements.Where(s => s.CardId == card.Id).Select(s => s.Id).ToListAsync(ct);
        var inUse =
            await db.CardPurchases.AnyAsync(p => p.CardId == card.Id, ct)
            || await db.Transactions.AnyAsync(t => t.AccountId == account.Id || t.CounterAccountId == account.Id, ct)
            || await db.Postings.AnyAsync(p => p.LedgerAccountId == account.LedgerAccountId, ct)
            || await db.ExternalRecords.AnyAsync(r => r.AccountId == account.Id, ct)
            || await db.Schedules.AnyAsync(s => s.AccountId == account.Id, ct)
            || await db.Loans.AnyAsync(l => l.AccountId == account.Id, ct)
            || await db.StatementPayments.AnyAsync(p => statementIds.Contains(p.StatementId), ct)
            || await db.StatementAdjustments.AnyAsync(a => statementIds.Contains(a.StatementId), ct)
            || await db.ReservationBuckets.AnyAsync(b => b.Kind == BucketKind.Statement && statementIds.Contains(b.TargetId), ct);
        if (inUse)
            throw AppException.Conflict("Este cartão já tem histórico (compras, faturas, importações ou recorrências) e não pode ser excluído. Encerre o cartão para tirá-lo de uso.");

        db.Statements.RemoveRange(await db.Statements.Where(s => s.CardId == card.Id).ToListAsync(ct));
        db.ImportBatches.RemoveRange(await db.ImportBatches.Where(b => b.AccountId == account.Id).ToListAsync(ct));
        db.CreditCards.Remove(card);
        db.Accounts.Remove(account);
        db.LedgerAccounts.Remove(await db.LedgerAccounts.FirstAsync(l => l.Id == account.LedgerAccountId, ct));
        audit.Record("card.delete", nameof(CreditCard), card.Id, new { card.Name, card.Issuer });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CardDto> UpdateAsync(Guid id, UpdateCardRequest req, CancellationToken ct = default)
    {
        Validate(req.ClosingDay, req.DueDay, req.LimitCents, req.LastDigits);
        var card = await RequireAsync(id, ct);
        card.Name = Guard.Text(req.Name, "Nome", 120);
        card.Issuer = Guard.Text(req.Issuer, "Emissor", 120);
        card.LimitCents = req.LimitCents;
        card.ClosingDay = req.ClosingDay;
        card.DueDay = req.DueDay;
        card.DueShift = req.DueShift;
        card.LastDigits = string.IsNullOrWhiteSpace(req.LastDigits) ? null : req.LastDigits;
        card.Status = req.Status;
        card.Color = req.Color;
        audit.Record("card.update", nameof(CreditCard), id, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<CardDto> SetIssuerLimitAsync(Guid id, IssuerLimitRequest req, CancellationToken ct = default)
    {
        var card = await RequireAsync(id, ct);
        card.IssuerAvailableLimitCents = MoneyCents.Ensure(req.AvailableCents);
        card.IssuerAvailableLimitOn = req.On;
        audit.Record("card.issuer_limit", nameof(CreditCard), id, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<CardDto>> ListAsync(CancellationToken ct = default)
    {
        var ids = await db.CreditCards.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Id).ToListAsync(ct);
        var result = new List<CardDto>();
        foreach (var id in ids) result.Add(await GetAsync(id, ct));
        return result;
    }

    public async Task<CardDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var card = await db.CreditCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Cartão");
        var debt = await DebtAsync(card, ct);
        var summaries = (await statements.SummariesAsync(card.Id, ct)).ToList();
        var today = clock.Today;
        var current = summaries.FirstOrDefault(s => s.ClosingDate > today);
        var next = current is null ? null : summaries.FirstOrDefault(s => s.ClosingDate > current.ClosingDate);
        var estimated = card.LimitCents - debt;
        return new CardDto(
            card.Id, card.AccountId, card.Name, card.Issuer, card.LastDigits, card.ClosingDay, card.DueDay, card.DueShift,
            card.Status, card.Color, card.LimitCents, debt, estimated,
            card.IssuerAvailableLimitCents, card.IssuerAvailableLimitOn,
            card.IssuerAvailableLimitCents is { } issuer ? issuer - estimated : null,
            current, next, summaries.Where(s => s.Overdue).Sum(s => s.OpenCents));
    }

    /// <summary>Recognized card debt (positive = owed), including all future installments.</summary>
    public async Task<long> DebtAsync(CreditCard card, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == card.AccountId, ct);
        return -await ledger.BalanceAsync(account.LedgerAccountId, DateOnly.MaxValue, ct);
    }

    public async Task<CardCycleRules> RulesAsync(CreditCard card, CancellationToken ct)
    {
        var today = clock.Today;
        var holidays = await calendar.HolidaysAsync(CalendarKind.Banking, today.AddYears(-3), today.AddYears(4), ct);
        return new CardCycleRules(card.ClosingDay, card.DueDay, card.DueShift, holidays);
    }

    public async Task<PurchasePreviewDto> PreviewAsync(Guid cardId, PurchaseRequest req, CancellationToken ct = default)
    {
        var card = await RequireAsync(cardId, ct);
        var (rules, first, suggested) = await PlanAsync(card, req, ct);
        var parts = InstallmentSplitter.Split(req.TotalCents, req.InstallmentCount);
        var installments = parts.Select((amount, i) =>
        {
            var cycle = rules.For(first.AddMonths(i));
            return new PreviewInstallmentDto(i + 1, amount, cycle.Month.ToString(), cycle.ClosingDate, cycle.DueDate);
        }).ToList();
        var debt = await DebtAsync(card, ct);
        var after = debt + req.TotalCents;
        return new PurchasePreviewDto(
            installments, first.ToString(), suggested.ToString(), req.PurchasedOn == rules.ClosingDateFor(suggested.AddMonths(-1)),
            debt, after, card.LimitCents - debt, card.LimitCents - after, 0, after > card.LimitCents);
    }

    /// <param name="trustFirstStatement">Imports know the bill a line came from, so the first statement is not range-checked.</param>
    public async Task<PurchaseDto> PurchaseAsync(Guid cardId, PurchaseRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default, bool trustFirstStatement = false)
    {
        var card = await RequireAsync(cardId, ct);
        if (card.Status != CardStatus.Active) throw AppException.Invalid("Cartão não está ativo.");
        var (_, first, suggested) = await PlanAsync(card, req, ct, trustFirstStatement);
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == req.CategoryId, ct) ?? throw AppException.NotFound("Categoria");
        if (category.Kind != CategoryKind.Expense) throw AppException.Invalid("Use uma categoria de despesa.");

        var purchase = new CardPurchase
        {
            CardId = card.Id,
            Status = PurchaseStatus.Planned,
            PurchasedOn = req.PurchasedOn,
            TotalCents = req.TotalCents,
            InstallmentCount = req.InstallmentCount,
            Description = Guard.Text(req.Description, "Descrição"),
            Merchant = req.Merchant?.Trim(),
            CategoryId = category.Id,
            FirstStatementMonth = first.FirstDay,
            FirstStatementOverridden = first != suggested,
            BudgetCompetence = req.BudgetCompetence,
            Source = source,
            Notes = req.Notes,
        };
        db.CardPurchases.Add(purchase);
        if (req.InstallmentAmounts is { } amounts && (amounts.Count != req.InstallmentCount || amounts.Sum() != req.TotalCents || amounts.Any(a => a <= 0)))
            throw AppException.Invalid("Os valores das parcelas devem ser positivos e somar o total da compra.");
        if (!req.Planned) await ConfirmInternalAsync(purchase, card, category, ct, req.InstallmentAmounts);
        audit.Record(req.Planned ? "card.purchase.plan" : "card.purchase.confirm", nameof(CardPurchase), purchase.Id,
            new { purchase.TotalCents, purchase.InstallmentCount, first = first.ToString() });
        await db.SaveChangesAsync(ct);
        return await GetPurchaseAsync(purchase.Id, ct);
    }

    /// <summary>Turns a planned purchase into a contracted one, without duplicating it.</summary>
    public async Task<PurchaseDto> ConfirmPlannedAsync(Guid purchaseId, DateOnly? purchasedOn = null, CancellationToken ct = default)
    {
        var purchase = await db.CardPurchases.FirstOrDefaultAsync(p => p.Id == purchaseId, ct) ?? throw AppException.NotFound("Compra");
        if (purchase.Status != PurchaseStatus.Planned) throw AppException.Conflict("Somente compras planejadas podem ser confirmadas.");
        var card = await RequireAsync(purchase.CardId, ct);
        if (purchasedOn is { } date && date != purchase.PurchasedOn)
        {
            purchase.PurchasedOn = date;
            if (!purchase.FirstStatementOverridden)
                purchase.FirstStatementMonth = (await RulesAsync(card, ct)).StatementMonthFor(date).FirstDay;
        }
        var category = await db.Categories.FirstAsync(c => c.Id == purchase.CategoryId, ct);
        await ConfirmInternalAsync(purchase, card, category, ct);
        audit.Record("card.purchase.confirm_planned", nameof(CardPurchase), purchase.Id);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("A compra foi alterada por outra operação.");
        }
        return await GetPurchaseAsync(purchase.Id, ct);
    }

    /// <summary>
    /// Cancels/refunds a purchase. Installments in open cycles are removed; installments already billed
    /// in closed statements stay there and are offset by an explicit credit on the next open statement.
    /// </summary>
    public async Task<PurchaseDto> CancelAsync(Guid purchaseId, CancelPurchaseRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var purchase = await db.CardPurchases.Include(p => p.Installments).FirstOrDefaultAsync(p => p.Id == purchaseId, ct)
            ?? throw AppException.NotFound("Compra");
        var reason = Guard.Text(req.Reason, "Motivo");
        var date = req.Date ?? clock.Today;
        if (purchase.Status == PurchaseStatus.Cancelled) throw AppException.Conflict("Compra já cancelada.");
        if (purchase.Status == PurchaseStatus.Planned)
        {
            purchase.Status = PurchaseStatus.Cancelled;
            audit.Record("card.purchase.discard_plan", nameof(CardPurchase), purchase.Id, new { reason });
            await db.SaveChangesAsync(ct);
            return await GetPurchaseAsync(purchase.Id, ct);
        }

        var card = await RequireAsync(purchase.CardId, ct);
        var original = await db.Transactions.FirstAsync(t => t.Id == purchase.TransactionId, ct);
        var entry = await ledger.ReverseAsync(original.JournalEntryId, date, $"Cancelamento: {purchase.Description}", source, ct);
        var reversal = new Transaction
        {
            Kind = TransactionKind.CardPurchase,
            Status = TransactionStatus.Posted,
            OccurredOn = date,
            PostedOn = date,
            CompetenceMonth = original.CompetenceMonth,
            Description = $"Cancelamento: {purchase.Description}",
            AccountId = original.AccountId,
            AmountCents = -original.AmountCents,
            JournalEntryId = entry.Id,
            Source = source,
            Notes = reason,
            ReversalOfTransactionId = original.Id,
            Splits = [new TransactionSplit { CategoryId = purchase.CategoryId, AmountCents = -purchase.TotalCents }],
        };
        original.Status = TransactionStatus.Reversed;
        original.ReversedByTransactionId = reversal.Id;
        db.Transactions.Add(reversal);

        var statementIds = purchase.Installments.Select(i => i.StatementId).ToList();
        var related = await db.Statements.Where(s => statementIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        long billed = 0;
        foreach (var installment in purchase.Installments.Where(i => !i.Cancelled))
        {
            if (related[installment.StatementId].ClosingDate > date) installment.Cancelled = true;
            else billed += installment.AmountCents;
        }
        if (billed > 0)
        {
            var rules = await RulesAsync(card, ct);
            var target = await statements.GetOrCreateAsync(card, rules, rules.StatementMonthFor(date), ct);
            db.StatementAdjustments.Add(new StatementAdjustment
            {
                StatementId = target.Id,
                Kind = AdjustmentKind.Refund,
                AmountCents = -billed,
                Description = $"Estorno de parcelas já faturadas: {purchase.Description}",
                On = date,
            });
        }
        purchase.Status = PurchaseStatus.Cancelled;
        audit.Record("card.purchase.cancel", nameof(CardPurchase), purchase.Id, new { reason, billed });
        await db.SaveChangesAsync(ct);
        return await GetPurchaseAsync(purchase.Id, ct);
    }

    public async Task<PurchaseDto> GetPurchaseAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.CardPurchases.AsNoTracking().Include(x => x.Installments).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("Compra");
        var stIds = p.Installments.Select(i => i.StatementId).ToList();
        var months = await db.Statements.AsNoTracking().Where(s => stIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Month, ct);
        return new PurchaseDto(
            p.Id, p.CardId, p.Status, p.PurchasedOn, p.TotalCents, p.InstallmentCount, p.Description, p.Merchant, p.CategoryId,
            YearMonth.From(p.FirstStatementMonth).ToString(), p.BudgetCompetence,
            p.Installments.OrderBy(i => i.Number)
                .Select(i => new InstallmentDto(i.Id, i.Number, i.AmountCents, i.StatementId, YearMonth.From(months[i.StatementId]).ToString(), i.Cancelled))
                .ToList(),
            p.TransactionId);
    }

    public async Task<IReadOnlyList<PurchaseDto>> ListPurchasesAsync(Guid cardId, PurchaseStatus? status, CancellationToken ct = default)
    {
        var ids = await db.CardPurchases.AsNoTracking().Where(p => p.CardId == cardId && (status == null || p.Status == status))
            .OrderByDescending(p => p.PurchasedOn).Select(p => p.Id).Take(500).ToListAsync(ct);
        var result = new List<PurchaseDto>();
        foreach (var id in ids) result.Add(await GetPurchaseAsync(id, ct));
        return result;
    }

    public async Task<CreditCard> RequireAsync(Guid id, CancellationToken ct) =>
        await db.CreditCards.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Cartão");

    /// <param name="amounts">Installment amounts as billed by the issuer (imports); otherwise the total is split evenly.</param>
    private async Task ConfirmInternalAsync(CardPurchase purchase, CreditCard card, Category category, CancellationToken ct, IReadOnlyList<long>? amounts = null)
    {
        var rules = await RulesAsync(card, ct);
        var cardAccount = await accounts.RequireAsync(card.AccountId, ct);
        var parts = amounts ?? InstallmentSplitter.Split(purchase.TotalCents, purchase.InstallmentCount);
        var first = YearMonth.From(purchase.FirstStatementMonth);
        Statement? firstStatement = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var statement = await statements.GetOrCreateAsync(card, rules, first.AddMonths(i), ct);
            firstStatement ??= statement;
            var installment = new Installment { PurchaseId = purchase.Id, Number = i + 1, AmountCents = parts[i], StatementId = statement.Id };
            db.Installments.Add(installment); // fixup also adds it to purchase.Installments
        }

        var description = purchase.InstallmentCount > 1 ? $"{purchase.Description} ({purchase.InstallmentCount}x)" : purchase.Description;
        var entry = ledger.Post(purchase.PurchasedOn, description, purchase.Source,
            [new JournalLine(category.LedgerAccountId, purchase.TotalCents), new JournalLine(cardAccount.LedgerAccountId, -purchase.TotalCents)]);
        var tx = new Transaction
        {
            Kind = TransactionKind.CardPurchase,
            Status = TransactionStatus.Posted,
            OccurredOn = purchase.PurchasedOn,
            PostedOn = purchase.PurchasedOn,
            CompetenceMonth = Guard.FirstOfMonth(purchase.PurchasedOn),
            Description = description,
            Payee = purchase.Merchant,
            AccountId = cardAccount.Id,
            AmountCents = -purchase.TotalCents,
            JournalEntryId = entry.Id,
            Source = purchase.Source,
            Splits = [new TransactionSplit { CategoryId = category.Id, AmountCents = purchase.TotalCents }],
        };
        db.Transactions.Add(tx);
        purchase.TransactionId = tx.Id;
        purchase.Status = PurchaseStatus.Confirmed;
        foreach (var h in handlers) await h.OnPurchaseConfirmedAsync(purchase, firstStatement!, ct);
    }

    private async Task<(CardCycleRules Rules, YearMonth First, YearMonth Suggested)> PlanAsync(CreditCard card, PurchaseRequest req, CancellationToken ct, bool trustFirstStatement = false)
    {
        Guard.Positive(req.TotalCents, "Valor");
        if (req.InstallmentCount is < 1 or > 72) throw AppException.Invalid("Parcelas devem estar entre 1 e 72.");
        var rules = await RulesAsync(card, ct);
        var suggested = rules.StatementMonthFor(req.PurchasedOn);
        var first = suggested;
        if (req.FirstStatementMonth is not null)
        {
            if (!YearMonth.TryParse(req.FirstStatementMonth, out first)) throw AppException.Invalid("Fatura inicial inválida (use yyyy-MM).");
            if (!trustFirstStatement && (first < suggested.AddMonths(-1) || first > suggested.AddMonths(2)))
                throw AppException.Invalid($"Fatura inicial deve ficar entre {suggested.AddMonths(-1)} e {suggested.AddMonths(2)}.");
        }
        return (rules, first, suggested);
    }

    private static void Validate(int closingDay, int dueDay, long limit, string? lastDigits)
    {
        if (closingDay is < 1 or > 31 || dueDay is < 1 or > 31) throw AppException.Invalid("Dias de fechamento e vencimento devem estar entre 1 e 31.");
        if (limit < 0) throw AppException.Invalid("Limite não pode ser negativo.");
        MoneyCents.Ensure(limit);
        if (!string.IsNullOrWhiteSpace(lastDigits) && !LastDigitsPattern().IsMatch(lastDigits))
            throw AppException.Invalid("Informe apenas os 4 últimos dígitos do cartão.");
    }

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex LastDigitsPattern();
}
