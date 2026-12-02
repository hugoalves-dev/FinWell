using System.Globalization;
using System.Text;
using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Export;

/// <summary>
/// Documented full export (format "finwell-export/v1", see docs/export-format.md). Amounts are integer cents,
/// dates ISO-8601; the ledger is included so balances can be rebuilt independently.
/// </summary>
public sealed class ExportService(IFinWellDb db, AuditService audit, IClock clock)
{
    public const string Format = "finwell-export/v1";

    public async Task<Dictionary<string, object?>> ExportAsync(CancellationToken ct = default)
    {
        audit.Record("export.full", "Workspace", null);
        await db.SaveChangesAsync(ct);
        return new Dictionary<string, object?>
        {
            ["format"] = Format,
            ["exportedAt"] = clock.UtcNow,
            ["currency"] = "BRL",
            ["ledgerAccounts"] = await db.LedgerAccounts.AsNoTracking().ToListAsync(ct),
            ["journalEntries"] = await db.JournalEntries.AsNoTracking().Include(e => e.Postings).OrderBy(e => e.EffectiveDate).ToListAsync(ct),
            ["accounts"] = await db.Accounts.AsNoTracking().ToListAsync(ct),
            ["categories"] = await db.Categories.AsNoTracking().ToListAsync(ct),
            ["transactions"] = await db.Transactions.AsNoTracking().Include(t => t.Splits).OrderBy(t => t.PostedOn).ToListAsync(ct),
            ["creditCards"] = await db.CreditCards.AsNoTracking().ToListAsync(ct),
            ["cardPurchases"] = await db.CardPurchases.AsNoTracking().Include(p => p.Installments).ToListAsync(ct),
            ["statements"] = await db.Statements.AsNoTracking().ToListAsync(ct),
            ["statementPayments"] = await db.StatementPayments.AsNoTracking().ToListAsync(ct),
            ["statementAdjustments"] = await db.StatementAdjustments.AsNoTracking().ToListAsync(ct),
            ["budgetMonths"] = await db.BudgetMonths.AsNoTracking().ToListAsync(ct),
            ["budgetLines"] = await db.BudgetLines.AsNoTracking().ToListAsync(ct),
            ["reservationBuckets"] = await db.ReservationBuckets.AsNoTracking().ToListAsync(ct),
            ["reservationMovements"] = await db.ReservationMovements.AsNoTracking().ToListAsync(ct),
            ["schedules"] = await db.Schedules.AsNoTracking().ToListAsync(ct),
            ["occurrences"] = await db.Occurrences.AsNoTracking().ToListAsync(ct),
            ["loans"] = await db.Loans.AsNoTracking().Include(l => l.Installments).ToListAsync(ct),
            ["goals"] = await db.Goals.AsNoTracking().ToListAsync(ct),
            ["holidays"] = await db.Holidays.AsNoTracking().ToListAsync(ct),
        };
    }

    public async Task<string> TransactionsCsvAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var rows = await db.Transactions.AsNoTracking().Include(t => t.Splits).OrderBy(t => t.PostedOn).ToListAsync(ct);
        var sb = new StringBuilder("data;competencia;conta;contrapartida;tipo;situacao;descricao;categoria;valor\n");
        foreach (var t in rows)
        {
            var category = string.Join(" | ", t.Splits.Select(s => categories.GetValueOrDefault(s.CategoryId)));
            sb.Append(CultureInfo.InvariantCulture, $"{t.PostedOn:yyyy-MM-dd};{t.CompetenceMonth:yyyy-MM};{Csv(accounts.GetValueOrDefault(t.AccountId))};")
              .Append(CultureInfo.InvariantCulture, $"{Csv(t.CounterAccountId is { } c ? accounts.GetValueOrDefault(c) : "")};{t.Kind};{t.Status};{Csv(t.Description)};{Csv(category)};")
              .Append((t.AmountCents / 100m).ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"))).Append('\n');
        }
        audit.Record("export.transactions_csv", "Workspace", null, new { rows = rows.Count });
        await db.SaveChangesAsync(ct);
        return sb.ToString();
    }

    /// <summary>Quotes values and neutralizes spreadsheet formula injection.</summary>
    private static string Csv(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}
