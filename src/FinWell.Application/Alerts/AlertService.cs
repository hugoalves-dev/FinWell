using FinWell.Application.Abstractions;
using FinWell.Application.Budget;
using FinWell.Application.Cards;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Alerts;

public enum AlertSeverity { Info, Warning, Critical }

/// <summary>A specific, explainable problem. Different problems are never merged into a single "overbudgeted" flag.</summary>
public sealed record AlertDto(string Code, string Message, AlertSeverity Severity, string Detail, string? Link, IReadOnlyDictionary<string, object?> Data);

public static class AlertCodes
{
    public const string ReservationAboveCash = nameof(ReservationAboveCash);
    public const string CategoryOverLimit = nameof(CategoryOverLimit);
    public const string ProjectedDeficit = nameof(ProjectedDeficit);
    public const string UncoveredStatement = nameof(UncoveredStatement);
    public const string ReconciliationPending = nameof(ReconciliationPending);
}

/// <summary>Contributes alerts that need other modules (e.g. the forecast).</summary>
public interface IAlertSource
{
    Task<IReadOnlyList<AlertDto>> GetAlertsAsync(DateOnly asOf, CancellationToken ct);
}

public sealed class AlertService(
    IFinWellDb db, ReservationService reservations, BudgetService budget, StatementService statements, IEnumerable<IAlertSource> sources)
{
    private const int StatementWarningDays = 15;

    public async Task<IReadOnlyList<AlertDto>> ComputeAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var alerts = new List<AlertDto>();

        var free = await reservations.FreeCashAsync(asOf, ct);
        if (free.ReservationAboveCash)
            alerts.Add(new AlertDto(AlertCodes.ReservationAboveCash, "Reserva acima do caixa real", AlertSeverity.Critical,
                $"As reservas somam mais que o caixa livre real em {Brl(free.ReservedCents - free.FreeCashCents)}.", "/planejamento",
                new Dictionary<string, object?> { ["reservedCents"] = free.ReservedCents, ["freeCashCents"] = free.FreeCashCents }));

        var month = await budget.GetMonthAsync(YearMonth.From(asOf), ct);
        foreach (var line in month.Lines.Where(l => l.OverLimit))
            alerts.Add(new AlertDto(AlertCodes.CategoryOverLimit, "Categoria acima do limite", AlertSeverity.Warning,
                $"{line.CategoryName}: gasto de {Brl(line.SpentCents)} para limite de {Brl(line.PlannedCents + line.RolloverInCents)}.", "/planejamento",
                new Dictionary<string, object?> { ["categoryId"] = line.CategoryId, ["overCents"] = -line.AvailableCents }));

        var horizon = asOf.AddDays(StatementWarningDays);
        var candidates = await db.Statements.AsNoTracking().Where(s => s.DueDate <= horizon).ToListAsync(ct);
        var totals = await statements.TotalsAsync(candidates.Select(s => s.Id).ToList(), ct);
        var coverage = await ReservationQueries.BalancesByTargetAsync(db, BucketKind.Statement, candidates.Select(s => s.Id).ToList(), ct);
        var cardNames = await db.CreditCards.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        foreach (var s in candidates.OrderBy(s => s.DueDate))
        {
            var uncovered = Math.Max(0, totals[s.Id].OpenCents - coverage.GetValueOrDefault(s.Id));
            if (uncovered <= 0) continue;
            alerts.Add(new AlertDto(AlertCodes.UncoveredStatement, "Fatura sem cobertura",
                s.DueDate < asOf ? AlertSeverity.Critical : AlertSeverity.Warning,
                $"{cardNames.GetValueOrDefault(s.CardId)} vence em {s.DueDate:dd/MM}: {Brl(uncovered)} sem reserva.", $"/cartoes/faturas/{s.Id}",
                new Dictionary<string, object?> { ["statementId"] = s.Id, ["dueDate"] = s.DueDate, ["uncoveredCents"] = uncovered }));
        }

        var pending = await db.ExternalRecords.CountAsync(r => r.Status == ExternalRecordStatus.PendingReview, ct);
        if (pending > 0)
            alerts.Add(new AlertDto(AlertCodes.ReconciliationPending, "Conciliação pendente", AlertSeverity.Info,
                $"{pending} lançamento(s) importado(s) aguardando revisão.", "/conciliacao",
                new Dictionary<string, object?> { ["count"] = pending }));

        foreach (var source in sources) alerts.AddRange(await source.GetAlertsAsync(asOf, ct));
        return alerts.OrderByDescending(a => a.Severity).ToList();
    }

    internal static string Brl(long cents) =>
        (cents / 100m).ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
}
