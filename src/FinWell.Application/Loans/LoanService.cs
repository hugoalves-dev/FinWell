using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Loans;

public sealed record LoanInstallmentRequest(int Number, DateOnly DueDate, long AmountCents, long? PrincipalCents = null, long? InterestCents = null, long? FeesCents = null);

public sealed record CreateLoanRequest(
    string Name, DateOnly StartDate, IReadOnlyList<LoanInstallmentRequest> Installments,
    string? Lender = null, long? PrincipalCents = null, long? OutstandingCents = null, decimal? MonthlyRate = null, string? Notes = null);

public sealed record PayLoanInstallmentRequest(Guid FromAccountId, DateOnly PaidOn, long? AmountCents = null);
public sealed record PrepayLoanInstallmentsRequest(Guid FromAccountId, DateOnly PaidOn, IReadOnlyList<int> Numbers, long AmountCents);

public sealed record LoanInstallmentDto(
    int Number, DateOnly DueDate, long AmountCents, long? PrincipalCents, long? InterestCents, long? FeesCents,
    bool Paid, DateOnly? PaidOn, bool Overdue);

/// <summary>OutstandingCents is null when the debt balance is unknown — it is never invented.</summary>
public sealed record LoanDto(
    Guid Id, string Name, string? Lender, Guid AccountId, long? PrincipalCents, long? OutstandingCents, decimal? MonthlyRate,
    DateOnly StartDate, long RemainingScheduledCents, int PaidCount, int TotalCount, IReadOnlyList<LoanInstallmentDto> Installments);

/// <summary>Financing with a manual schedule (MVP). Principal, interest and fees are split only when informed.</summary>
public sealed class LoanService(IFinWellDb db, LedgerService ledger, AccountService accounts, AuditService audit, IClock clock)
{
    public async Task<LoanDto> PrepayInstallmentsAsync(Guid loanId, PrepayLoanInstallmentsRequest req, CancellationToken ct = default)
    {
        var loan = await db.Loans.Include(l => l.Installments).FirstOrDefaultAsync(l => l.Id == loanId, ct) ?? throw AppException.NotFound("Financiamento");
        if (req.Numbers.Count == 0 || req.Numbers.Distinct().Count() != req.Numbers.Count)
            throw AppException.Invalid("Selecione parcelas diferentes para antecipar.");
        var installments = loan.Installments.Where(i => req.Numbers.Contains(i.Number)).ToList();
        if (installments.Count != req.Numbers.Count) throw AppException.NotFound("Parcela");
        if (installments.Any(i => i.PaidTransactionId is not null)) throw AppException.Conflict("Uma ou mais parcelas já foram pagas.");
        if (installments.Any(i => i.DueDate <= req.PaidOn)) throw AppException.Invalid("Antecipe apenas parcelas com vencimento posterior à data do pagamento.");
        var total = installments.Sum(i => i.AmountCents);
        var amount = Guard.Positive(req.AmountCents, "Valor");
        if (amount > total) throw AppException.Invalid("O valor pago não pode superar o total original das parcelas.");
        var from = await accounts.RequireAsync(req.FromAccountId, ct);
        if (!from.IsCash) throw AppException.Invalid("O pagamento deve sair de uma conta de caixa.");
        var loanAccount = await accounts.RequireAsync(loan.AccountId, ct);

        var debt = loan.OutstandingCents is null ? 0 : Math.Max(0, -await ledger.BalanceAsync(loanAccount.LedgerAccountId, DateOnly.MaxValue, ct));
        var principal = loan.OutstandingCents is null ? 0 : Math.Min(amount, debt);
        var remaining = amount - principal;
        var fees = Math.Min(remaining, installments.Sum(i => i.FeesCents ?? 0));
        var interest = loan.OutstandingCents is null ? amount : remaining - fees;
        var lines = new List<JournalLine> { new(from.LedgerAccountId, -amount) };
        if (principal > 0) lines.Add(new(loanAccount.LedgerAccountId, principal));
        if (loan.OutstandingCents is null && amount > 0)
        {
            var expense = (await db.Categories.FirstOrDefaultAsync(c => c.Name == "Financiamentos", ct))?.LedgerAccountId ?? (await ledger.SystemAccountAsync(SystemAccounts.UncategorizedExpense, ct)).Id;
            lines.Add(new(expense, amount));
        }
        else
        {
            if (interest > 0) lines.Add(new((await ledger.SystemAccountAsync(SystemAccounts.Interest, ct)).Id, interest));
            if (fees > 0) lines.Add(new((await ledger.SystemAccountAsync(SystemAccounts.Fees, ct)).Id, fees));
        }
        var detail = string.Join(", ", installments.OrderByDescending(i => i.Number).Select(i => $"parcela {i.Number} ({i.DueDate:MM/yyyy})"));
        var description = $"Antecipação de financiamento — {loan.Name}";
        var notes = $"Parcelas: {detail}. Total original: {total} centavos. Valor pago: {amount} centavos. Desconto: {total - amount} centavos.";
        var entry = ledger.Post(req.PaidOn, description, EntrySource.Manual, lines);
        var tx = new Transaction { Kind = TransactionKind.LoanPayment, Status = TransactionStatus.Posted, OccurredOn = req.PaidOn, PostedOn = req.PaidOn,
            CompetenceMonth = Guard.FirstOfMonth(req.PaidOn), Description = description, Notes = notes, AccountId = from.Id, CounterAccountId = loanAccount.Id,
            AmountCents = -amount, JournalEntryId = entry.Id, Source = EntrySource.Manual };
        db.Transactions.Add(tx);
        foreach (var installment in installments) { installment.PaidTransactionId = tx.Id; installment.PaidOn = req.PaidOn; }
        audit.Record("loan.prepay", nameof(Loan), loan.Id, new { numbers = req.Numbers, total, amount, discount = total - amount });
        await db.SaveChangesAsync(ct);
        return await GetAsync(loan.Id, ct);
    }

    public async Task<LoanDto> CreateAsync(CreateLoanRequest req, CancellationToken ct = default)
    {
        if (req.Installments.Count == 0) throw AppException.Invalid("Informe ao menos uma parcela.");
        if (req.Installments.Select(i => i.Number).Distinct().Count() != req.Installments.Count)
            throw AppException.Invalid("Números de parcela repetidos.");
        foreach (var i in req.Installments)
        {
            Guard.Positive(i.AmountCents, "Valor da parcela");
            var parts = (i.PrincipalCents ?? 0) + (i.InterestCents ?? 0) + (i.FeesCents ?? 0);
            if (i.PrincipalCents is not null && parts != i.AmountCents)
                throw AppException.Invalid($"Parcela {i.Number}: principal + juros + tarifas deve ser igual ao valor.");
        }

        var account = await accounts.AddAsync(new CreateAccountRequest(Guard.Text(req.Name, "Nome", 120), AccountKind.Loan, req.Lender), ct);
        if (req.OutstandingCents is { } outstanding and > 0)
        {
            var opening = await ledger.SystemAccountAsync(SystemAccounts.Opening, ct);
            ledger.Post(req.StartDate, $"Saldo devedor inicial — {account.Name}", EntrySource.Manual,
                [new JournalLine(account.LedgerAccountId, -outstanding), new JournalLine(opening.Id, outstanding)]);
        }

        var loan = new Loan
        {
            Name = account.Name,
            Lender = req.Lender,
            AccountId = account.Id,
            PrincipalCents = req.PrincipalCents,
            OutstandingCents = req.OutstandingCents,
            MonthlyRate = req.MonthlyRate,
            StartDate = req.StartDate,
            Notes = req.Notes,
            Installments = req.Installments.OrderBy(i => i.Number).Select(i => new LoanInstallment
            {
                Number = i.Number, DueDate = i.DueDate, AmountCents = i.AmountCents,
                PrincipalCents = i.PrincipalCents, InterestCents = i.InterestCents, FeesCents = i.FeesCents,
            }).ToList(),
        };
        db.Loans.Add(loan);
        audit.Record("loan.create", nameof(Loan), loan.Id, new { loan.Name, count = loan.Installments.Count });
        await db.SaveChangesAsync(ct);
        return await GetAsync(loan.Id, ct);
    }

    /// <summary>
    /// Deletes a financing entered by mistake, with its installments, its account and the opening debt recorded at creation.
    /// Once any installment was paid (or the account has other movements or recurrences) it has history and is kept.
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var loan = await db.Loans.Include(l => l.Installments).FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw AppException.NotFound("Financiamento");
        var account = await db.Accounts.FirstAsync(a => a.Id == loan.AccountId, ct);
        var inUse = loan.Installments.Any(i => i.PaidTransactionId is not null)
                    || await db.Transactions.AnyAsync(t => t.AccountId == account.Id || t.CounterAccountId == account.Id, ct)
                    || await db.Schedules.AnyAsync(s => s.AccountId == account.Id, ct)
                    || await db.ExternalRecords.AnyAsync(r => r.AccountId == account.Id, ct);
        if (inUse)
            throw AppException.Conflict("Este financiamento já tem parcela paga ou movimentações e não pode ser excluído; o histórico precisa ser mantido.");

        // The ledger is append-only: the opening debt recorded at creation (the only entry, as the account has no transactions)
        // is reversed on its own date, so every balance goes back to what it was. The emptied account is archived, not
        // deleted, because those entries still reference it.
        var entryIds = await db.Postings.Where(p => p.LedgerAccountId == account.LedgerAccountId).Select(p => p.JournalEntryId).Distinct().ToListAsync(ct);
        var reversed = await db.JournalEntries.Where(e => e.ReversalOfId != null && entryIds.Contains(e.ReversalOfId.Value)).Select(e => e.ReversalOfId!.Value).ToListAsync(ct);
        foreach (var entry in await db.JournalEntries.Where(e => entryIds.Contains(e.Id) && e.ReversalOfId == null && !reversed.Contains(e.Id)).ToListAsync(ct))
            await ledger.ReverseAsync(entry.Id, entry.EffectiveDate, $"Exclusão do financiamento {loan.Name}", EntrySource.Manual, ct);
        db.LoanInstallments.RemoveRange(loan.Installments);
        db.Loans.Remove(loan);
        account.Archived = true;
        audit.Record("loan.delete", nameof(Loan), loan.Id, new { loan.Name, count = loan.Installments.Count });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Pays one installment from a cash account. Known principal reduces the debt and interest/fees are expenses.
    /// Without a split, the payment reduces the recorded debt (if known) and any excess is treated as interest;
    /// if the debt is unknown the whole payment is a financing expense.
    /// </summary>
    public async Task<LoanDto> PayInstallmentAsync(Guid loanId, int number, PayLoanInstallmentRequest req, EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        var loan = await db.Loans.Include(l => l.Installments).FirstOrDefaultAsync(l => l.Id == loanId, ct) ?? throw AppException.NotFound("Financiamento");
        var installment = loan.Installments.FirstOrDefault(i => i.Number == number) ?? throw AppException.NotFound("Parcela");
        if (installment.PaidTransactionId is not null) throw AppException.Conflict("Parcela já paga.");
        var from = await accounts.RequireAsync(req.FromAccountId, ct);
        if (!from.IsCash) throw AppException.Invalid("O pagamento deve sair de uma conta de caixa.");
        var loanAccount = await accounts.RequireAsync(loan.AccountId, ct);
        var amount = Guard.Positive(req.AmountCents ?? installment.AmountCents, "Valor");

        var lines = new List<JournalLine> { new(from.LedgerAccountId, -amount) };
        var debt = -await ledger.BalanceAsync(loanAccount.LedgerAccountId, DateOnly.MaxValue, ct);
        long principal;
        long interest;
        long fees = 0;
        if (installment.PrincipalCents is { } p && req.AmountCents is null)
        {
            principal = p;
            interest = installment.InterestCents ?? 0;
            fees = installment.FeesCents ?? 0;
        }
        else if (loan.OutstandingCents is not null)
        {
            principal = Math.Min(amount, Math.Max(0, debt));
            interest = amount - principal;
        }
        else
        {
            principal = 0;
            interest = amount;
        }

        if (principal > 0) lines.Add(new JournalLine(loanAccount.LedgerAccountId, principal));
        if (interest > 0)
        {
            var expense = loan.OutstandingCents is null
                ? (await db.Categories.FirstOrDefaultAsync(c => c.Name == "Financiamentos", ct))?.LedgerAccountId ?? (await ledger.SystemAccountAsync(SystemAccounts.UncategorizedExpense, ct)).Id
                : (await ledger.SystemAccountAsync(SystemAccounts.Interest, ct)).Id;
            lines.Add(new JournalLine(expense, interest));
        }
        if (fees > 0) lines.Add(new JournalLine((await ledger.SystemAccountAsync(SystemAccounts.Fees, ct)).Id, fees));

        var description = $"{loan.Name} — parcela {number}";
        var entry = ledger.Post(req.PaidOn, description, source, lines);
        var tx = new Transaction
        {
            Kind = TransactionKind.LoanPayment,
            Status = TransactionStatus.Posted,
            OccurredOn = req.PaidOn,
            PostedOn = req.PaidOn,
            CompetenceMonth = Guard.FirstOfMonth(installment.DueDate),
            Description = description,
            AccountId = from.Id,
            CounterAccountId = loanAccount.Id,
            AmountCents = -amount,
            JournalEntryId = entry.Id,
            Source = source,
        };
        db.Transactions.Add(tx);
        installment.PaidTransactionId = tx.Id;
        installment.PaidOn = req.PaidOn;
        audit.Record("loan.pay", nameof(Loan), loan.Id, new { number, amount, principal, interest, fees });
        await db.SaveChangesAsync(ct);
        return await GetAsync(loan.Id, ct);
    }

    public async Task<IReadOnlyList<LoanDto>> ListAsync(CancellationToken ct = default)
    {
        var ids = await db.Loans.AsNoTracking().OrderBy(l => l.Name).Select(l => l.Id).ToListAsync(ct);
        var result = new List<LoanDto>();
        foreach (var id in ids) result.Add(await GetAsync(id, ct));
        return result;
    }

    public async Task<LoanDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var loan = await db.Loans.AsNoTracking().Include(l => l.Installments).FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw AppException.NotFound("Financiamento");
        long? outstanding = null;
        if (loan.OutstandingCents is not null)
        {
            var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == loan.AccountId, ct);
            outstanding = -await ledger.BalanceAsync(account.LedgerAccountId, DateOnly.MaxValue, ct);
        }
        var today = clock.Today;
        var items = loan.Installments.OrderBy(i => i.Number).Select(i => new LoanInstallmentDto(
            i.Number, i.DueDate, i.AmountCents, i.PrincipalCents, i.InterestCents, i.FeesCents,
            i.PaidTransactionId is not null, i.PaidOn, i.PaidTransactionId is null && i.DueDate < today)).ToList();
        return new LoanDto(loan.Id, loan.Name, loan.Lender, loan.AccountId, loan.PrincipalCents, outstanding, loan.MonthlyRate, loan.StartDate,
            items.Where(i => !i.Paid).Sum(i => i.AmountCents), items.Count(i => i.Paid), items.Count, items);
    }
}
