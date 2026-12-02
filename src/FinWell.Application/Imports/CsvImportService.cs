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
    bool InvertSign = false);

public sealed record PreviewImportRequest(Guid AccountId, string CsvText, CsvMapping? Mapping = null, string? Preset = null, string? FileName = null);

public sealed record ImportRowDto(int Line, DateOnly? Date, string Description, long AmountCents, string ExternalId, bool AlreadyImported, string? Error);

public sealed record ImportPreviewDto(Guid Id, Guid AccountId, string? FileName, IReadOnlyList<string> Headers, IReadOnlyList<ImportRowDto> Rows, int NewCount, int DuplicateCount, int ErrorCount);

public sealed record ImportResultDto(Guid Id, int RowCount, int NewCount);

/// <summary>
/// CSV import with preview. Each row gets a stable external id (account, date, amount, normalized description and
/// its occurrence index among identical rows), so re-importing the same file never duplicates confirmed rows.
/// Imported rows only enter the ledger after review (reconciliation).
/// </summary>
public sealed class CsvImportService(IFinWellDb db, AuditService audit)
{
    public const string Source = "csv";
    private const int MaxRows = 20_000;

    public static CsvMapping Preset(string? name) => name?.ToLowerInvariant() switch
    {
        "actual" => new CsvMapping(",", true, "Date", "yyyy-MM-dd", "Payee", "Amount", DecimalSeparator: "."),
        "nubank" => new CsvMapping(",", true, "Data", "dd/MM/yyyy", "Descrição", "Valor", DecimalSeparator: "."),
        _ => throw AppException.Invalid($"Modelo de importação desconhecido: {name}."),
    };

    public async Task<ImportPreviewDto> PreviewAsync(PreviewImportRequest req, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.AccountId, ct) ?? throw AppException.NotFound("Conta");
        var mapping = req.Preset is not null ? Preset(req.Preset) : req.Mapping ?? new CsvMapping();
        if (mapping.Delimiter.Length != 1 || mapping.DecimalSeparator is not ("," or "."))
            throw AppException.Invalid("Delimitador e separador decimal devem ter um caractere.");
        var table = CsvReader.Parse(req.CsvText ?? "", mapping.Delimiter[0]);
        if (table.Count == 0) throw AppException.Invalid("Arquivo vazio.");
        if (table.Count > MaxRows) throw AppException.Invalid($"Limite de {MaxRows} linhas por importação.");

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
        var debitCol = Column(mapping.DebitColumn, "débito");
        var creditCol = Column(mapping.CreditColumn, "crédito");
        if (amountCol < 0 && (debitCol < 0 || creditCol < 0)) throw AppException.Invalid("Informe a coluna de valor ou as colunas de débito e crédito.");

        var existing = (await db.ExternalRecords.AsNoTracking().Where(r => r.AccountId == account.Id && r.Source == Source)
            .Select(r => r.ExternalId).ToListAsync(ct)).ToHashSet();
        var occurrences = new Dictionary<string, int>();
        var rows = new List<ImportRowDto>();
        var start = mapping.HasHeader ? 1 : 0;
        for (var i = start; i < table.Count; i++)
        {
            var cells = table[i];
            string Cell(int c) => c >= 0 && c < cells.Length ? cells[c].Trim() : "";
            var line = i + 1;
            var description = Cell(descCol);
            if (!DateOnly.TryParseExact(Cell(dateCol), mapping.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                rows.Add(new ImportRowDto(line, null, description, 0, "", false, $"Data inválida: '{Cell(dateCol)}'"));
                continue;
            }
            if (!TryAmount(mapping, Cell(amountCol), Cell(debitCol), Cell(creditCol), amountCol >= 0, out var cents))
            {
                rows.Add(new ImportRowDto(line, date, description, 0, "", false, "Valor inválido"));
                continue;
            }
            if (mapping.InvertSign) cents = -cents;
            var normalized = Normalize(description);
            var key = $"{date:yyyy-MM-dd}|{cents}|{normalized}";
            var index = occurrences.GetValueOrDefault(key);
            occurrences[key] = index + 1;
            var externalId = Hash($"{account.Id}|{key}|{index}");
            rows.Add(new ImportRowDto(line, date, description, cents, externalId, existing.Contains(externalId), cents == 0 ? "Valor zero" : null));
        }

        var batch = new ImportBatch
        {
            AccountId = account.Id,
            Source = req.Preset ?? Source,
            FileName = req.FileName,
            Status = ImportBatchStatus.Preview,
            RowCount = rows.Count,
            RowsJson = JsonSerializer.Serialize(rows, JsonDefaults.Options),
        };
        db.ImportBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return new ImportPreviewDto(batch.Id, account.Id, req.FileName, headers, rows,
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
        foreach (var row in candidates.Where(r => !existing.Contains(r.ExternalId)))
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
            });
            created++;
        }
        batch.Status = ImportBatchStatus.Confirmed;
        batch.NewCount = created;
        audit.Record("import.confirm", nameof(ImportBatch), batch.Id, new { batch.RowCount, created });
        await db.SaveChangesAsync(ct);
        return new ImportResultDto(batch.Id, batch.RowCount, created);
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

    public static string Normalize(string description) =>
        string.Join(' ', description.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();
}
