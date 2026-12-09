using FinWell.Application.Abstractions;
using FinWell.Application.Calendar;
using FinWell.Application.Dashboard;
using FinWell.Application.Forecast;
using FinWell.Application.Goals;
using FinWell.Application.Loans;
using FinWell.Application.Model;
using FinWell.Application.Schedules;
using FinWell.Host.Http;

namespace FinWell.Host.Endpoints;

public static class PlanningEndpoints
{
    public static RouteGroupBuilder MapPlanningEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", (DashboardService s, DateOnly? asOf, CancellationToken ct) => s.GetAsync(asOf, ct)).WithTags("Visão geral");

        api.MapGet("/forecast", (ForecastService s, IClock clock, DateOnly? from, DateOnly? to, bool? conservative, bool? includeHypothetical, bool? includeRestricted, CancellationToken ct) =>
        {
            var start = from ?? clock.Today;
            return s.BuildAsync(new ForecastQuery(start, to ?? start.AddMonths(12), conservative ?? false, includeHypothetical ?? false, includeRestricted ?? false), ct);
        }).WithTags("Projeção");
        api.MapPost("/scenarios/preview", (ScenarioPreviewRequest req, ForecastService s, CancellationToken ct) => s.PreviewScenarioAsync(req, ct)).WithTags("Projeção");

        var schedules = api.MapGroup("/schedules").WithTags("Recorrências");
        schedules.MapGet("/", (ScheduleService s, CancellationToken ct) => s.ListAsync(ct));
        schedules.MapPost("/", async (ScheduleRequest req, ScheduleService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/schedules/{dto.Id}", dto);
        });
        schedules.MapPatch("/{id:guid}", (Guid id, UpdateScheduleRequest req, ScheduleService s, CancellationToken ct) => s.UpdateAsync(id, req, ct));
        schedules.MapPost("/{id:guid}/pause", (Guid id, PauseRequest req, ScheduleService s, CancellationToken ct) => s.PauseAsync(id, req.Paused, ct));

        var occurrences = api.MapGroup("/occurrences").WithTags("Recorrências");
        occurrences.MapGet("/", (OccurrenceService s, IClock clock, DateOnly? from, DateOnly? to, OccurrenceStatus? status, CancellationToken ct) =>
            s.ListAsync(from ?? clock.Today.AddDays(-30), to ?? clock.Today.AddMonths(2), status, ct));
        occurrences.MapPost("/{id:guid}/confirm", async (Guid id, ConfirmOccurrenceRequest? req, OccurrenceService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ConfirmAsync(id, req ?? new ConfirmOccurrenceRequest(), EntrySource.Schedule, ct))).Idempotent();
        occurrences.MapPost("/{id:guid}/skip", (Guid id, OccurrenceService s, CancellationToken ct) => s.SkipAsync(id, ct));
        occurrences.MapPut("/{id:guid}", (Guid id, UpdateOccurrenceRequest req, OccurrenceService s, CancellationToken ct) => s.UpdateAsync(id, req, ct));

        var loans = api.MapGroup("/loans").WithTags("Financiamentos");
        loans.MapGet("/", (LoanService s, CancellationToken ct) => s.ListAsync(ct));
        loans.MapGet("/{id:guid}", (Guid id, LoanService s, CancellationToken ct) => s.GetAsync(id, ct));
        loans.MapPost("/", async (CreateLoanRequest req, LoanService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/loans/{dto.Id}", dto);
        }).Idempotent();
        loans.MapDelete("/{id:guid}", async (Guid id, LoanService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        });
        loans.MapPost("/{id:guid}/installments/{number:int}/pay", async (Guid id, int number, PayLoanInstallmentRequest req, LoanService s, CancellationToken ct) =>
            TypedResults.Created($"/api/v1/loans/{id}", await s.PayInstallmentAsync(id, number, req, EntrySource.Manual, ct))).Idempotent();
        loans.MapPost("/{id:guid}/installments/prepay", async (Guid id, PrepayLoanInstallmentsRequest req, LoanService s, CancellationToken ct) =>
            TypedResults.Created($"/api/v1/loans/{id}", await s.PrepayInstallmentsAsync(id, req, ct))).Idempotent();

        var goals = api.MapGroup("/goals").WithTags("Metas");
        goals.MapGet("/", (GoalService s, CancellationToken ct) => s.ListAsync(ct));
        goals.MapPost("/", async (GoalRequest req, GoalService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/goals/{dto.Id}", dto);
        });
        goals.MapPut("/{id:guid}", (Guid id, GoalRequest req, GoalService s, CancellationToken ct) => s.UpdateAsync(id, req, ct));
        goals.MapPost("/{id:guid}/contribute", async (Guid id, GoalAmountRequest req, GoalService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ContributeAsync(id, req, ct))).Idempotent();
        goals.MapPost("/{id:guid}/withdraw", async (Guid id, GoalAmountRequest req, GoalService s, CancellationToken ct) =>
            TypedResults.Ok(await s.WithdrawAsync(id, req, ct))).Idempotent();

        var holidays = api.MapGroup("/holidays").WithTags("Calendário");
        holidays.MapGet("/", (CalendarService s, IClock clock, int? year, CancellationToken ct) => s.ListAsync(year ?? clock.Today.Year, ct));
        holidays.MapPost("/", (HolidayRequest req, CalendarService s, CancellationToken ct) => s.AddAsync(req, ct));
        holidays.MapDelete("/{id:guid}", async (Guid id, CalendarService s, CancellationToken ct) =>
        {
            await s.RemoveAsync(id, ct);
            return TypedResults.NoContent();
        });
        return api;
    }
}
