using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain.Money;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Imports;

/// <summary>Column references accept a header name or a zero-based index ("0", "1", ...).</summary>
public sealed record CsvMapping(
    string Delimiter = ";",
    bool HasHeader = true,
    string DateColumn = "0",
    string DateFormat = "dd/MM/yyyy",
    string DescriptionColumn = "1",
    string? AmountColumn = "2",
    string? DebitColumn = null,
    string? CreditColumn = null,
    string DecimalSeparator = ",",
    bool InvertSign = false,
    string? ExternalIdColumn = null);

/// <summary>StatementMonth (yyyy-MM) is required for credit card bills: it is the bill the file belongs to.</summary>
/// <summary>
/// Content is the file text (CSV or OFX, detected automatically); CsvText is kept for compatibility.
/// StatementMonth (yyyy-MM) is required for credit card bills: it is the bill the file belongs to.
/// </summary>
public sealed record PreviewImportRequest(
    Guid AccountId, string? CsvText = null, CsvMapping? Mapping = null, string? Preset = null, string? FileName = null,
    string? StatementMonth = null, string? Content = null);

public sealed record ImportRowDto(
    int Line, DateOnly? Date, string Description, long AmountCents, string ExternalId, bool AlreadyImported, string? Error,
    int? InstallmentNumber = null, int? InstallmentCount = null);

public sealed record ImportPreviewDto(Guid Id, Guid AccountId, string Format, string? StatementMonth, string? FileName, IReadOnlyList<string> Headers, IReadOnlyList<ImportRowDto> Rows, int NewCount, int DuplicateCount, int ErrorCount);

public sealed record ImportResultDto(Guid Id, int RowCount, int NewCount);

/// <summary>
/// Statement file import (CSV or OFX) with preview. Each row gets a stable external id (account, date, amount, normalized description and
/// its occurrence index among identical rows), so re-importing the same file never duplicates confirmed rows.
/// Imported rows only enter the ledger after review (reconciliation).
/// </summary>
public sealed partial class CsvImportService(IFinWellDb db, AuditService audit)
{
    public const string Source = "csv";
    private const int MaxRows = 20_000;

    public static CsvMapping Preset(string? name) => name?.ToLowerInvariant() switch
    {
        "actual" => new CsvMapping(",", true, "Date", "yyyy-MM-dd", "Payee", "Amount", DecimalSeparator: "."),
        // Nubank account statement: Data,Valor,Identificador,Descrição (Identificador is a stable transaction id).
        "nubank" => new CsvMapping(",", true, "Data", "dd/MM/yyyy", "Descrição", "Valor", DecimalSeparator: ".", ExternalIdColumn: "Identificador"),
        // Nubank credit card bill: date,title,amount — purchases are positive, payments/credits negative.
        "nubank-card" => new CsvMapping(",", true, "date", "yyyy-MM-dd", "title", "amount", DecimalSeparator: ".", InvertSign: true),
        _ => throw AppException.Invalid($"Modelo de importação desconhecido: {name}."),
    };

    public async Task<ImportPreviewDto> PreviewAsync(PreviewImportRequest req, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.AccountId, ct) ?? throw AppException.NotFound("Conta");
        Domain.YearMonth? statementMonth = null;
        if (account.Kind == AccountKind.CreditCard)
        {
            if (!Domain.YearMonth.TryParse(req.StatementMonth, out var m))
                throw AppException.Invalid("Informe o mês da fatura do arquivo (statementMonth, yyyy-MM).");
            statementMonth = m;
        }
        var content = req.Content ?? req.CsvText ?? "";
        var isOfx = OfxReader.LooksLikeOfx(content);
        var (parsed, headers) = isOfx ? ParseOfx(content) : ParseCsv(content, req.Preset is not null ? Preset(req.Preset) : req.Mapping ?? new CsvMapping());
        if (parsed.Count > MaxRows) throw AppException.Invalid($"Limite de {MaxRows} linhas por importação.");

        var existing = (await db.ExternalRecords.AsNoTracking().Where(r => r.AccountId == account.Id && r.Source == Source)
            .Select(r => r.ExternalId).ToListAsync(ct)).ToHashSet();
        // Card records imported before the identity included the bill month (account + provider id only): they still
        // count as already imported, but only for the bill they came from.
        var legacyThisBill = statementMonth is { } bill
            ? (await (from r in db.ExternalRecords.AsNoTracking()
                      join b in db.ImportBatches.AsNoTracking() on r.ImportBatchId equals b.Id
                      where r.AccountId == account.Id && r.Source == Source && b.StatementMonth == bill.FirstDay
                      select r.ExternalId).ToListAsync(ct)).ToHashSet()
            : [];
        var occurrences = new Dictionary<string, int>();
        var providerOccurrences = new Dictionary<string, int>();
        var rows = new List<ImportRowDto>();
        foreach (var p in parsed)
        {
            if (p.Error is not null || p.Date is not { } date || p.Cents is not { } cents)
            {
                rows.Add(new ImportRowDto(p.Line, p.Date, p.Description, 0, "", false, p.Error ?? "Linha inválida"));
                continue;
            }
            var key = $"{date:yyyy-MM-dd}|{cents}|{Normalize(p.Description)}";
            var index = occurrences.GetValueOrDefault(key);
            occurrences[key] = index + 1;
            var externalId = p.ProviderId.Length > 0 ? ProviderExternalId(account.Id, p.ProviderId, statementMonth, providerOccurrences)
                : Hash($"{account.Id}|{key}|{index}");
            if (statementMonth is not null && p.ProviderId.Length > 0 && providerOccurrences[p.ProviderId] == 1
                && legacyThisBill.Contains(Hash($"{account.Id}|id|{p.ProviderId}")))
                externalId = Hash($"{account.Id}|id|{p.ProviderId}");
            var parcel = InstallmentPattern().Match(p.Description);
            rows.Add(new ImportRowDto(p.Line, date, p.Description, cents, externalId, existing.Contains(externalId), cents == 0 ? "Valor zero" : null,
                parcel.Success ? int.Parse(parcel.Groups[1].Value, CultureInfo.InvariantCulture) : null,
                parcel.Success ? int.Parse(parcel.Groups[2].Value, CultureInfo.InvariantCulture) : null));
        }

        var batch = new ImportBatch
        {
            AccountId = account.Id,
            Source = isOfx ? "ofx" : req.Preset ?? Source,
            FileName = req.FileName,
            Status = ImportBatchStatus.Preview,
            StatementMonth = statementMonth?.FirstDay,
            RowCount = rows.Count,
            RowsJson = JsonSerializer.Serialize(rows, JsonDefaults.Options),
        };
        db.ImportBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return new ImportPreviewDto(batch.Id, account.Id, isOfx ? "ofx" : "csv", statementMonth?.ToString(), req.FileName, headers, rows,
            rows.Count(r => r.Error is null && !r.AlreadyImported), rows.Count(r => r.AlreadyImported), rows.Count(r => r.Error is not null));
    }

    public async Task<ImportResultDto> ConfirmAsync(Guid batchId, CancellationToken ct = default)
    {
        var batch = await db.ImportBatches.FirstOrDefaultAsync(b => b.Id == batchId, ct) ?? throw AppException.NotFound("Importação");
        if (batch.Status == ImportBatchStatus.Confirmed) return new ImportResultDto(batch.Id, batch.RowCount, batch.NewCount);
        var rows = JsonSerializer.Deserialize<List<ImportRowDto>>(batch.RowsJson, JsonDefaults.Options) ?? [];
        var candidates = rows.Where(r => r.Error is null && r.Date is not null).ToList();
        var ids = candidates.Select(r => r.ExternalId).ToList();
        var existing = (await db.ExternalRecords.Where(r => r.AccountId == batch.AccountId && r.Source == Source && ids.Contains(r.ExternalId))
            .Select(r => r.ExternalId).ToListAsync(ct)).ToHashSet();
        var created = 0;
        foreach (var row in candidates.Where(r => !existing.Contains(r.ExternalId)).DistinctBy(r => r.ExternalId))
        {
            db.ExternalRecords.Add(new ExternalRecord
            {
                Source = Source,
                AccountId = batch.AccountId,
                ExternalId = row.ExternalId,
                PostedOn = row.Date!.Value,
                AmountCents = row.AmountCents,
                Description = row.Description.Length > 300 ? row.Description[..300] : row.Description,
                Status = ExternalRecordStatus.PendingReview,
                ImportBatchId = batch.Id,
                InstallmentNumber = row.InstallmentNumber,
                InstallmentCount = row.InstallmentCount,
            });
            created++;
        }
        batch.Status = ImportBatchStatus.Confirmed;
        batch.NewCount = created;
        audit.Record("import.confirm", nameof(ImportBatch), batch.Id, new { batch.RowCount, created });
        await db.SaveChangesAsync(ct);
        return new ImportResultDto(batch.Id, batch.RowCount, created);
    }

    /// <summary>
    /// Identity of a row that carries a provider id (Nubank Identificador, OFX FITID). Card issuers reuse the purchase id
    /// on every installment, one per monthly bill, so a card row is identified by provider id + bill month. When one file
    /// repeats a provider id on different lines, each further line gets its position (the first keeps the plain id).
    /// </summary>
    private static string ProviderExternalId(Guid accountId, string providerId, Domain.YearMonth? statementMonth, Dictionary<string, int> seen)
    {
        var n = seen.GetValueOrDefault(providerId);
        seen[providerId] = n + 1;
        var identity = statementMonth is { } month ? $"{accountId}|id|{providerId}|{month}" : $"{accountId}|id|{providerId}";
        return Hash(n == 0 ? identity : $"{identity}|{n}");
    }

    private sealed record ParsedRow(int Line, DateOnly? Date, string Description, long? Cents, string ProviderId, string? Error);

    private static (List<ParsedRow> Rows, string[] Headers) ParseOfx(string content)
    {
        var transactions = OfxReader.Parse(content);
        if (transactions.Count == 0) throw AppException.Invalid("Nenhuma transação encontrada no arquivo OFX.");
        return (transactions.Select(t => new ParsedRow(t.Index, t.Date, t.Description, t.AmountCents, t.FitId, null)).ToList(), []);
    }

    private static (List<ParsedRow> Rows, string[] Headers) ParseCsv(string content, CsvMapping mapping)
    {
        if (mapping.Delimiter.Length != 1 || mapping.DecimalSeparator is not ("," or "."))
            throw AppException.Invalid("Delimitador e separador decimal devem ter um caractere.");
        var table = CsvReader.Parse(content, mapping.Delimiter[0]);
        if (table.Count == 0) throw AppException.Invalid("Arquivo vazio.");

        var headers = mapping.HasHeader ? table[0].Select(h => h.Trim()).ToArray() : [];
        int Column(string? reference, string label)
        {
            if (reference is null) return -1;
            if (int.TryParse(reference, out var index)) return index;
            var found = Array.FindIndex(headers, h => string.Equals(h, reference, StringComparison.OrdinalIgnoreCase));
            return found >= 0 ? found : throw AppException.Invalid($"Coluna '{reference}' ({label}) não encontrada no cabeçalho.");
        }
        var dateCol = Column(mapping.DateColumn, "data");
        var descCol = Column(mapping.DescriptionColumn, "descrição");
        var amountCol = Column(mapping.AmountColumn, "valor");
        var externalCol = mapping.ExternalIdColumn is null || (mapping.HasHeader && !headers.Contains(mapping.ExternalIdColumn, StringComparer.OrdinalIgnoreCase))
            ? -1 : Column(mapping.ExternalIdColumn, "identificador");
        var debitCol = Column(mapping.DebitColumn, "débito");
        var creditCol = Column(mapping.CreditColumn, "crédito");
        if (amountCol < 0 && (debitCol < 0 || creditCol < 0)) throw AppException.Invalid("Informe a coluna de valor ou as colunas de débito e crédito.");

        var rows = new List<ParsedRow>();
        for (var i = mapping.HasHeader ? 1 : 0; i < table.Count; i++)
        {
            var cells = table[i];
            string Cell(int c) => c >= 0 && c < cells.Length ? cells[c].Trim() : "";
            var description = Cell(descCol);
            if (!DateOnly.TryParseExact(Cell(dateCol), mapping.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                rows.Add(new ParsedRow(i + 1, null, description, null, "", $"Data inválida: '{Cell(dateCol)}'"));
                continue;
            }
            if (!TryAmount(mapping, Cell(amountCol), Cell(debitCol), Cell(creditCol), amountCol >= 0, out var cents))
            {
                rows.Add(new ParsedRow(i + 1, date, description, null, "", "Valor inválido"));
                continue;
            }
            rows.Add(new ParsedRow(i + 1, date, description, mapping.InvertSign ? -cents : cents, Cell(externalCol), null));
        }
        return (rows, headers);
    }

    private static bool TryAmount(CsvMapping m, string amount, string debit, string credit, bool single, out long cents)
    {
        var sep = m.DecimalSeparator[0];
        cents = 0;
        if (single) return MoneyParser.TryParse(amount, sep, out cents);
        long d = 0, c = 0;
        var okDebit = string.IsNullOrWhiteSpace(debit) || MoneyParser.TryParse(debit, sep, out d);
        var okCredit = string.IsNullOrWhiteSpace(credit) || MoneyParser.TryParse(credit, sep, out c);
        if (!okDebit || !okCredit || (string.IsNullOrWhiteSpace(debit) && string.IsNullOrWhiteSpace(credit))) return false;
        cents = Math.Abs(c) - Math.Abs(d);
        return true;
    }

    /// <summary>Installment marker used by Brazilian issuers, e.g. "Loja - Parcela 2/6".</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"Parcela\s*(\d{1,3})\s*/\s*(\d{1,3})", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    public static partial System.Text.RegularExpressions.Regex InstallmentPattern();

    public static string Normalize(string description) =>
        string.Join(' ', description.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();
}
