using FinWell.Domain.Calendar;

namespace FinWell.Domain.Cards;

public readonly record struct StatementCycle(YearMonth Month, DateOnly PeriodStart, DateOnly ClosingDate, DateOnly DueDate);

/// <summary>
/// Brazilian credit card billing rules. A statement is identified by the month of its due date.
/// Closing happens in the due month when closingDay &lt; dueDay, otherwise in the previous month.
/// Purchases dated on or after the closing date belong to the next statement.
/// Days that do not exist in a month use the last valid day.
/// </summary>
public sealed class CardCycleRules
{
    private readonly IReadOnlySet<DateOnly> _holidays;

    public CardCycleRules(int closingDay, int dueDay, ShiftPolicy dueShift, IReadOnlySet<DateOnly> holidays)
    {
        if (closingDay is < 1 or > 31 || dueDay is < 1 or > 31)
            throw new DomainException("Closing and due days must be between 1 and 31.");
        ClosingDay = closingDay;
        DueDay = dueDay;
        DueShift = dueShift;
        _holidays = holidays;
    }

    public int ClosingDay { get; }
    public int DueDay { get; }
    public ShiftPolicy DueShift { get; }

    public DateOnly ClosingDateFor(YearMonth statementMonth) =>
        (ClosingDay < DueDay ? statementMonth : statementMonth.AddMonths(-1)).DayClamped(ClosingDay);

    public StatementCycle For(YearMonth statementMonth)
    {
        var closing = ClosingDateFor(statementMonth);
        var due = BrazilianCalendar.Shift(statementMonth.DayClamped(DueDay), DueShift, _holidays);
        var start = ClosingDateFor(statementMonth.AddMonths(-1));
        return new StatementCycle(statementMonth, start, closing, due);
    }

    public YearMonth StatementMonthFor(DateOnly purchaseDate)
    {
        var candidate = YearMonth.From(purchaseDate).AddMonths(-1);
        while (purchaseDate >= ClosingDateFor(candidate)) candidate = candidate.AddMonths(1);
        return candidate;
    }
}
