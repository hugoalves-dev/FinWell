using System.Globalization;

namespace FinWell.Domain.Money;

/// <summary>Parses formatted amounts ("1.234,56", "R$ -0,01", "(10,00)") into exact integer cents.</summary>
public static class MoneyParser
{
    public static long ParsePtBr(string? text) =>
        TryParsePtBr(text, out var cents) ? cents : throw new DomainException($"Valor inválido: '{text}'.");

    public static bool TryParsePtBr(string? text, out long cents) => TryParse(text, ',', out cents);

    /// <summary>Parses with an explicit decimal separator (',' or '.'); the other one is the thousands separator.</summary>
    public static bool TryParse(string? text, char decimalSeparator, out long cents)
    {
        cents = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Replace("R$", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "").Replace(" ", "").Trim();

        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')')) { negative = true; s = s[1..^1]; }
        if (s.StartsWith('-')) { negative = !negative; s = s[1..]; }
        else if (s.StartsWith('+')) s = s[1..];
        if (s.EndsWith('-')) { negative = !negative; s = s[..^1]; }
        if (s.Length == 0) return false;

        var thousands = decimalSeparator == ',' ? '.' : ',';
        var parts = s.Split(decimalSeparator);
        if (parts.Length > 2) return false;

        var intPart = parts[0];
        if (intPart.Contains(thousands))
        {
            var groups = intPart.Split(thousands);
            if (groups[0].Length is 0 or > 3 || groups.Skip(1).Any(g => g.Length != 3)) return false;
            intPart = string.Concat(groups);
        }
        var frac = parts.Length == 2 ? parts[1] : "";
        if (intPart.Length == 0 || frac.Length > 2) return false;
        if (!intPart.All(char.IsAsciiDigit) || !frac.All(char.IsAsciiDigit)) return false;

        if (!long.TryParse(intPart, NumberStyles.None, CultureInfo.InvariantCulture, out var whole)) return false;
        try
        {
            var value = checked(whole * 100 + (frac.Length == 0 ? 0 : long.Parse(frac.PadRight(2, '0'), CultureInfo.InvariantCulture)));
            if (value > MoneyCents.MaxSafe) return false;
            cents = negative ? -value : value;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
