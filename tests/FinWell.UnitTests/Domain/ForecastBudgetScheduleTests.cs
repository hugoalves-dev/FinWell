using FinWell.Domain;
using FinWell.Domain.Budget;
using FinWell.Domain.Calendar;
using FinWell.Domain.Forecast;
using FinWell.Domain.Schedules;

namespace FinWell.UnitTests.Domain;

public class ForecastBudgetScheduleTests
{
    private static readonly DateOnly Jan1 = new(2027, 1, 1);
    private static readonly DateOnly Jan31 = new(2027, 1, 31);
    private static readonly ForecastOptions Base = new(IncludeEstimated: true, IncludeHypothetical: false, ExcludeUncertainIncome: false);

    private static ForecastEvent Ev(string id, int day, long cents, Certainty c = Certainty.Contracted, bool overdue = false, int month = 1, int year = 2027) =>
        new(id, "test", new DateOnly(year, month, day), cents, c, id, overdue);

    [Fact]
    public void SpecExample_EndsAt543()
    {
        var result = ForecastEngine.Run(0, Jan1, Jan31,
        [
            Ev("salary", 5, 300000, Certainty.Estimated),
            Ev("statement", 10, -120000),
            Ev("loan", 15, -75700),
            Ev("expenses", 20, -50000),
        ], Base);

        Assert.Equal(54300, result.EndBalanceCents);
        Assert.Null(result.FirstNegativeDate);
        Assert.Equal(31, result.Days.Count);
        var month = Assert.Single(result.Months);
        Assert.Equal(300000, month.InflowCents);
        Assert.Equal(-245700, month.OutflowCents);
    }

    [Fact]
    public void ObligationBeforeSalary_FlagsFirstNegativeDate()
    {
        var result = ForecastEngine.Run(0, Jan1, Jan31,
            [Ev("salary", 5, 300000, Certainty.Estimated), Ev("statement", 1, -120000)], Base);
        Assert.Equal(Jan1, result.FirstNegativeDate);
        Assert.Equal(-120000, result.LowestBalanceCents);
    }

    [Fact]
    public void Conservative_ExcludesUncertainIncome()
    {
        var result = ForecastEngine.Run(1000, Jan1, Jan31,
            [Ev("salary", 5, 300000, Certainty.Estimated), Ev("bill", 6, -500, Certainty.Estimated)],
            Base with { ExcludeUncertainIncome = true });
        Assert.Equal(500, result.EndBalanceCents);
    }

    [Fact]
    public void Hypothetical_OnlyWhenEnabled()
    {
        ForecastEvent[] events = [Ev("tv", 3, -100000, Certainty.Hypothetical)];
        Assert.Equal(0, ForecastEngine.Run(0, Jan1, Jan31, events, Base).EndBalanceCents);
        Assert.Equal(-100000, ForecastEngine.Run(0, Jan1, Jan31, events, Base with { IncludeHypothetical = true }).EndBalanceCents);
    }

    [Fact]
    public void OverdueEvent_FromPastMonth_AppearsOnStartDay()
    {
        var result = ForecastEngine.Run(0, Jan1, Jan31,
            [Ev("late", 10, -5000, overdue: true, month: 12, year: 2026)], Base);
        var day = result.Days[0];
        Assert.Equal(Jan1, day.Date);
        Assert.Single(day.Events);
        Assert.Equal(-5000, day.EndBalanceCents);
    }

    [Fact]
    public void DuplicateSourceId_Throws()
    {
        Assert.Throws<DomainException>(() =>
            ForecastEngine.Run(0, Jan1, Jan31, [Ev("x", 2, -1), Ev("x", 3, -1)], Base));
    }

    [Fact]
    public void Rollover_NegativeNotCarriedByDefault()
    {
        Assert.Equal(0, BudgetMath.Rollover(-3000, allowNegative: false));
        Assert.Equal(-3000, BudgetMath.Rollover(-3000, allowNegative: true));
        Assert.Equal(2500, BudgetMath.Rollover(2500, allowNegative: false));
    }

    [Fact]
    public void FifthBusinessDay_Jan2027()
    {
        var holidays = BrazilianCalendar.NationalHolidays(2027, CalendarKind.Labor).ToHashSet();
        var rule = new RecurrenceRule(Frequency.Monthly, 1, new DateOnly(2027, 1, 1), null, null, 5, ShiftPolicy.None);
        Assert.Equal(new DateOnly(2027, 1, 8), rule.Occurrences(Jan1, Jan31, holidays).Single().Date);
        var withSaturday = rule with { SaturdayIsBusinessDay = true };
        Assert.Equal(new DateOnly(2027, 1, 7), withSaturday.Occurrences(Jan1, Jan31, holidays).Single().Date);
    }

    [Fact]
    public void MonthlyDay31_ClampsInFebruary_AndKeyIsStable()
    {
        var rule = new RecurrenceRule(Frequency.Monthly, 1, new DateOnly(2027, 1, 31), null, 31, null, ShiftPolicy.None);
        var dates = rule.Occurrences(Jan1, new DateOnly(2027, 3, 31), new HashSet<DateOnly>()).ToList();
        Assert.Equal([new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31)], dates.Select(d => d.Date));
        Assert.Equal(dates.Select(d => d.Key).Distinct().Count(), dates.Count);
    }

    [Fact]
    public void ShiftedOccurrence_KeepsNominalKey()
    {
        // 2027-05-01 is a Saturday and a holiday: shifted to Monday 2027-05-03.
        var holidays = BrazilianCalendar.NationalHolidays(2027, CalendarKind.Labor).ToHashSet();
        var rule = new RecurrenceRule(Frequency.Monthly, 1, new DateOnly(2027, 5, 1), null, 1, null, ShiftPolicy.Next);
        var occ = rule.Occurrences(new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 31), holidays).Single();
        Assert.Equal(new DateOnly(2027, 5, 1), occ.Key);
        Assert.Equal(new DateOnly(2027, 5, 3), occ.Date);
    }

    [Fact]
    public void WeeklyAndEndDate_Respected()
    {
        var rule = new RecurrenceRule(Frequency.Weekly, 2, new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 31), null, null, ShiftPolicy.None);
        var dates = rule.Occurrences(Jan1, new DateOnly(2027, 3, 1), new HashSet<DateOnly>()).Select(o => o.Date).ToList();
        Assert.Equal([new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 18)], dates);
    }
}
