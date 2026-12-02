using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Alerts;
using FinWell.Application.Cards;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain;
using FinWell.Domain.Forecast;
using FinWell.Domain.Money;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Forecast;

public sealed record ForecastQuery(DateOnly From, DateOnly To, bool Conservative = false, bool IncludeHypothetical = false, bool IncludeRestricted = false);

public sealed record ForecastEventDto(string SourceId, string SourceType, DateOnly Date, long AmountCents, Certainty Certainty, string Description, bool Overdue);

public sealed record ForecastDayDto(DateOnly Date, long EndBalanceCents, IReadOnlyList<ForecastEventDto> Events);

public sealed record ForecastMonthDto(string Month, long InflowCents, long OutflowCents, long EndBalanceCents);

/// <summary>Projected cash: real starting balance + expected inflows − expected outflows, each source counted once.</summary>
public sealed record ForecastDto(
    DateOnly From, DateOnly To, DateOnly AsOf, long StartBalanceCents, long EndBalanceCents,
    long LowestBalanceCents, DateOnly LowestBalanceDate, DateOnly? FirstNegativeDate,
    IReadOnlyList<ForecastDayDto> Days, IReadOnlyList<ForecastMonthDto> Months, string Basis);

public sealed record ScenarioEventRequest(DateOnly Date, long AmountCents, string Description, Certainty Certainty = Certainty.Hypothetical);

public sealed record ScenarioPreviewRequest(
    DateOnly From, DateOnly To,
    IReadOnlyList<ScenarioEventRequest>? AddEvents = null,
    IReadOnlyList<string>? RemoveSourceIds = null,
    bool Conservative = false,
    bool IncludePlannedPurchases = true);

public sealed record ScenarioPreviewDto(ForecastDto Baseline, ForecastDto Scenario, long DifferenceCents);

/// <summary>
/// Builds forecast events from contracted and expected sources: open statements (which already contain their
/// installments), unpaid loan installments, expected recurrence occurrences and, optionally, planned purchases.
/// Settled items are real transactions and disappear from the future; overdue ones stay visible.
/// </summary>
public sealed class ForecastService(IFinWellDb db, AccountService accounts, CardService cards, StatementService statements, IClock clock)
{
    public async Task<ForecastDto> BuildAsync(ForecastQuery q, CancellationToken ct = default)
    {
        var events = await EventsAsync(q.To, q.IncludeHypothetical, ct);
        return await RunAsync(q, events, ct);
    }

    public async Task<ScenarioPreviewDto> PreviewScenarioAsync(ScenarioPreviewRequest req, CancellationToken ct = default)
    {
        var baseQuery = new ForecastQuery(req.From, req.To);
        var events = await EventsAsync(req.To, req.IncludePlannedPurchases, ct);
        var baseline = await RunAsync(baseQuery, events.Where(e => e.Certainty != Certainty.Hypothetical).ToList(), ct);

        var removed = req.RemoveSourceIds?.ToHashSet() ?? [];
        var scenarioEvents = events.Where(e => !removed.Contains(e.SourceId)).ToList();
        var i = 0;
        foreach (var add in req.AddEvents ?? [])
        {
            MoneyCents.Ensure(add.AmountCents);
            scenarioEvents.Add(new ForecastEvent($"scenario:{i++}", "scenario", add.Date, add.AmountCents, add.Certainty, Guard.Text(add.Description, "Descrição")));
        }
        var scenario = await RunAsync(baseQuery with { Conservative = req.Conservative, IncludeHypothetical = true }, scenarioEvents, ct);
        return new ScenarioPreviewDto(baseline, scenario, scenario.EndBalanceCents - baseline.EndBalanceCents);
    }

    private async Task<ForecastDto> RunAsync(ForecastQuery q, IReadOnlyList<ForecastEvent> events, CancellationToken ct)
    {
        if (q.To < q.From) throw AppException.Invalid("Período inválido.");
        if (q.To.DayNumber - q.From.DayNumber > 366 * 3) throw AppException.Invalid("Horizonte máximo de 36 meses.");
        var today = clock.Today;
        // The forecast starts today from the real balance; the past is history, not projection.
        var from = q.From < today ? today : q.From;
        var to = q.To < from ? from : q.To;
        var cash = await accounts.CashPositionAsync(today, ct);
        var start = q.IncludeRestricted ? cash.RealCashCents : cash.FreeCashCents;
        // Always project from today, so events between today and a future "from" are carried into the window.
        var result = ForecastEngine.Run(start, today, to, events,
            new ForecastOptions(IncludeEstimated: true, q.IncludeHypothetical, q.Conservative));
        var window = result.Days.Where(d => d.Date >= from).ToList();
        var windowStart = from == today ? result.StartBalanceCents : result.Days.Single(d => d.Date == from.AddDays(-1)).EndBalanceCents;
        var lowest = window.MinBy(d => d.EndBalanceCents)!;
        var firstNegative = windowStart < 0 ? from : window.FirstOrDefault(d => d.EndBalanceCents < 0)?.Date;
        var months = window.GroupBy(d => YearMonth.From(d.Date)).Select(g =>
        {
            var amounts = g.SelectMany(d => d.Events).Select(e => e.AmountCents).ToList();
            return new ForecastMonthDto(g.Key.ToString(), amounts.Where(a => a >= 0).Sum(), amounts.Where(a => a < 0).Sum(), g.Last().EndBalanceCents);
        }).ToList();
        return new ForecastDto(
            from, to, today, windowStart, window[^1].EndBalanceCents,
            Math.Min(lowest.EndBalanceCents, windowStart), lowest.EndBalanceCents <= windowStart ? lowest.Date : from,
            firstNegative,
            window.Select(d => new ForecastDayDto(d.Date, d.EndBalanceCents, d.Events.Select(ToDto).ToList())).ToList(),
            months,
            q.IncludeRestricted ? "all-cash" : "free-cash");
    }

    /// <summary>All future (and overdue) cash events up to a date, one per source.</summary>
    public async Task<List<ForecastEvent>> EventsAsync(DateOnly to, bool includePlanned, CancellationToken ct)
    {
        var today = clock.Today;
        var events = new List<ForecastEvent>();
        var cardNames = await db.CreditCards.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        // Real entries dated after today are already recorded but not yet in today's balance.
        var freeCashLedgers = db.Accounts.Where(a => (a.Kind == AccountKind.Checking || a.Kind == AccountKind.Savings
            || a.Kind == AccountKind.Wallet || a.Kind == AccountKind.Benefit) && a.Liquidity == LiquidityScope.Free).Select(a => a.LedgerAccountId);
        var futurePosted = await (from p in db.Postings.AsNoTracking()
                                  join e in db.JournalEntries.AsNoTracking() on p.JournalEntryId equals e.Id
                                  where p.EffectiveDate > today && p.EffectiveDate <= to && freeCashLedgers.Contains(p.LedgerAccountId)
                                  group p by new { e.Id, e.EffectiveDate, e.Description } into g
                                  select new { g.Key.Id, g.Key.EffectiveDate, g.Key.Description, Sum = g.Sum(x => x.AmountCents) }).ToListAsync(ct);
        events.AddRange(futurePosted.Where(f => f.Sum != 0).Select(f =>
            new ForecastEvent($"posted:{f.Id}", "posted", f.EffectiveDate, f.Sum, Certainty.Contracted, f.Description)));

        var open = await db.Statements.AsNoTracking().Where(s => s.DueDate <= to).ToListAsync(ct);
        var totals = await statements.TotalsAsync(open.Select(s => s.Id).ToList(), ct);
        foreach (var s in open)
        {
            var due = totals[s.Id].OpenCents;
            if (due <= 0) continue;
            events.Add(new ForecastEvent($"statement:{s.Id}", "statement", s.DueDate, -due, Certainty.Contracted,
                $"Fatura {cardNames.GetValueOrDefault(s.CardId)} {YearMonth.From(s.Month)}", s.DueDate < today));
        }

        var loanInstallments = await (from i in db.LoanInstallments.AsNoTracking()
                                      join l in db.Loans.AsNoTracking() on i.LoanId equals l.Id
                                      where i.PaidTransactionId == null && i.DueDate <= to
                                      select new { i.Id, i.DueDate, i.AmountCents, i.Number, l.Name }).ToListAsync(ct);
        events.AddRange(loanInstallments.Select(i => new ForecastEvent($"loan:{i.Id}", "loan", i.DueDate, -i.AmountCents,
            Certainty.Contracted, $"{i.Name} — parcela {i.Number}", i.DueDate < today)));

        var occurrences = await (from o in db.Occurrences.AsNoTracking()
                                 join s in db.Schedules.AsNoTracking() on o.ScheduleId equals s.Id
                                 join a in db.Accounts.AsNoTracking() on s.AccountId equals a.Id
                                 where o.Status == OccurrenceStatus.Expected && o.ExpectedOn <= to
                                 select new { o.Id, o.ExpectedOn, o.AmountCents, s.Kind, s.Name, s.IsEstimate, AccountKind = a.Kind, a.Liquidity, AccountId = a.Id })
            .ToListAsync(ct);
        var cardByAccount = await db.CreditCards.AsNoTracking().ToDictionaryAsync(c => c.AccountId, ct);
        foreach (var o in occurrences)
        {
            if (o.AccountKind == AccountKind.CreditCard)
            {
                // A recurring card charge is not debt yet: it becomes an estimated increase of the statement it would fall into.
                var card = cardByAccount[o.AccountId];
                var rules = await cards.RulesAsync(card, ct);
                var cycle = rules.For(rules.StatementMonthFor(o.ExpectedOn));
                events.Add(new ForecastEvent($"occurrence:{o.Id}", "card-recurrence", cycle.DueDate, -o.AmountCents, Certainty.Estimated,
                    $"{o.Name} (cartão {card.Name})", cycle.DueDate < today));
                continue;
            }
            if (o.Liquidity == LiquidityScope.Restricted) continue;
            var signed = o.Kind == ScheduleKind.Income ? o.AmountCents : -o.AmountCents;
            events.Add(new ForecastEvent($"occurrence:{o.Id}", "occurrence", o.ExpectedOn, signed,
                o.IsEstimate ? Certainty.Estimated : Certainty.Contracted,
                o.Name, o.ExpectedOn < today));
        }

        if (includePlanned)
        {
            var planned = await db.CardPurchases.AsNoTracking().Where(p => p.Status == PurchaseStatus.Planned).ToListAsync(ct);
            foreach (var p in planned)
            {
                var card = await db.CreditCards.AsNoTracking().FirstAsync(c => c.Id == p.CardId, ct);
                var rules = await cards.RulesAsync(card, ct);
                var parts = InstallmentSplitter.Split(p.TotalCents, p.InstallmentCount);
                for (var i = 0; i < parts.Count; i++)
                {
                    var cycle = rules.For(YearMonth.From(p.FirstStatementMonth).AddMonths(i));
                    if (cycle.DueDate > to) break;
                    events.Add(new ForecastEvent($"planned:{p.Id}:{i + 1}", "planned-purchase", cycle.DueDate, -parts[i], Certainty.Hypothetical,
                        $"{p.Description} ({i + 1}/{p.InstallmentCount}) — planejada"));
                }
            }
        }
        return events;
    }

    private static ForecastEventDto ToDto(ForecastEvent e) => new(e.SourceId, e.SourceType, e.Date, e.AmountCents, e.Certainty, e.Description, e.Overdue);
}

/// <summary>Adds the "projected deficit" alert from the base forecast (next 90 days).</summary>
public sealed class ForecastAlertSource(ForecastService forecast) : IAlertSource
{
    public async Task<IReadOnlyList<AlertDto>> GetAlertsAsync(DateOnly asOf, CancellationToken ct)
    {
        var result = await forecast.BuildAsync(new ForecastQuery(asOf, asOf.AddDays(90)), ct);
        if (result.FirstNegativeDate is not { } date) return [];
        return
        [
            new AlertDto(AlertCodes.ProjectedDeficit, "Déficit projetado", AlertSeverity.Critical,
                $"O caixa projetado fica negativo em {date:dd/MM/yyyy}; menor saldo {AlertService.Brl(result.LowestBalanceCents)} em {result.LowestBalanceDate:dd/MM}.",
                "/planejamento",
                new Dictionary<string, object?> { ["firstNegativeDate"] = date, ["lowestBalanceCents"] = result.LowestBalanceCents }),
        ];
    }
}
