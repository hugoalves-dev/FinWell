using FinWell.Domain;
using FinWell.Domain.Calendar;
using FinWell.Domain.Cards;

namespace FinWell.UnitTests.Domain;

public class CardCycleTests
{
    private static readonly HashSet<DateOnly> NoHolidays = [];

    private static CardCycleRules Rules(int closing, int due, ShiftPolicy shift = ShiftPolicy.None) =>
        new(closing, due, shift, NoHolidays);

    [Fact]
    public void PurchaseBeforeClosing_SameMonthStatement()
    {
        Assert.Equal(new YearMonth(2026, 12), Rules(3, 10).StatementMonthFor(new DateOnly(2026, 12, 2)));
    }

    [Fact]
    public void PurchaseOnClosingDay_GoesToNextStatement()
    {
        Assert.Equal(new YearMonth(2027, 1), Rules(3, 10).StatementMonthFor(new DateOnly(2026, 12, 3)));
    }

    [Fact]
    public void ClosingAfterDue_ClosesPreviousMonth()
    {
        var r = Rules(25, 5);
        Assert.Equal(new YearMonth(2027, 1), r.StatementMonthFor(new DateOnly(2026, 12, 20)));
        Assert.Equal(new YearMonth(2027, 2), r.StatementMonthFor(new DateOnly(2026, 12, 25)));
        var cycle = r.For(new YearMonth(2027, 1));
        Assert.Equal(new DateOnly(2026, 12, 25), cycle.ClosingDate);
        Assert.Equal(new DateOnly(2027, 1, 5), cycle.DueDate);
        Assert.Equal(new DateOnly(2026, 11, 25), cycle.PeriodStart);
    }

    [Fact]
    public void InexistentDay_UsesLastValidDay()
    {
        var cycle = Rules(31, 10).For(new YearMonth(2027, 3));
        Assert.Equal(new DateOnly(2027, 2, 28), cycle.ClosingDate);
        Assert.Equal(new DateOnly(2027, 3, 10), cycle.DueDate);
        Assert.Equal(new DateOnly(2027, 3, 31), Rules(30, 31).For(new YearMonth(2027, 3)).DueDate);
        Assert.Equal(new DateOnly(2027, 2, 28), Rules(29, 30).For(new YearMonth(2027, 2)).DueDate);
    }

    [Fact]
    public void DueDateOnHoliday_ShiftsToNextBusinessDay()
    {
        var r = new CardCycleRules(18, 25, ShiftPolicy.Next, BrazilianCalendar.NationalHolidays(2026, CalendarKind.Banking).ToHashSet());
        Assert.Equal(new DateOnly(2026, 12, 28), r.For(new YearMonth(2026, 12)).DueDate);
    }

    [Fact]
    public void InvalidDays_Throw()
    {
        Assert.Throws<DomainException>(() => Rules(0, 10));
        Assert.Throws<DomainException>(() => Rules(5, 32));
    }

    [Fact]
    public void Holidays2027_IncludeGoodFriday_CarnivalOnlyBanking()
    {
        var banking = BrazilianCalendar.NationalHolidays(2027, CalendarKind.Banking).ToHashSet();
        var labor = BrazilianCalendar.NationalHolidays(2027, CalendarKind.Labor).ToHashSet();
        Assert.Contains(new DateOnly(2027, 3, 26), banking);
        Assert.Contains(new DateOnly(2027, 3, 26), labor);
        Assert.Contains(new DateOnly(2027, 2, 8), banking);
        Assert.DoesNotContain(new DateOnly(2027, 2, 8), labor);
        Assert.Contains(new DateOnly(2027, 11, 20), labor);
    }

    [Fact]
    public void YearMonth_ParseAndAdd()
    {
        var m = YearMonth.Parse("2026-12");
        Assert.Equal(new YearMonth(2027, 2), m.AddMonths(2));
        Assert.Equal("2026-12", m.ToString());
        Assert.Throws<DomainException>(() => YearMonth.Parse("2026-13"));
    }
}
