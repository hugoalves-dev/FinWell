using System.Globalization;

namespace FinWell.Domain;

/// <summary>A calendar month, used for budget competence and statement identity.</summary>
public readonly record struct YearMonth : IComparable<YearMonth>
{
    public YearMonth(int year, int month)
    {
        if (year is < 1900 or > 9999 || month is < 1 or > 12)
            throw new DomainException($"Invalid year/month {year}-{month}.");
        Year = year;
        Month = month;
    }

    public int Year { get; }
    public int Month { get; }

    public static YearMonth From(DateOnly date) => new(date.Year, date.Month);

    public YearMonth AddMonths(int months)
    {
        var index = Year * 12 + (Month - 1) + months;
        return new YearMonth(index / 12, index % 12 + 1);
    }

    public int DaysInMonth => DateTime.DaysInMonth(Year, Month);

    public DateOnly FirstDay => new(Year, Month, 1);

    public DateOnly LastDay => new(Year, Month, DaysInMonth);

    /// <summary>Returns the given day in this month, clamped to the last valid day.</summary>
    public DateOnly DayClamped(int day) => new(Year, Month, Math.Min(day, DaysInMonth));

    public static YearMonth Parse(string value)
    {
        if (!DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new DomainException($"Invalid month '{value}', expected yyyy-MM.");
        return From(d);
    }

    public static bool TryParse(string? value, out YearMonth result)
    {
        result = default;
        if (value is null) return false;
        try { result = Parse(value); return true; } catch (DomainException) { return false; }
    }

    public int CompareTo(YearMonth other) => (Year * 12 + Month).CompareTo(other.Year * 12 + other.Month);

    public static bool operator <(YearMonth a, YearMonth b) => a.CompareTo(b) < 0;
    public static bool operator >(YearMonth a, YearMonth b) => a.CompareTo(b) > 0;
    public static bool operator <=(YearMonth a, YearMonth b) => a.CompareTo(b) <= 0;
    public static bool operator >=(YearMonth a, YearMonth b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Year:D4}-{Month:D2}";
}
