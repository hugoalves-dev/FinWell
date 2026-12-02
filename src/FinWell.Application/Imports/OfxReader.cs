using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using FinWell.Application.Common;
using FinWell.Domain.Money;

namespace FinWell.Application.Imports;

public sealed record OfxTransaction(int Index, DateOnly Date, long AmountCents, string FitId, string Description, string Type);

/// <summary>
/// Reads bank and credit card statements in OFX 1.x (SGML, leaf tags without closing tags) and OFX 2.x (XML).
/// Amounts follow the OFX convention (debits negative), so no sign inversion is needed.
/// </summary>
public static partial class OfxReader
{
    public static bool LooksLikeOfx(string? content) =>
        content is not null && (content.TrimStart().StartsWith("OFXHEADER", StringComparison.OrdinalIgnoreCase)
            || content.Contains("<OFX>", StringComparison.OrdinalIgnoreCase) || content.Contains("<?OFX", StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<OfxTransaction> Parse(string content)
    {
        var result = new List<OfxTransaction>();
        var index = 0;
        foreach (Match block in TransactionBlock().Matches(content))
        {
            index++;
            var body = block.Groups[1].Value;
            var posted = Leaf(body, "DTPOSTED");
            var amount = Leaf(body, "TRNAMT");
            if (posted is null || posted.Length < 8 || !DateOnly.TryParseExact(posted[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw AppException.Invalid($"OFX: data inválida na transação {index}.");
            // Some Brazilian banks write the amount with a decimal comma.
            var separator = amount is not null && amount.Contains(',') && !amount.Contains('.') ? ',' : '.';
            if (amount is null || !MoneyParser.TryParse(amount, separator, out var cents))
                throw AppException.Invalid($"OFX: valor inválido na transação {index}.");
            var memo = Leaf(body, "MEMO");
            var name = Leaf(body, "NAME");
            var description = !string.IsNullOrWhiteSpace(memo) ? memo : name ?? "";
            result.Add(new OfxTransaction(index, date, cents, Leaf(body, "FITID") ?? "", description, Leaf(body, "TRNTYPE") ?? ""));
        }
        return result;
    }

    /// <summary>Value of a leaf element: the text after &lt;TAG&gt; up to the next tag (works for SGML and XML).</summary>
    private static string? Leaf(string body, string tag)
    {
        var match = Regex.Match(body, $@"<{tag}>([^<\r\n]*)", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var value = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
        return value.Length == 0 ? null : value;
    }

    [GeneratedRegex(@"<STMTTRN>(.*?)</STMTTRN>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TransactionBlock();
}
