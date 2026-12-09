using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Cards;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Application.Schedules;
using FinWell.Application.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Imports;

public enum MatchTargetType { Transaction, Occurrence, Installment }

public enum ReviewAction { Link, Create, Ignore }

public sealed record MatchSuggestionDto(MatchTargetType Type, Guid TargetId, string Description, DateOnly Date, long AmountCents, decimal Score);

/// <summary>Imported descriptions are data only; they are never interpreted as instructions.</summary>
public sealed record ExternalRecordDto(
    Guid Id, string Source, Guid AccountId, string AccountName, DateOnly PostedOn, long AmountCents, string Description,
    ExternalRecordStatus Status, int? InstallmentNumber, int? InstallmentCount, IReadOnlyList<MatchSuggestionDto> Suggestions);

public sealed record ReconciliationDto(IReadOnlyList<ExternalRecordDto> Items, int PendingCount);

/// <summary>
/// Create on a cash outflow with StatementId records a bill payment (no new expense). Create with TransferAccountId records
/// a transfer between own accounts (Pix between own accounts, investments such as RDB): an outflow goes to that account, an
/// inflow comes from it, with no income or expense. Create on a card record uses the bill month of the imported file; an
/// installment k/m creates the remaining installments k..m as one purchase.
/// </summary>
public sealed record ReviewItem(
    Guid RecordId, ReviewAction Action, MatchTargetType? TargetType = null, Guid? TargetId = null,
    Guid? CategoryId = null, string? Description = null, int? InstallmentCount = null, long? TotalCents = null, Guid? StatementId = null,
    Guid? TransferAccountId = null);

public sealed record ApproveRequest(IReadOnlyList<ReviewItem> Items);

public sealed record ApproveResultDto(int Linked, int Created, int Ignored);

public sealed record BalanceReconciliationRequest(Guid AccountId, DateOnly StatementDate, long StatementBalanceCents);

public sealed record BalanceReconciliationDto(
    Guid AccountId, DateOnly StatementDate, long StatementBalanceCents, long LedgerBalanceCents, long DifferenceCents,
    int PendingImportCount, long PendingImportSumCents, bool Matches);

/// <summary>
/// Human review of imported records: suggestions are heuristics, never proof. Approving links to existing
/// records (no duplication), creates new ones, or ignores the row. Everything is applied atomically.
/// </summary>
public sealed class ReconciliationService(
    IFinWellDb db, LedgerService ledger, TransactionService transactions, CardService cards, StatementService statements,
    OccurrenceService occurrences, AuditService audit)
{
    private const int DateWindowDays = 3;

    /// <summary>Issuers round installments their own way; a later bill may differ from the estimate by a few cents.</summary>
    private const long InstallmentCentsTolerance = 10;

    public async Task<ReconciliationDto> ListAsync(Guid? accountId, CancellationToken ct = default)
    {
        var records = await db.ExternalRecords.AsNoTracking()
            .Where(r => r.Status == ExternalRecordStatus.PendingReview && (accountId == null || r.AccountId == accountId))
            .OrderBy(r => r.PostedOn).Take(500).ToListAsync(ct);
        var accountNames = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var items = new List<ExternalRecordDto>();
        foreach (var r in records)
            items.Add(new ExternalRecordDto(r.Id, r.Source, r.AccountId, accountNames.GetValueOrDefault(r.AccountId, "?"), r.PostedOn, r.AmountCents,
                r.Description, r.Status, r.InstallmentNumber, r.InstallmentCount, await SuggestAsync(r, ct)));
        return new ReconciliationDto(items, items.Count);
    }

    private async Task<IReadOnlyList<MatchSuggestionDto>> SuggestAsync(ExternalRecord r, CancellationToken ct)
    {
        var windowStart = r.PostedOn.AddDays(-DateWindowDays);
        var windowEnd = r.PostedOn.AddDays(DateWindowDays);
        // A transfer is seen from both accounts, so it is only "taken" for records of this same account.
        var linked = db.ExternalRecords.Where(x => x.MatchedTransactionId != null && x.AccountId == r.AccountId).Select(x => x.MatchedTransactionId!.Value);
        var suggestions = new List<MatchSuggestionDto>();

        var txs = await db.Transactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Posted && t.AmountCents == r.AmountCents && t.PostedOn >= windowStart && t.PostedOn <= windowEnd
                        && (t.AccountId == r.AccountId || (t.CounterAccountId == r.AccountId)) && !linked.Contains(t.Id))
            .Take(5).ToListAsync(ct);
        suggestions.AddRange(txs.Select(t => new MatchSuggestionDto(MatchTargetType.Transaction, t.Id, t.Description, t.PostedOn, t.AmountCents,
            Score(r.PostedOn, t.PostedOn, r.Description, t.Description))));

        // Transfers and card payments are seen from the counter account with the opposite sign.
        var counter = await db.Transactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Posted && t.CounterAccountId == r.AccountId && t.AmountCents == -r.AmountCents
                        && t.PostedOn >= windowStart && t.PostedOn <= windowEnd && !linked.Contains(t.Id))
            .Take(5).ToListAsync(ct);
        suggestions.AddRange(counter.Select(t => new MatchSuggestionDto(MatchTargetType.Transaction, t.Id, t.Description, t.PostedOn, -t.AmountCents,
            Score(r.PostedOn, t.PostedOn, r.Description, t.Description))));

        var occ = await (from o in db.Occurrences.AsNoTracking()
                         join s in db.Schedules.AsNoTracking() on o.ScheduleId equals s.Id
                         where o.Status == OccurrenceStatus.Expected && s.AccountId == r.AccountId
                               && o.ExpectedOn >= windowStart.AddDays(-2) && o.ExpectedOn <= windowEnd.AddDays(2)
                               && (s.Kind == ScheduleKind.Income ? o.AmountCents == r.AmountCents : -o.AmountCents == r.AmountCents)
                         select new { o.Id, s.Name, o.ExpectedOn, o.AmountCents, s.Kind }).Take(5).ToListAsync(ct);
        suggestions.AddRange(occ.Select(o => new MatchSuggestionDto(MatchTargetType.Occurrence, o.Id, $"{o.Name} (previsto)", o.ExpectedOn,
            o.Kind == ScheduleKind.Income ? o.AmountCents : -o.AmountCents, Score(r.PostedOn, o.ExpectedOn, r.Description, o.Name) - 0.05m)));

        var billMonth = r.ImportBatchId is { } batchId
            ? await db.ImportBatches.AsNoTracking().Where(b => b.Id == batchId).Select(b => b.StatementMonth).FirstOrDefaultAsync(ct)
            : null;
        if (r.AmountCents < 0)
        {
            var inst = await (from i in db.Installments.AsNoTracking()
                              join p in db.CardPurchases.AsNoTracking() on i.PurchaseId equals p.Id
                              join c in db.CreditCards.AsNoTracking() on p.CardId equals c.Id
                              join st in db.Statements.AsNoTracking() on i.StatementId equals st.Id
                              where c.AccountId == r.AccountId && !i.Cancelled && i.ExternalRecordId == null && i.AmountCents == -r.AmountCents
                                    && p.Status == PurchaseStatus.Confirmed
                                    && ((p.PurchasedOn >= windowStart && p.PurchasedOn <= windowEnd) || (r.PostedOn >= st.PeriodStart && r.PostedOn <= st.ClosingDate)
                                        || (billMonth != null && st.Month == billMonth))
                              orderby i.Number
                              select new { i.Id, p.Description, p.PurchasedOn, i.AmountCents, i.Number, p.InstallmentCount }).Take(5).ToListAsync(ct);
            suggestions.AddRange(inst.Select(i => new MatchSuggestionDto(MatchTargetType.Installment, i.Id,
                $"{i.Description} ({i.Number}/{i.InstallmentCount})", i.PurchasedOn, -i.AmountCents,
                Score(r.PostedOn, i.PurchasedOn, r.Description, i.Description) - 0.02m * (i.Number - 1))));
        }
        return suggestions.OrderByDescending(s => s.Score).ToList();
    }

    private static decimal Score(DateOnly a, DateOnly b, string descA, string descB)
    {
        var days = Math.Abs(a.DayNumber - b.DayNumber);
        var score = 0.9m - 0.1m * Math.Min(days, 5);
        var wordsA = CsvImportService.Normalize(descA).Split(' ').Where(w => w.Length > 2).ToHashSet();
        var wordsB = CsvImportService.Normalize(descB).Split(' ').Where(w => w.Length > 2).ToHashSet();
        if (wordsA.Overlaps(wordsB)) score += 0.1m;
        return Math.Clamp(score, 0, 1);
    }

    public async Task<ApproveResultDto> ApproveAsync(ApproveRequest req, CancellationToken ct = default)
    {
        if (req.Items.Count is 0 or > 500) throw AppException.Invalid("Informe entre 1 e 500 itens.");
        int linked = 0, created = 0, ignored = 0;
        foreach (var item in req.Items)
        {
            var record = await db.ExternalRecords.FirstOrDefaultAsync(r => r.Id == item.RecordId, ct) ?? throw AppException.NotFound("Registro importado");
            if (record.Status != ExternalRecordStatus.PendingReview) throw AppException.Conflict($"Registro '{record.Description}' já foi revisado.");
            switch (item.Action)
            {
                case ReviewAction.Ignore:
                    record.Status = ExternalRecordStatus.Ignored;
                    ignored++;
                    break;
                case ReviewAction.Link:
                    await LinkAsync(record, item, ct);
                    linked++;
                    break;
                case ReviewAction.Create:
                    if (await CreateAsync(record, item, ct)) created++;
                    else linked++;
                    break;
            }
            audit.Record($"reconciliation.{item.Action.ToString().ToLowerInvariant()}", nameof(ExternalRecord), record.Id, new { item.TargetType, item.TargetId });
        }
        await db.SaveChangesAsync(ct);
        return new ApproveResultDto(linked, created, ignored);
    }

    private async Task LinkAsync(ExternalRecord record, ReviewItem item, CancellationToken ct)
    {
        if (item.TargetId is not { } targetId || item.TargetType is not { } type) throw AppException.Invalid("Informe o registro de destino.");
        switch (type)
        {
            case MatchTargetType.Transaction:
                var tx = await db.Transactions.FirstOrDefaultAsync(t => t.Id == targetId, ct) ?? throw AppException.NotFound("Movimentação");
                var sameSide = tx.AccountId == record.AccountId && tx.AmountCents == record.AmountCents;
                var counterSide = tx.CounterAccountId == record.AccountId && tx.AmountCents == -record.AmountCents;
                if (!sameSide && !counterSide) throw AppException.Invalid("Valor ou conta não conferem com o registro importado.");
                if (await db.ExternalRecords.AnyAsync(r => r.MatchedTransactionId == tx.Id && r.AccountId == record.AccountId, ct))
                    throw AppException.Conflict("Esta movimentação já está conciliada com outro registro.");
                record.MatchedTransactionId = tx.Id;
                break;
            case MatchTargetType.Occurrence:
                var occurrence = await occurrences.ConfirmAsync(targetId, new ConfirmOccurrenceRequest(Math.Abs(record.AmountCents), record.PostedOn, record.AccountId), EntrySource.Schedule, ct);
                record.MatchedTransactionId = occurrence.TransactionId;
                break;
            case MatchTargetType.Installment:
                var installment = await db.Installments.FirstOrDefaultAsync(i => i.Id == targetId, ct) ?? throw AppException.NotFound("Parcela");
                if (installment.ExternalRecordId is not null) throw AppException.Conflict("Parcela já conciliada.");
                if (Math.Abs(installment.AmountCents + record.AmountCents) > InstallmentCentsTolerance) throw AppException.Invalid("Valor da parcela não confere.");
                var owner = await db.CardPurchases.FirstAsync(p => p.Id == installment.PurchaseId, ct);
                await AlignInstallmentAsync(installment, owner, -record.AmountCents, record.PostedOn, ct);
                installment.ExternalRecordId = record.Id;
                break;
        }
        record.Status = ExternalRecordStatus.Matched;
    }

    /// <summary>Creates what the record describes; returns false when it was linked to an installment that already exists.</summary>
    private async Task<bool> CreateAsync(ExternalRecord record, ReviewItem item, CancellationToken ct)
    {
        var account = await db.Accounts.FirstAsync(a => a.Id == record.AccountId, ct);
        var description = string.IsNullOrWhiteSpace(item.Description) ? record.Description : item.Description;
        if (account.Kind == AccountKind.CreditCard)
        {
            if (record.AmountCents >= 0) throw AppException.Invalid("Créditos no cartão devem ser vinculados ao pagamento ou estorno correspondente, ou ignorados.");
            if (item.CategoryId is not { } categoryId) throw AppException.Invalid("Escolha a categoria da compra.");
            var card = await db.CreditCards.FirstAsync(c => c.AccountId == account.Id, ct);
            var billMonth = record.ImportBatchId is { } batchId
                ? await db.ImportBatches.Where(b => b.Id == batchId).Select(b => b.StatementMonth).FirstOrDefaultAsync(ct)
                : null;
            var amount = -record.AmountCents;
            // A later installment of a purchase already created from an earlier bill (or earlier in this batch) is linked to
            // that installment: creating it again would count the same debt twice.
            var purchaseName = PurchaseName(description);
            if (record.InstallmentNumber is not null && billMonth is { } month)
            {
                var candidates = await (from i in db.Installments
                                        join p in db.CardPurchases on i.PurchaseId equals p.Id
                                        join st in db.Statements on i.StatementId equals st.Id
                                        where p.CardId == card.Id && st.Month == month && i.ExternalRecordId == null
                                              && i.AmountCents >= amount - InstallmentCentsTolerance && i.AmountCents <= amount + InstallmentCentsTolerance
                                              && !i.Cancelled && p.Status == PurchaseStatus.Confirmed
                                        select new { Installment = i, Purchase = p }).ToListAsync(ct);
                var existing = candidates
                    .Where(c => PurchaseName(c.Purchase.Description) == purchaseName)
                    .OrderBy(c => Math.Abs(c.Installment.AmountCents - amount)).FirstOrDefault();
                if (existing is not null)
                {
                    await AlignInstallmentAsync(existing.Installment, existing.Purchase, amount, record.PostedOn, ct);
                    existing.Installment.ExternalRecordId = record.Id;
                    record.MatchedTransactionId = existing.Purchase.TransactionId;
                    record.Status = ExternalRecordStatus.Matched;
                    return false;
                }
            }
            // Installment k of m: only installments k..m are still owed from this bill on.
            var count = item.InstallmentCount ?? (record.InstallmentCount is { } m && record.InstallmentNumber is { } k && k <= m ? m - k + 1 : 1);
            IReadOnlyList<long>? amounts = item.TotalCents is null && count > 1 && record.InstallmentNumber is { } k0 && record.InstallmentCount is { } m0
                ? await BilledAmountsAsync(record, purchaseName, k0, m0, count, amount, ct)
                : null;
            var total = item.TotalCents ?? amounts?.Sum() ?? amount * count;
            if (count > 1) description = CsvImportService.InstallmentPattern().Replace(description, "").Trim(' ', '-');
            var purchase = await cards.PurchaseAsync(card.Id,
                new PurchaseRequest(record.PostedOn, total, count, description, categoryId,
                    FirstStatementMonth: billMonth is { } bill ? Domain.YearMonth.From(bill).ToString() : null, InstallmentAmounts: amounts),
                EntrySource.Import, ct, trustFirstStatement: billMonth is not null);
            var first = purchase.Installments.First();
            (await db.Installments.FirstAsync(i => i.Id == first.Id, ct)).ExternalRecordId = record.Id;
            record.MatchedTransactionId = purchase.TransactionId;
        }
        else if (item.TransferAccountId is { } otherAccountId)
        {
            if (record.AmountCents == 0) throw AppException.Invalid("Transferência precisa de valor.");
            var outflow = record.AmountCents < 0;
            var transfer = await transactions.TransferAsync(new TransferRequest(
                outflow ? account.Id : otherAccountId, outflow ? otherAccountId : account.Id, Math.Abs(record.AmountCents), record.PostedOn,
                string.IsNullOrWhiteSpace(item.Description) ? null : description), EntrySource.Import, ct);
            record.MatchedTransactionId = transfer.Id;
        }
        else if (item.StatementId is { } statementId)
        {
            if (record.AmountCents >= 0) throw AppException.Invalid("Pagamento de fatura deve ser uma saída da conta.");
            var payment = await statements.PayAsync(statementId, new PayStatementRequest(account.Id, -record.AmountCents, record.PostedOn), EntrySource.Import, ct);
            record.MatchedTransactionId = payment.TransactionId;
        }
        else
        {
            var tx = await transactions.AddAsync(new CreateTransactionRequest(
                record.AmountCents >= 0 ? TransactionKind.Income : TransactionKind.Expense, account.Id, Math.Abs(record.AmountCents),
                record.PostedOn, description, CategoryId: item.CategoryId), EntrySource.Import, ct);
            record.MatchedTransactionId = tx.Id;
        }
        record.Status = ExternalRecordStatus.Created;
        return true;
    }

    private static string PurchaseName(string description) =>
        CsvImportService.Normalize(CsvImportService.InstallmentPattern().Replace(description, "").Trim(' ', '-'));

    /// <summary>
    /// Amounts for installments k..m of a purchase: this bill's amount first, then the amounts of later bills of the same
    /// purchase still waiting in review; installments not imported yet repeat the nearest billed amount.
    /// </summary>
    private async Task<IReadOnlyList<long>> BilledAmountsAsync(ExternalRecord record, string purchaseName, int k, int m, int count, long amount, CancellationToken ct)
    {
        var later = (await db.ExternalRecords.AsNoTracking()
                .Where(r => r.AccountId == record.AccountId && r.Id != record.Id && r.Status == ExternalRecordStatus.PendingReview
                            && r.InstallmentCount == m && r.InstallmentNumber > k && r.InstallmentNumber <= m && r.AmountCents < 0)
                .ToListAsync(ct))
            .Where(r => PurchaseName(r.Description) == purchaseName)
            .GroupBy(r => r.InstallmentNumber!.Value)
            .ToDictionary(g => g.Key, g => -g.First().AmountCents);
        var amounts = new List<long>(count) { amount };
        for (var n = k + 1; n < k + count; n++)
            amounts.Add(later.TryGetValue(n, out var billed) ? billed
                : later.Count > 0 ? later.OrderBy(kv => Math.Abs(kv.Key - n)).First().Value
                : amount);
        return amounts;
    }

    /// <summary>
    /// Makes an installment equal to what the issuer billed. The difference moves to the purchase's last installment not yet
    /// matched to a bill, so the purchase total (and the debt) does not change; on the last one, a cents adjustment on that
    /// bill keeps it equal to the issuer's.
    /// </summary>
    private async Task AlignInstallmentAsync(Installment installment, CardPurchase purchase, long billed, DateOnly on, CancellationToken ct)
    {
        var diff = billed - installment.AmountCents;
        if (diff == 0) return;
        var absorber = await db.Installments
            .Where(i => i.PurchaseId == purchase.Id && i.Id != installment.Id && i.ExternalRecordId == null && !i.Cancelled && i.Number > installment.Number)
            .OrderByDescending(i => i.Number).FirstOrDefaultAsync(ct);
        if (absorber is not null && absorber.AmountCents - diff > 0)
        {
            installment.AmountCents = billed;
            absorber.AmountCents -= diff;
            return;
        }
        await statements.AdjustAsync(installment.StatementId, new AdjustmentRequest(
            diff > 0 ? AdjustmentKind.Other : AdjustmentKind.Credit, Math.Abs(diff), $"Ajuste de centavos: {purchase.Description}", on, purchase.CategoryId), EntrySource.Manual, ct);
    }

    public async Task<BalanceReconciliationDto> ReconcileBalanceAsync(BalanceReconciliationRequest req, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.AccountId, ct) ?? throw AppException.NotFound("Conta");
        var ledgerBalance = await ledger.BalanceAsync(account.LedgerAccountId, req.StatementDate, ct);
        var pending = await db.ExternalRecords.AsNoTracking()
            .Where(r => r.AccountId == account.Id && r.Status == ExternalRecordStatus.PendingReview && r.PostedOn <= req.StatementDate)
            .Select(r => r.AmountCents).ToListAsync(ct);
        var diff = req.StatementBalanceCents - ledgerBalance;
        return new BalanceReconciliationDto(account.Id, req.StatementDate, req.StatementBalanceCents, ledgerBalance, diff, pending.Count, pending.Sum(), diff == 0);
    }
}
