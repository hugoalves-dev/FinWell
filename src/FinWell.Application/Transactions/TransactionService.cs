using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Domain.Ledger;
using FinWell.Domain.Money;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Transactions;

public sealed record SplitRequest(Guid CategoryId, long AmountCents, string? Memo = null);

public sealed record CreateTransactionRequest(
    TransactionKind Kind,
    Guid AccountId,
    long AmountCents,
    DateOnly OccurredOn,
    string Description,
    DateOnly? PostedOn = null,
    Guid? CategoryId = null,
    IReadOnlyList<SplitRequest>? Splits = null,
    string? Payee = null,
    string? CompetenceMonth = null,
    string? Notes = null,
    IReadOnlyList<string>? Tags = null);

public sealed record TransferRequest(Guid FromAccountId, Guid ToAccountId, long AmountCents, DateOnly Date, string? Description = null);

public sealed record AdjustRequest(Guid AccountId, long TargetBalanceCents, DateOnly Date, string Reason);

public sealed record ReverseRequest(string Reason, DateOnly? Date = null);

public sealed record TransactionQuery(
    Guid? AccountId = null, Guid? CategoryId = null, DateOnly? From = null, DateOnly? To = null,
    string? Search = null, TransactionKind? Kind = null, TransactionStatus? Status = null,
    int Page = 1, int PageSize = 50);

public sealed record SplitDto(Guid CategoryId, string CategoryName, long AmountCents, string? Memo);

public sealed record TransactionDto(
    Guid Id, TransactionKind Kind, TransactionStatus Status, DateOnly OccurredOn, DateOnly PostedOn, string CompetenceMonth,
    string Description, string? Payee, Guid AccountId, string AccountName, Guid? CounterAccountId, string? CounterAccountName,
    long AmountCents, string Currency, EntrySource Source, string? Notes, IReadOnlyList<string> Tags, IReadOnlyList<SplitDto> Splits,
    Guid? ReversalOfTransactionId, Guid? ReversedByTransactionId);

/// <summary>Hook invoked after a cash expense is recorded (envelope consumption lives in the budget module).</summary>
public interface IExpenseRecordedHandler
{
    Task OnExpenseAsync(Transaction transaction, CancellationToken ct);
}

public sealed class TransactionService(
    IFinWellDb db, LedgerService ledger, AccountService accounts, AuditService audit, IClock clock,
    IEnumerable<IExpenseRecordedHandler> expenseHandlers)
{
    public async Task<TransactionDto> CreateAsync(CreateTransactionRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var tx = await AddAsync(req, source, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(tx.Id, ct);
    }

    /// <summary>Validates and adds an income/expense to the unit of work without saving.</summary>
    public async Task<Transaction> AddAsync(CreateTransactionRequest req, EntrySource source, CancellationToken ct = default)
    {
        if (req.Kind is not (TransactionKind.Income or TransactionKind.Expense))
            throw AppException.Invalid("Use transferência, ajuste ou cartão para este tipo de movimentação.");
        var amount = Guard.Positive(req.AmountCents, "Valor");
        var account = await accounts.RequireAsync(req.AccountId, ct);
        if (!account.IsCash)
            throw AppException.Invalid("Compras no cartão são registradas pela tela de cartões.");
        if (account.Archived) throw AppException.Invalid("Conta arquivada não aceita novos lançamentos.");

        var expected = req.Kind == TransactionKind.Expense ? CategoryKind.Expense : CategoryKind.Income;
        var splits = req.Splits is { Count: > 0 }
            ? req.Splits
            : req.CategoryId is { } single ? [new SplitRequest(single, amount)] : [];
        if (splits.Count > 0 && splits.Sum(s => Guard.Positive(s.AmountCents, "Valor da divisão")) != amount)
            throw AppException.Invalid("A soma das divisões deve ser igual ao valor da movimentação.");

        var categoryIds = splits.Select(s => s.CategoryId).Distinct().ToList();
        var categories = await db.Categories.Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        if (categories.Count != categoryIds.Count) throw AppException.NotFound("Categoria");
        if (categories.Values.Any(c => c.Kind != expected))
            throw AppException.Invalid("Categoria incompatível com o tipo da movimentação.");

        var sign = req.Kind == TransactionKind.Expense ? 1 : -1;
        var lines = new List<JournalLine> { new(account.LedgerAccountId, -sign * amount) };
        if (splits.Count == 0)
        {
            var fallback = await ledger.SystemAccountAsync(
                req.Kind == TransactionKind.Expense ? SystemAccounts.UncategorizedExpense : SystemAccounts.UncategorizedIncome, ct);
            lines.Add(new JournalLine(fallback.Id, sign * amount));
        }
        else
        {
            lines.AddRange(splits.Select(s => new JournalLine(categories[s.CategoryId].LedgerAccountId, sign * s.AmountCents)));
        }

        var posted = req.PostedOn ?? req.OccurredOn;
        var description = Guard.Text(req.Description, "Descrição");
        var entry = ledger.Post(posted, description, source, lines);
        var tx = new Transaction
        {
            Kind = req.Kind,
            Status = TransactionStatus.Posted,
            OccurredOn = req.OccurredOn,
            PostedOn = posted,
            CompetenceMonth = CompetenceOf(req.CompetenceMonth, req.OccurredOn),
            Description = description,
            Payee = req.Payee?.Trim(),
            AccountId = account.Id,
            AmountCents = -sign * amount,
            JournalEntryId = entry.Id,
            Source = source,
            Notes = req.Notes,
            Tags = req.Tags?.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToList() ?? [],
            Splits = splits.Select(s => new TransactionSplit { CategoryId = s.CategoryId, AmountCents = s.AmountCents, Memo = s.Memo }).ToList(),
        };
        db.Transactions.Add(tx);
        audit.Record("transaction.create", nameof(Transaction), tx.Id, new { tx.Kind, tx.AmountCents, source });
        if (tx.Kind == TransactionKind.Expense)
            foreach (var handler in expenseHandlers) await handler.OnExpenseAsync(tx, ct);
        return tx;
    }

    public async Task<TransactionDto> TransferAsync(TransferRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var amount = Guard.Positive(req.AmountCents, "Valor");
        if (req.FromAccountId == req.ToAccountId) throw AppException.Invalid("Contas de origem e destino devem ser diferentes.");
        var from = await accounts.RequireAsync(req.FromAccountId, ct);
        var to = await accounts.RequireAsync(req.ToAccountId, ct);
        if (!from.IsCash || to.Kind == AccountKind.CreditCard)
            throw AppException.Invalid("Para pagar fatura de cartão use a tela da fatura.");

        var description = string.IsNullOrWhiteSpace(req.Description) ? $"Transferência para {to.Name}" : req.Description.Trim();
        var entry = ledger.Post(req.Date, description, source,
            [new JournalLine(to.LedgerAccountId, amount), new JournalLine(from.LedgerAccountId, -amount)]);
        var tx = new Transaction
        {
            Kind = TransactionKind.Transfer,
            Status = TransactionStatus.Posted,
            OccurredOn = req.Date,
            PostedOn = req.Date,
            CompetenceMonth = Guard.FirstOfMonth(req.Date),
            Description = description,
            AccountId = from.Id,
            CounterAccountId = to.Id,
            AmountCents = -amount,
            JournalEntryId = entry.Id,
            Source = source,
        };
        db.Transactions.Add(tx);
        audit.Record("transfer.create", nameof(Transaction), tx.Id, new { amount, from = from.Id, to = to.Id });
        await db.SaveChangesAsync(ct);
        return await GetAsync(tx.Id, ct);
    }

    public async Task<TransactionDto> AdjustAsync(AdjustRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var account = await accounts.RequireAsync(req.AccountId, ct);
        MoneyCents.Ensure(req.TargetBalanceCents);
        var current = await ledger.BalanceAsync(account.LedgerAccountId, req.Date, ct);
        var delta = req.TargetBalanceCents - current;
        if (delta == 0) throw AppException.Invalid("O saldo já é igual ao valor informado.");
        var reason = Guard.Text(req.Reason, "Motivo");
        var adjustments = await ledger.SystemAccountAsync(SystemAccounts.Adjustments, ct);
        var entry = ledger.Post(req.Date, $"Ajuste de saldo: {reason}", source,
            [new JournalLine(account.LedgerAccountId, delta), new JournalLine(adjustments.Id, -delta)]);
        var tx = new Transaction
        {
            Kind = TransactionKind.Adjustment,
            Status = TransactionStatus.Posted,
            OccurredOn = req.Date,
            PostedOn = req.Date,
            CompetenceMonth = Guard.FirstOfMonth(req.Date),
            Description = $"Ajuste de saldo: {reason}",
            AccountId = account.Id,
            AmountCents = delta,
            JournalEntryId = entry.Id,
            Source = source,
        };
        db.Transactions.Add(tx);
        audit.Record("account.adjust", nameof(Transaction), tx.Id, new { delta, reason });
        await db.SaveChangesAsync(ct);
        return await GetAsync(tx.Id, ct);
    }

    /// <summary>Reverses a posted transaction with an auditable counter-entry. Card purchases use cancellation.</summary>
    public async Task<TransactionDto> ReverseAsync(Guid id, ReverseRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var original = await db.Transactions.Include(t => t.Splits).FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw AppException.NotFound("Movimentação");
        if (original.Status == TransactionStatus.Reversed) throw AppException.Conflict("Movimentação já estornada.");
        if (original.ReversalOfTransactionId is not null) throw AppException.Conflict("Um estorno não pode ser estornado.");
        if (original.Kind == TransactionKind.CardPurchase)
            throw AppException.Invalid("Para desfazer uma compra no cartão, cancele a compra.");

        var date = req.Date ?? clock.Today;
        var reason = Guard.Text(req.Reason, "Motivo");
        var entry = await ledger.ReverseAsync(original.JournalEntryId, date, $"Estorno: {original.Description}", source, ct);
        var reversal = new Transaction
        {
            Kind = original.Kind,
            Status = TransactionStatus.Posted,
            OccurredOn = date,
            PostedOn = date,
            CompetenceMonth = original.CompetenceMonth,
            Description = $"Estorno: {original.Description}",
            AccountId = original.AccountId,
            CounterAccountId = original.CounterAccountId,
            AmountCents = -original.AmountCents,
            JournalEntryId = entry.Id,
            Source = source,
            Notes = reason,
            ReversalOfTransactionId = original.Id,
            Splits = original.Splits.Select(s => new TransactionSplit { CategoryId = s.CategoryId, AmountCents = -s.AmountCents, Memo = s.Memo }).ToList(),
        };
        original.Status = TransactionStatus.Reversed;
        original.ReversedByTransactionId = reversal.Id;
        db.Transactions.Add(reversal);

        if (original.Kind == TransactionKind.StatementPayment)
            await db.StatementPayments.Where(p => p.TransactionId == original.Id).ForEachAsync(p => p.Reversed = true, ct);
        if (original.Kind == TransactionKind.LoanPayment)
            await db.LoanInstallments.Where(i => i.PaidTransactionId == original.Id).ForEachAsync(i => { i.PaidTransactionId = null; i.PaidOn = null; }, ct);
        await db.Occurrences.Where(o => o.TransactionId == original.Id).ForEachAsync(o => { o.Status = OccurrenceStatus.Expected; o.TransactionId = null; }, ct);

        audit.Record("transaction.reverse", nameof(Transaction), original.Id, new { reason, reversal = reversal.Id });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("A movimentação foi alterada por outra operação.");
        }
        return await GetAsync(reversal.Id, ct);
    }

    public async Task<TransactionDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var tx = await db.Transactions.AsNoTracking().Include(t => t.Splits).FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw AppException.NotFound("Movimentação");
        return (await ToDtosAsync([tx], ct))[0];
    }

    public async Task<Page<TransactionDto>> ListAsync(TransactionQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var query = db.Transactions.AsNoTracking();
        if (q.AccountId is { } acc) query = query.Where(t => t.AccountId == acc || t.CounterAccountId == acc);
        if (q.CategoryId is { } cat) query = query.Where(t => t.Splits.Any(s => s.CategoryId == cat));
        if (q.From is { } from) query = query.Where(t => t.PostedOn >= from);
        if (q.To is { } to) query = query.Where(t => t.PostedOn <= to);
        if (q.Kind is { } kind) query = query.Where(t => t.Kind == kind);
        if (q.Status is { } status) query = query.Where(t => t.Status == status);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            if (MoneyParser.TryParsePtBr(term, out var cents) && cents != 0)
            {
                var abs = Math.Abs(cents);
                query = query.Where(t => t.AmountCents == abs || t.AmountCents == -abs);
            }
            else
            {
                var lower = term.ToLowerInvariant();
                query = query.Where(t => t.Description.ToLower().Contains(lower) || (t.Payee != null && t.Payee.ToLower().Contains(lower)));
            }
        }

        var total = await query.CountAsync(ct);
        var rows = await query.Include(t => t.Splits)
            .OrderByDescending(t => t.PostedOn).ThenByDescending(t => t.CreatedAt)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new Page<TransactionDto>(await ToDtosAsync(rows, ct), total, page, size);
    }

    private async Task<IReadOnlyList<TransactionDto>> ToDtosAsync(IReadOnlyList<Transaction> rows, CancellationToken ct)
    {
        var accountIds = rows.Select(t => t.AccountId).Concat(rows.Where(t => t.CounterAccountId != null).Select(t => t.CounterAccountId!.Value)).Distinct().ToList();
        var categoryIds = rows.SelectMany(t => t.Splits).Select(s => s.CategoryId).Distinct().ToList();
        var accountNames = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var categoryNames = await db.Categories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return rows.Select(t => new TransactionDto(
            t.Id, t.Kind, t.Status, t.OccurredOn, t.PostedOn, Domain.YearMonth.From(t.CompetenceMonth).ToString(),
            t.Description, t.Payee, t.AccountId, accountNames.GetValueOrDefault(t.AccountId, "?"),
            t.CounterAccountId, t.CounterAccountId is { } c ? accountNames.GetValueOrDefault(c) : null,
            t.AmountCents, "BRL", t.Source, t.Notes, t.Tags,
            t.Splits.Select(s => new SplitDto(s.CategoryId, categoryNames.GetValueOrDefault(s.CategoryId, "?"), s.AmountCents, s.Memo)).ToList(),
            t.ReversalOfTransactionId, t.ReversedByTransactionId)).ToList();
    }

    private static DateOnly CompetenceOf(string? month, DateOnly fallback) =>
        month is null ? Guard.FirstOfMonth(fallback)
        : Domain.YearMonth.TryParse(month, out var m) ? m.FirstDay
        : throw AppException.Invalid("Competência inválida (use yyyy-MM).");
}
