using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Ledger;

public static class SystemAccounts
{
    public const string Opening = "equity:opening";
    public const string Adjustments = "equity:adjustments";
    public const string UncategorizedExpense = "expense:uncategorized";
    public const string UncategorizedIncome = "income:uncategorized";
    public const string Interest = "expense:interest";
    public const string Fees = "expense:fees";
}

/// <summary>The only place that writes journal entries. Keeps every entry balanced.</summary>
public sealed class LedgerService(IFinWellDb db, RequestContext request)
{
    public async Task<LedgerAccount> SystemAccountAsync(string code, CancellationToken ct = default)
    {
        var existing = await db.LedgerAccounts.FirstOrDefaultAsync(a => a.SystemCode == code, ct)
            ?? db.LedgerAccounts.Local.FirstOrDefault(a => a.SystemCode == code);
        if (existing is not null) return existing;
        var (name, type) = code switch
        {
            SystemAccounts.Opening => ("Saldos iniciais", LedgerAccountType.Equity),
            SystemAccounts.Adjustments => ("Ajustes de saldo", LedgerAccountType.Equity),
            SystemAccounts.UncategorizedExpense => ("Despesas sem categoria", LedgerAccountType.Expense),
            SystemAccounts.UncategorizedIncome => ("Receitas sem categoria", LedgerAccountType.Income),
            SystemAccounts.Interest => ("Juros", LedgerAccountType.Expense),
            SystemAccounts.Fees => ("Tarifas e encargos", LedgerAccountType.Expense),
            _ => throw new ArgumentOutOfRangeException(nameof(code)),
        };
        var account = new LedgerAccount { Name = name, Type = type, SystemCode = code };
        db.LedgerAccounts.Add(account);
        return account;
    }

    public JournalEntry Post(DateOnly date, string description, EntrySource source, IEnumerable<JournalLine> lines, Guid? reversalOf = null)
    {
        var valid = JournalLines.Validate(lines);
        var entry = new JournalEntry
        {
            EffectiveDate = date,
            Description = description,
            Source = source,
            Actor = request.Actor,
            ReversalOfId = reversalOf,
        };
        foreach (var line in valid)
            entry.Postings.Add(new Posting { LedgerAccountId = line.LedgerAccountId, AmountCents = line.AmountCents, EffectiveDate = date });
        db.JournalEntries.Add(entry);
        return entry;
    }

    public async Task<JournalEntry> ReverseAsync(Guid entryId, DateOnly date, string description, EntrySource source, CancellationToken ct = default)
    {
        var original = await db.JournalEntries.Include(e => e.Postings).FirstAsync(e => e.Id == entryId, ct);
        var lines = JournalLines.Reverse(original.Postings.Select(p => new JournalLine(p.LedgerAccountId, p.AmountCents)));
        return Post(date, description, source, lines, original.Id);
    }

    /// <summary>Natural debit-positive balance of each ledger account up to and including asOf.</summary>
    public async Task<Dictionary<Guid, long>> BalancesAsync(IReadOnlyCollection<Guid> ledgerAccountIds, DateOnly asOf, CancellationToken ct = default)
    {
        var rows = await db.Postings
            .Where(p => ledgerAccountIds.Contains(p.LedgerAccountId) && p.EffectiveDate <= asOf)
            .GroupBy(p => p.LedgerAccountId)
            .Select(g => new { g.Key, Sum = g.Sum(p => p.AmountCents) })
            .ToListAsync(ct);
        var result = ledgerAccountIds.Distinct().ToDictionary(id => id, _ => 0L);
        foreach (var r in rows) result[r.Key] = r.Sum;
        return result;
    }

    public async Task<long> BalanceAsync(Guid ledgerAccountId, DateOnly asOf, CancellationToken ct = default) =>
        (await BalancesAsync([ledgerAccountId], asOf, ct))[ledgerAccountId];
}
