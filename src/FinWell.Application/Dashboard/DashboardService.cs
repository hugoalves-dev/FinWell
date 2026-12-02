using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Alerts;
using FinWell.Application.Cards;
using FinWell.Application.Forecast;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Application.Reports;
using FinWell.Application.Reservations;
using FinWell.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Dashboard;

public sealed record NextStatementDto(Guid StatementId, Guid CardId, string CardName, string Month, DateOnly DueDate, long OpenCents, long CoverageCents, long UncoveredCents);

public sealed record SeriesPointDto(DateOnly Date, long BalanceCents);

public sealed record UpcomingDto(DateOnly Date, string Description, long AmountCents, string SourceType, string Certainty, bool Overdue);

/// <summary>
/// Independent metrics (spec §2.1): real cash, free cash after reserves, card debt and tracked net worth are
/// never merged. Every value carries the reference date.
/// </summary>
public sealed record DashboardDto(
    DateOnly AsOf,
    long RealCashCents, long FreeCashCents, long RestrictedCashCents, long ReservedCents, long FreeCashAfterReservationsCents,
    long CardDebtCents, long LoanDebtCents, long TrackedNetWorthCents, string NetWorthCoverage,
    NextStatementDto? NextStatement,
    long ProjectedEndOfMonthCents, long ProjectedLeftoverCents, DateOnly? FirstCriticalDate, long LowestProjectedCents,
    long MonthIncomeCents, long MonthExpenseCents,
    IReadOnlyList<SeriesPointDto> Series, IReadOnlyList<AlertDto> Alerts, IReadOnlyList<UpcomingDto> Upcoming);

public sealed class DashboardService(
    IFinWellDb db, AccountService accounts, LedgerService ledger, ReservationService reservations, StatementService statements,
    ForecastService forecast, AlertService alerts, ReportService reports, IClock clock)
{
    public async Task<DashboardDto> GetAsync(DateOnly? asOf, CancellationToken ct = default)
    {
        var today = asOf ?? clock.Today;
        var cash = await accounts.CashPositionAsync(today, ct);
        var free = await reservations.FreeCashAsync(today, ct);

        var all = await db.Accounts.AsNoTracking().ToListAsync(ct);
        var balances = await ledger.BalancesAsync(all.Select(a => a.LedgerAccountId).ToList(), DateOnly.MaxValue, ct);
        long Sum(Func<Account, bool> filter) => all.Where(filter).Sum(a => balances[a.LedgerAccountId]);
        var cardDebt = -Sum(a => a.Kind == AccountKind.CreditCard);
        var loanDebt = -Sum(a => a.Kind == AccountKind.Loan);
        var netWorth = Sum(_ => true);
        var unknownLoans = await db.Loans.AnyAsync(l => l.OutstandingCents == null, ct);
        var coverage = all.Any(a => a.Kind == AccountKind.OtherAsset) && !unknownLoans ? "full" : "limited";

        var summaries = await statements.SummariesAsync(null, ct);
        var next = summaries.Where(s => s.OpenCents > 0).OrderBy(s => s.DueDate).FirstOrDefault();
        NextStatementDto? nextDto = null;
        if (next is not null)
        {
            var detail = await statements.GetAsync(next.Id, ct);
            nextDto = new NextStatementDto(next.Id, next.CardId, detail.CardName, next.Month, next.DueDate, next.OpenCents, detail.CoverageCents, detail.UncoveredCents);
        }

        var month = YearMonth.From(today);
        var projection = await forecast.BuildAsync(new ForecastQuery(today, today.AddDays(89)), ct);
        var endOfMonth = projection.Days.LastOrDefault(d => d.Date <= month.LastDay)?.EndBalanceCents ?? projection.StartBalanceCents;
        var monthReport = await reports.IncomeExpenseAsync(month.FirstDay, month.LastDay, ct);
        var upcoming = projection.Days.Where(d => d.Date <= today.AddDays(14))
            .SelectMany(d => d.Events.Select(e => new UpcomingDto(d.Date, e.Description, e.AmountCents, e.SourceType, e.Certainty.ToString(), e.Overdue)))
            .ToList();

        return new DashboardDto(
            today, cash.RealCashCents, cash.FreeCashCents, cash.RestrictedCashCents, free.ReservedCents, free.FreeCashAfterReservationsCents,
            cardDebt, loanDebt, netWorth, coverage, nextDto,
            endOfMonth, endOfMonth - free.ReservedCents, projection.FirstNegativeDate, projection.LowestBalanceCents,
            monthReport.IncomeCents, monthReport.ExpenseCents,
            projection.Days.Select(d => new SeriesPointDto(d.Date, d.EndBalanceCents)).ToList(),
            await alerts.ComputeAsync(today, ct), upcoming);
    }
}
