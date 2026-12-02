namespace FinWell.Domain.Forecast;

/// <summary>How sure we are that an event will happen.</summary>
public enum Certainty { Contracted, Estimated, Hypothetical }

/// <summary>A single future cash movement. Each source appears exactly once in a forecast.</summary>
public sealed record ForecastEvent(
    string SourceId,
    string SourceType,
    DateOnly Date,
    long AmountCents,
    Certainty Certainty,
    string Description,
    bool Overdue = false);

public sealed record ForecastOptions(bool IncludeEstimated, bool IncludeHypothetical, bool ExcludeUncertainIncome)
{
    public static ForecastOptions Default { get; } = new(true, false, false);
}

public sealed record ForecastDay(DateOnly Date, long EndBalanceCents, IReadOnlyList<ForecastEvent> Events);

public sealed record ForecastMonth(YearMonth Month, long InflowCents, long OutflowCents, long EndBalanceCents);

public sealed record ForecastResult(
    long StartBalanceCents,
    long EndBalanceCents,
    long LowestBalanceCents,
    DateOnly LowestBalanceDate,
    DateOnly? FirstNegativeDate,
    IReadOnlyList<ForecastDay> Days,
    IReadOnlyList<ForecastMonth> Months);

public static class ForecastEngine
{
    public static bool IsIncluded(ForecastEvent e, ForecastOptions options) => e.Certainty switch
    {
        Certainty.Hypothetical => options.IncludeHypothetical,
        Certainty.Estimated => options.IncludeEstimated && !(options.ExcludeUncertainIncome && e.AmountCents > 0),
        _ => true,
    };

    public static ForecastResult Run(long startCashCents, DateOnly from, DateOnly to, IEnumerable<ForecastEvent> events, ForecastOptions options)
    {
        if (to < from) throw new DomainException("Forecast end must not be before start.");
        if (to.DayNumber - from.DayNumber > 366 * 5) throw new DomainException("Forecast horizon is limited to 5 years.");

        var seen = new HashSet<string>();
        var byDay = new Dictionary<DateOnly, List<ForecastEvent>>();
        foreach (var e in events)
        {
            if (!seen.Add(e.SourceId)) throw new DomainException($"Duplicate forecast source '{e.SourceId}'.");
            if (!IsIncluded(e, options) || e.Date > to) continue;
            if (e.Date < from && !e.Overdue) continue;
            var date = e.Date < from ? from : e.Date;
            if (!byDay.TryGetValue(date, out var list)) byDay[date] = list = [];
            list.Add(e);
        }

        var days = new List<ForecastDay>();
        var months = new List<ForecastMonth>();
        long balance = startCashCents, lowest = startCashCents, inflow = 0, outflow = 0;
        var lowestDate = from;
        DateOnly? firstNegative = startCashCents < 0 ? from : null;

        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var todays = byDay.TryGetValue(d, out var list) ? list : [];
            foreach (var e in todays)
            {
                balance = checked(balance + e.AmountCents);
                if (e.AmountCents >= 0) inflow += e.AmountCents; else outflow += e.AmountCents;
            }
            days.Add(new ForecastDay(d, balance, todays));
            if (balance < lowest) { lowest = balance; lowestDate = d; }
            if (balance < 0 && firstNegative is null) firstNegative = d;

            if (d == to || d.AddDays(1).Month != d.Month)
            {
                months.Add(new ForecastMonth(YearMonth.From(d), inflow, outflow, balance));
                inflow = outflow = 0;
            }
        }

        return new ForecastResult(startCashCents, balance, lowest, lowestDate, firstNegative, days, months);
    }
}
