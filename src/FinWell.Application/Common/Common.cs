using FinWell.Domain;

namespace FinWell.Application.Common;

/// <summary>Expected business failure mapped to an HTTP problem response.</summary>
public class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static AppException NotFound(string what) => new(404, "not_found", $"{what} não encontrado(a).");
    public static AppException Invalid(string message) => new(422, "validation", message);
    public static AppException Conflict(string message) => new(409, "conflict", message);
}

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, int PageNumber, int PageSize);

public static class Guard
{
    public static long Positive(long cents, string field)
    {
        if (cents <= 0) throw AppException.Invalid($"{field} deve ser maior que zero.");
        Domain.Money.MoneyCents.Ensure(cents);
        return cents;
    }

    public static string Text(string? value, string field, int max = 200)
    {
        if (string.IsNullOrWhiteSpace(value)) throw AppException.Invalid($"{field} é obrigatório.");
        var trimmed = value.Trim();
        if (trimmed.Length > max) throw AppException.Invalid($"{field} excede {max} caracteres.");
        return trimmed;
    }

    public static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    public static DateOnly ToDate(this YearMonth m) => m.FirstDay;

    public static YearMonth ToMonth(this DateOnly d) => YearMonth.From(d);
}
