using FinWell.Domain.Calendar;

namespace FinWell.Domain.Schedules;

public enum Frequency { Daily, Weekly, Monthly, Yearly }

/// <summary>An occurrence of a rule: Key is the nominal date (stable identity), Date is the effective date.</summary>
public readonly record struct RecurrenceDate(DateOnly Key, DateOnly Date);

/// <summary>
/// Recurrence rule (FR-05). Monthly rules use either a fixed day (clamped to the month length)
/// or the n-th business day (key = first day of the month). SaturdayIsBusinessDay supports
/// labor calendars that count Saturdays.
/// </summary>
public sealed record RecurrenceRule(
    Frequency Frequency,
    int Interval,
    DateOnly Start,
    DateOnly? End,
    int? DayOfMonth,
    int? NthBusinessDay,
    ShiftPolicy Shift,
    bool SaturdayIsBusinessDay = false)
{
    public void Validate()
    {
        if (Interval is < 1 or > 366) throw new DomainException("Interval must be between 1 and 366.");
        if (End is { } end && end < Start) throw new DomainException("End date must not be before start date.");
        if (DayOfMonth is < 1 or > 31) throw new DomainException("Day of month must be between 1 and 31.");
        if (NthBusinessDay is < 1 or > 23) throw new DomainException("Business day index must be between 1 and 23.");
        if (NthBusinessDay is not null && Frequency != Frequency.Monthly)
            throw new DomainException("N-th business day is only valid for monthly rules.");
    }

    public IEnumerable<RecurrenceDate> Occurrences(DateOnly from, DateOnly to, IReadOnlySet<DateOnly> holidays)
    {
        Validate();
        var last = End is { } end && end < to ? end : to;
        foreach (var occurrence in Nominal(last.AddDays(7), holidays))
        {
            if (occurrence.Key < Start || occurrence.Key > last) continue;
            if (occurrence.Date < from || occurrence.Date > to) continue;
            yield return occurrence;
        }
    }

    private IEnumerable<RecurrenceDate> Nominal(DateOnly until, IReadOnlySet<DateOnly> holidays)
    {
        RecurrenceDate Shifted(DateOnly key) =>
            new(key, BrazilianCalendar.Shift(key, Shift, holidays, SaturdayIsBusinessDay));

        switch (Frequency)
        {
            case Frequency.Daily:
            case Frequency.Weekly:
                var step = Frequency == Frequency.Daily ? Interval : Interval * 7;
                for (var d = Start; d <= until; d = d.AddDays(step)) yield return Shifted(d);
                break;
            case Frequency.Monthly:
                for (var m = YearMonth.From(Start); m.FirstDay <= until; m = m.AddMonths(Interval))
                {
                    yield return NthBusinessDay is { } n
                        ? new RecurrenceDate(m.FirstDay, BrazilianCalendar.NthBusinessDay(m, n, holidays, SaturdayIsBusinessDay))
                        : Shifted(m.DayClamped(DayOfMonth ?? Start.Day));
                }
                break;
            case Frequency.Yearly:
                for (var y = Start.Year; y <= until.Year; y += Interval)
                    yield return Shifted(new YearMonth(y, Start.Month).DayClamped(DayOfMonth ?? Start.Day));
                break;
        }
    }
}
