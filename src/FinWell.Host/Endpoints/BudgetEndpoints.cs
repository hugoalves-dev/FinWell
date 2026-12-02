using FinWell.Application.Abstractions;
using FinWell.Application.Alerts;
using FinWell.Application.Budget;
using FinWell.Application.Common;
using FinWell.Application.Reservations;
using FinWell.Domain;
using FinWell.Host.Http;

namespace FinWell.Host.Endpoints;

public static class BudgetEndpoints
{
    public static RouteGroupBuilder MapBudgetEndpoints(this RouteGroupBuilder api)
    {
        var budgets = api.MapGroup("/budgets").WithTags("Orçamento");
        budgets.MapGet("/{month}", (string month, BudgetService s, CancellationToken ct) => s.GetMonthAsync(Month(month), ct));
        budgets.MapPut("/{month}/lines/{categoryId:guid}", (string month, Guid categoryId, SetLineRequest req, BudgetService s, CancellationToken ct) =>
            s.SetLineAsync(Month(month), categoryId, req, ct));
        budgets.MapPut("/{month}/mode", (string month, SetModeRequest req, BudgetService s, CancellationToken ct) => s.SetModeAsync(Month(month), req, ct));
        budgets.MapPost("/{month}/copy-previous", (string month, BudgetService s, CancellationToken ct) => s.CopyPreviousAsync(Month(month), ct));

        var reservations = api.MapGroup("/reservations").WithTags("Reservas");
        reservations.MapGet("/", (ReservationService s, CancellationToken ct) => s.ListAsync(ct));
        reservations.MapGet("/free-cash", (ReservationService s, IClock clock, DateOnly? asOf, CancellationToken ct) => s.FreeCashAsync(asOf ?? clock.Today, ct));
        reservations.MapPost("/allocate", async (AllocateRequest req, ReservationService s, CancellationToken ct) =>
            TypedResults.Ok(await s.AllocateAsync(req, ct))).Idempotent();
        reservations.MapPost("/release", async (AllocateRequest req, ReservationService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ReleaseAsync(req, ct))).Idempotent();
        reservations.MapPost("/move", async (MoveReservationRequest req, ReservationService s, CancellationToken ct) =>
            TypedResults.Ok(await s.MoveAsync(req, ct))).Idempotent();

        api.MapGet("/alerts", (AlertService s, IClock clock, DateOnly? asOf, CancellationToken ct) => s.ComputeAsync(asOf ?? clock.Today, ct)).WithTags("Alertas");
        return api;
    }

    internal static YearMonth Month(string value) =>
        YearMonth.TryParse(value, out var m) ? m : throw AppException.Invalid("Mês inválido (use yyyy-MM).");
}
