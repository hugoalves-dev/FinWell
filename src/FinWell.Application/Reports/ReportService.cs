using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Reports;

public sealed record IncomeExpenseDto(DateOnly From, DateOnly To, long IncomeCents, long ExpenseCents, long NetCents, string Basis);

public sealed record CategorySpendDto(Guid? CategoryId, string Name, long AmountCents);

public sealed class ReportService(IFinWellDb db)
{
    /// <summary>Consolidated income/expense by posting date (ledger basis). Transfers and payments net to zero.</summary>
    public async Task<IncomeExpenseDto> IncomeExpenseAsync(DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var rows = await (from p in db.Postings
                          join l in db.LedgerAccounts on p.LedgerAccountId equals l.Id
                          where p.EffectiveDate >= start && p.EffectiveDate <= end
                                && (l.Type == LedgerAccountType.Income || l.Type == LedgerAccountType.Expense)
                          group p by l.Type into g
                          select new { Type = g.Key, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);
        var income = -rows.Where(r => r.Type == LedgerAccountType.Income).Sum(r => r.Sum);
        var expense = rows.Where(r => r.Type == LedgerAccountType.Expense).Sum(r => r.Sum);
        return new IncomeExpenseDto(start, end, income, expense, income - expense, "ledger");
    }

    /// <summary>Expense by category by ledger date (purchase basis for card purchases).</summary>
    public async Task<IReadOnlyList<CategorySpendDto>> SpendingByCategoryAsync(DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var rows = await (from p in db.Postings
                          join l in db.LedgerAccounts on p.LedgerAccountId equals l.Id
                          where p.EffectiveDate >= start && p.EffectiveDate <= end && l.Type == LedgerAccountType.Expense
                          group p by new { l.Id, l.Name } into g
                          select new { g.Key.Id, g.Key.Name, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.LedgerAccountId, ct);
        return rows.Where(r => r.Sum != 0)
            .Select(r => new CategorySpendDto(categories.TryGetValue(r.Id, out var c) ? c.Id : null, categories.TryGetValue(r.Id, out var c2) ? c2.Name : r.Name, r.Sum))
            .OrderByDescending(r => r.AmountCents).ToList();
    }
}
