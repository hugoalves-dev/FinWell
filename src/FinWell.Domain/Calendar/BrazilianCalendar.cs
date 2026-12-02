namespace FinWell.Domain.Calendar;

public enum CalendarKind { Banking, Labor }

public enum ShiftPolicy { None, Previous, Next }

public static class BrazilianCalendar
{
    /// <summary>National holidays. Carnival and Corpus Christi are bank holidays, not labor holidays.</summary>
    public static IEnumerable<DateOnly> NationalHolidays(int year, CalendarKind kind)
    {
        yield return new DateOnly(year, 1, 1);
        yield return new DateOnly(year, 4, 21);
        yield return new DateOnly(year, 5, 1);
        yield return new DateOnly(year, 9, 7);
        yield return new DateOnly(year, 10, 12);
        yield return new DateOnly(year, 11, 2);
        yield return new DateOnly(year, 11, 15);
        if (year >= 2024) yield return new DateOnly(year, 11, 20);
        yield return new DateOnly(year, 12, 25);

        var easter = Easter(year);
        yield return easter.AddDays(-2);
        if (kind == CalendarKind.Banking)
        {
            yield return easter.AddDays(-48);
            yield return easter.AddDays(-47);
            yield return easter.AddDays(60);
        }
    }

    /// <summary>Holidays for every year touched by [from, to].</summary>
    public static HashSet<DateOnly> NationalHolidays(DateOnly from, DateOnly to, CalendarKind kind)
    {
        var set = new HashSet<DateOnly>();
        for (var y = from.Year; y <= to.Year; y++) set.UnionWith(NationalHolidays(y, kind));
        return set;
    }

    /// <summary>Gregorian Easter Sunday (anonymous algorithm).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    public static bool IsBusinessDay(DateOnly date, IReadOnlySet<DateOnly> holidays, bool saturdayIsBusinessDay = false)
    {
        if (date.DayOfWeek == DayOfWeek.Sunday) return false;
        if (date.DayOfWeek == DayOfWeek.Saturday && !saturdayIsBusinessDay) return false;
        return !holidays.Contains(date);
    }

    public static DateOnly Shift(DateOnly date, ShiftPolicy policy, IReadOnlySet<DateOnly> holidays, bool saturdayIsBusinessDay = false)
    {
        if (policy == ShiftPolicy.None) return date;
        var step = policy == ShiftPolicy.Next ? 1 : -1;
        while (!IsBusinessDay(date, holidays, saturdayIsBusinessDay)) date = date.AddDays(step);
        return date;
    }

    /// <summary>The n-th business day (1-based) of a month.</summary>
    public static DateOnly NthBusinessDay(YearMonth month, int n, IReadOnlySet<DateOnly> holidays, bool saturdayIsBusinessDay = false)
    {
        if (n < 1) throw new DomainException("Business day index must be positive.");
        var date = month.FirstDay;
        var count = 0;
        while (true)
        {
            if (IsBusinessDay(date, holidays, saturdayIsBusinessDay) && ++count == n) return date;
            date = date.AddDays(1);
            if (date.Month != month.Month) throw new DomainException($"Month {month} has fewer than {n} business days.");
        }
    }
}
