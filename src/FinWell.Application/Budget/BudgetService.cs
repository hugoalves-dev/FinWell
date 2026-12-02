using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Domain;
using FinWell.Domain.Budget;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Budget;

public sealed record SetLineRequest(long PlannedCents);

public sealed record SetModeRequest(BudgetMode Mode);

public sealed record BudgetLineDto(
    Guid CategoryId, string CategoryName, CategoryKind Kind, CategoryPolicy Policy, bool Rollover,
    long PlannedCents, long SpentCents, long CommittedCents, long ReservedCents, long RolloverInCents, long AvailableCents,
    bool OverLimit);

/// <summary>
/// One month of the hybrid budget. Real and forecast values are separate: ToAllocateRealCents only counts
/// real free cash; ExpectedIncomeCents is a forecast and never enters the real amount to allocate.
/// </summary>
public sealed record BudgetMonthDto(
    string Month, BudgetMode Mode,
    long ToAllocateRealCents, long ExpectedIncomeCents, long ReceivedIncomeCents,
    long PlannedCents, long SpentCents, long CommittedCents, long ReservedCents,
    IReadOnlyList<BudgetLineDto> Lines, IReadOnlyList<BudgetLineDto> IncomeLines);

public sealed class BudgetService(IFinWellDb db, ReservationService reservations, AuditService audit, IClock clock)
{
    private const int MaxRolloverMonths = 36;

    public async Task<BudgetMonthDto> GetMonthAsync(YearMonth month, CancellationToken ct = default)
    {
        var mode = (await db.BudgetMonths.AsNoTracking().FirstOrDefaultAsync(m => m.Month == month.FirstDay, ct))?.Mode ?? BudgetMode.Simple;
        var categories = await db.Categories.AsNoTracking().Where(c => !c.Archived).OrderBy(c => c.Name).ToListAsync(ct);
        var firstMonth = month.AddMonths(-MaxRolloverMonths);
        var planned = await db.BudgetLines.AsNoTracking()
            .Where(l => l.Month >= firstMonth.FirstDay && l.Month <= month.FirstDay)
            .ToListAsync(ct);
        var spent = await SpentByCategoryAsync(firstMonth, month, ct);
        var committed = await CommittedByCategoryAsync(month, ct);
        var reserved = await ReservationQueries.BalancesByTargetAsync(db, BucketKind.Category, null, ct);

        var lines = new List<BudgetLineDto>();
        foreach (var c in categories)
        {
            long PlannedIn(YearMonth m) => planned.Where(l => l.CategoryId == c.Id && l.Month == m.FirstDay).Sum(l => l.PlannedCents);
            long SpentIn(YearMonth m) => spent.GetValueOrDefault((c.Id, m));

            long rolloverIn = 0;
            if (c.Rollover)
            {
                var start = planned.Where(l => l.CategoryId == c.Id).Select(l => YearMonth.From(l.Month)).DefaultIfEmpty(month).Min();
                for (var m = start; m < month; m = m.AddMonths(1))
                    rolloverIn = BudgetMath.Rollover(BudgetMath.Available(PlannedIn(m), rolloverIn, SpentIn(m)), c.AllowNegativeRollover);
            }
            var plannedNow = PlannedIn(month);
            var spentNow = SpentIn(month);
            var available = BudgetMath.Available(plannedNow, rolloverIn, spentNow);
            var limited = c.Kind == CategoryKind.Expense && c.Policy is not CategoryPolicy.Tracking && (plannedNow > 0 || rolloverIn > 0);
            lines.Add(new BudgetLineDto(
                c.Id, c.Name, c.Kind, c.Policy, c.Rollover, plannedNow, spentNow, committed.GetValueOrDefault(c.Id),
                reserved.GetValueOrDefault(c.Id), rolloverIn, available, limited && available < 0));
        }

        var expense = lines.Where(l => l.Kind == CategoryKind.Expense).ToList();
        var income = lines.Where(l => l.Kind == CategoryKind.Income).ToList();
        var free = await reservations.FreeCashAsync(clock.Today, ct);
        var expectedIncome = await db.Occurrences.AsNoTracking()
            .Where(o => o.Status == OccurrenceStatus.Expected && o.ExpectedOn >= month.FirstDay && o.ExpectedOn <= month.LastDay)
            .Join(db.Schedules.Where(s => s.Kind == ScheduleKind.Income), o => o.ScheduleId, s => s.Id, (o, _) => o.AmountCents)
            .SumAsync(ct);

        return new BudgetMonthDto(
            month.ToString(), mode,
            free.FreeCashAfterReservationsCents, expectedIncome, income.Sum(l => l.SpentCents),
            expense.Sum(l => l.PlannedCents), expense.Sum(l => l.SpentCents), expense.Sum(l => l.CommittedCents), expense.Sum(l => l.ReservedCents),
            expense, income);
    }

    public async Task<BudgetLineDto> SetLineAsync(YearMonth month, Guid categoryId, SetLineRequest req, CancellationToken ct = default)
    {
        if (req.PlannedCents < 0) throw AppException.Invalid("Valor planejado não pode ser negativo.");
        Domain.Money.MoneyCents.Ensure(req.PlannedCents);
        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, ct)) throw AppException.NotFound("Categoria");
        var line = await db.BudgetLines.FirstOrDefaultAsync(l => l.Month == month.FirstDay && l.CategoryId == categoryId, ct);
        if (line is null) db.BudgetLines.Add(line = new BudgetLine { Month = month.FirstDay, CategoryId = categoryId });
        line.PlannedCents = req.PlannedCents;
        audit.Record("budget.set_line", nameof(BudgetLine), line.Id, new { month = month.ToString(), req.PlannedCents });
        await db.SaveChangesAsync(ct);
        var dto = await GetMonthAsync(month, ct);
        return dto.Lines.Concat(dto.IncomeLines).Single(l => l.CategoryId == categoryId);
    }

    public async Task<BudgetMonthDto> SetModeAsync(YearMonth month, SetModeRequest req, CancellationToken ct = default)
    {
        var row = await db.BudgetMonths.FirstOrDefaultAsync(m => m.Month == month.FirstDay, ct);
        if (row is null) db.BudgetMonths.Add(row = new BudgetMonth { Month = month.FirstDay });
        row.Mode = req.Mode;
        audit.Record("budget.set_mode", nameof(BudgetMonth), row.Id, new { month = month.ToString(), req.Mode });
        await db.SaveChangesAsync(ct);
        return await GetMonthAsync(month, ct);
    }

    /// <summary>Copies planned amounts (and mode) from the previous month; existing lines are kept.</summary>
    public async Task<BudgetMonthDto> CopyPreviousAsync(YearMonth month, CancellationToken ct = default)
    {
        var previous = month.AddMonths(-1).FirstDay;
        var source = await db.BudgetLines.AsNoTracking().Where(l => l.Month == previous).ToListAsync(ct);
        var existing = await db.BudgetLines.Where(l => l.Month == month.FirstDay).Select(l => l.CategoryId).ToListAsync(ct);
        foreach (var line in source.Where(l => !existing.Contains(l.CategoryId)))
            db.BudgetLines.Add(new BudgetLine { Month = month.FirstDay, CategoryId = line.CategoryId, PlannedCents = line.PlannedCents });
        var prevMode = await db.BudgetMonths.AsNoTracking().FirstOrDefaultAsync(m => m.Month == previous, ct);
        if (prevMode is not null && !await db.BudgetMonths.AnyAsync(m => m.Month == month.FirstDay, ct))
            db.BudgetMonths.Add(new BudgetMonth { Month = month.FirstDay, Mode = prevMode.Mode });
        audit.Record("budget.copy_previous", nameof(BudgetMonth), null, new { month = month.ToString() });
        await db.SaveChangesAsync(ct);
        return await GetMonthAsync(month, ct);
    }

    /// <summary>
    /// Spending per category and competence month. Card purchases count in the purchase month, unless the
    /// purchase uses installment competence: then each installment counts in its statement month.
    /// Reversals carry negative splits in the original competence, so cancelled items net to zero.
    /// </summary>
    private async Task<Dictionary<(Guid, YearMonth), long>> SpentByCategoryAsync(YearMonth startMonth, YearMonth endMonth, CancellationToken ct)
    {
        var installmentPurchaseTx = db.CardPurchases.Where(p => p.BudgetCompetence == BudgetCompetence.Installment && p.TransactionId != null)
            .Select(p => p.TransactionId!.Value);
        var installmentReversalTx = db.Transactions.Where(t => t.ReversalOfTransactionId != null && installmentPurchaseTx.Contains(t.ReversalOfTransactionId.Value))
            .Select(t => t.Id);

        var bySplit = await (from t in db.Transactions
                             from s in t.Splits
                             where t.CompetenceMonth >= startMonth.FirstDay && t.CompetenceMonth <= endMonth.FirstDay
                                   && (t.Kind == TransactionKind.Expense || t.Kind == TransactionKind.Income || t.Kind == TransactionKind.CardPurchase)
                                   && !installmentPurchaseTx.Contains(t.Id) && !installmentReversalTx.Contains(t.Id)
                             group s by new { s.CategoryId, t.CompetenceMonth } into g
                             select new { g.Key.CategoryId, g.Key.CompetenceMonth, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);

        var byInstallment = await (from i in db.Installments
                                   join p in db.CardPurchases on i.PurchaseId equals p.Id
                                   join st in db.Statements on i.StatementId equals st.Id
                                   where p.BudgetCompetence == BudgetCompetence.Installment && p.Status == PurchaseStatus.Confirmed && !i.Cancelled
                                         && st.Month >= startMonth.FirstDay && st.Month <= endMonth.FirstDay
                                   group i by new { p.CategoryId, st.Month } into g
                                   select new { g.Key.CategoryId, g.Key.Month, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);

        var result = new Dictionary<(Guid, YearMonth), long>();
        foreach (var r in bySplit) Add(r.CategoryId, YearMonth.From(r.CompetenceMonth), r.Sum);
        foreach (var r in byInstallment) Add(r.CategoryId, YearMonth.From(r.Month), r.Sum);
        return result;

        void Add(Guid category, YearMonth m, long amount) => result[(category, m)] = result.GetValueOrDefault((category, m)) + amount;
    }

    /// <summary>Installments of the category billed in this month's statements that are not paid yet.</summary>
    private async Task<Dictionary<Guid, long>> CommittedByCategoryAsync(YearMonth month, CancellationToken ct)
    {
        var rows = await (from i in db.Installments
                          join p in db.CardPurchases on i.PurchaseId equals p.Id
                          join st in db.Statements on i.StatementId equals st.Id
                          where !i.Cancelled && p.Status == PurchaseStatus.Confirmed && st.Month == month.FirstDay
                                && !db.StatementPayments.Any(sp => sp.StatementId == st.Id && !sp.Reversed)
                          group i by p.CategoryId into g
                          select new { g.Key, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => r.Sum);
    }
}
