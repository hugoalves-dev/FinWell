using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain;
using FinWell.Domain.Calendar;
using FinWell.Domain.Schedules;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Schedules;

public sealed record ScheduleRequest(
    string Name,
    ScheduleKind Kind,
    long AmountCents,
    Guid AccountId,
    Frequency Frequency,
    DateOnly StartDate,
    int Interval = 1,
    DateOnly? EndDate = null,
    int? DayOfMonth = null,
    int? NthBusinessDay = null,
    ShiftPolicy Shift = ShiftPolicy.None,
    CalendarKind Calendar = CalendarKind.Banking,
    bool SaturdayIsBusinessDay = false,
    bool IsEstimate = false,
    Guid? CategoryId = null,
    IncomeType? IncomeType = null);

public enum EditScope { All, Following }

public sealed record UpdateScheduleRequest(ScheduleRequest Schedule, EditScope Scope = EditScope.All, DateOnly? EffectiveFrom = null);

public sealed record PauseRequest(bool Paused);

public sealed record ScheduleDto(
    Guid Id, string Name, ScheduleKind Kind, IncomeType? IncomeType, long AmountCents, bool IsEstimate, Guid AccountId, Guid? CategoryId,
    Frequency Frequency, int Interval, DateOnly StartDate, DateOnly? EndDate, int? DayOfMonth, int? NthBusinessDay,
    ShiftPolicy Shift, CalendarKind Calendar, bool SaturdayIsBusinessDay, bool Paused, DateOnly? NextOccurrence);

/// <summary>Recurrence rules. A rule only produces expected occurrences; nothing is posted until confirmed.</summary>
public sealed class ScheduleService(IFinWellDb db, OccurrenceService occurrences, AuditService audit, IClock clock)
{
    public async Task<ScheduleDto> CreateAsync(ScheduleRequest req, CancellationToken ct = default)
    {
        var schedule = new Schedule { Name = "" };
        await ApplyAsync(schedule, req, ct);
        db.Schedules.Add(schedule);
        audit.Record("schedule.create", nameof(Schedule), schedule.Id, req);
        await db.SaveChangesAsync(ct);
        await occurrences.GenerateForAsync(schedule, occurrences.DefaultHorizon(), ct);
        return await GetAsync(schedule.Id, ct);
    }

    /// <summary>"All" rewrites the rule; "Following" ends it the day before EffectiveFrom and starts a new rule.</summary>
    public async Task<ScheduleDto> UpdateAsync(Guid id, UpdateScheduleRequest req, CancellationToken ct = default)
    {
        var schedule = await RequireAsync(id, ct);
        Schedule target = schedule;
        DateOnly removeFrom = clock.Today.AddDays(-90);

        if (req.Scope == EditScope.Following)
        {
            var from = req.EffectiveFrom ?? clock.Today;
            if (from <= schedule.StartDate) return await UpdateAsync(id, req with { Scope = EditScope.All }, ct);
            schedule.EndDate = from.AddDays(-1);
            target = new Schedule { Name = "" };
            await ApplyAsync(target, req.Schedule with { StartDate = from }, ct);
            db.Schedules.Add(target);
            removeFrom = from;
        }
        else
        {
            await ApplyAsync(schedule, req.Schedule, ct);
        }

        await occurrences.RemoveExpectedAsync(schedule.Id, removeFrom, ct);
        audit.Record("schedule.update", nameof(Schedule), id, req);
        await db.SaveChangesAsync(ct);
        await occurrences.GenerateForAsync(target, occurrences.DefaultHorizon(), ct);
        return await GetAsync(target.Id, ct);
    }

    public async Task<ScheduleDto> PauseAsync(Guid id, bool paused, CancellationToken ct = default)
    {
        var schedule = await RequireAsync(id, ct);
        schedule.Paused = paused;
        if (paused) await occurrences.RemoveExpectedAsync(id, clock.Today, ct);
        audit.Record(paused ? "schedule.pause" : "schedule.resume", nameof(Schedule), id);
        await db.SaveChangesAsync(ct);
        if (!paused) await occurrences.GenerateForAsync(schedule, occurrences.DefaultHorizon(), ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<ScheduleDto>> ListAsync(CancellationToken ct = default)
    {
        var schedules = await db.Schedules.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var next = await NextOccurrencesAsync(ct);
        return schedules.Select(s => ToDto(s, next.GetValueOrDefault(s.Id))).ToList();
    }

    public async Task<ScheduleDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.Schedules.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Recorrência");
        return ToDto(s, (await NextOccurrencesAsync(ct)).GetValueOrDefault(id));
    }

    private async Task<Dictionary<Guid, DateOnly?>> NextOccurrencesAsync(CancellationToken ct)
    {
        var today = clock.Today;
        return await db.Occurrences.AsNoTracking().Where(o => o.Status == OccurrenceStatus.Expected && o.ExpectedOn >= today)
            .GroupBy(o => o.ScheduleId).Select(g => new { g.Key, Next = g.Min(o => o.ExpectedOn) })
            .ToDictionaryAsync(x => x.Key, x => (DateOnly?)x.Next, ct);
    }

    private async Task<Schedule> RequireAsync(Guid id, CancellationToken ct) =>
        await db.Schedules.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw AppException.NotFound("Recorrência");

    private async Task ApplyAsync(Schedule s, ScheduleRequest req, CancellationToken ct)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == req.AccountId, ct) ?? throw AppException.NotFound("Conta");
        if (account.Kind == AccountKind.CreditCard && req.Kind == ScheduleKind.Income)
            throw AppException.Invalid("Receitas recorrentes devem cair em conta de caixa.");
        if (account.Kind == AccountKind.CreditCard && req.CategoryId is null)
            throw AppException.Invalid("Recorrências no cartão precisam de categoria.");
        if (!account.IsCash && account.Kind != AccountKind.CreditCard)
            throw AppException.Invalid("Use uma conta de caixa ou um cartão.");
        if (req.CategoryId is { } categoryId)
        {
            var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId, ct) ?? throw AppException.NotFound("Categoria");
            var expected = req.Kind == ScheduleKind.Income ? CategoryKind.Income : CategoryKind.Expense;
            if (category.Kind != expected) throw AppException.Invalid("Categoria incompatível com o tipo da recorrência.");
        }

        s.Name = Guard.Text(req.Name, "Nome", 120);
        s.Kind = req.Kind;
        s.IncomeType = req.Kind == ScheduleKind.Income ? req.IncomeType : null;
        s.AmountCents = Guard.Positive(req.AmountCents, "Valor");
        s.IsEstimate = req.IsEstimate;
        s.AccountId = account.Id;
        s.CategoryId = req.CategoryId;
        s.Frequency = req.Frequency;
        s.Interval = req.Interval;
        s.StartDate = req.StartDate;
        s.EndDate = req.EndDate;
        s.DayOfMonth = req.DayOfMonth;
        s.NthBusinessDay = req.NthBusinessDay;
        s.Shift = req.Shift;
        s.Calendar = req.Calendar;
        s.SaturdayIsBusinessDay = req.SaturdayIsBusinessDay;
        try
        {
            s.ToRule().Validate();
        }
        catch (DomainException e)
        {
            throw AppException.Invalid(e.Message);
        }
    }

    private static ScheduleDto ToDto(Schedule s, DateOnly? next) => new(
        s.Id, s.Name, s.Kind, s.IncomeType, s.AmountCents, s.IsEstimate, s.AccountId, s.CategoryId, s.Frequency, s.Interval,
        s.StartDate, s.EndDate, s.DayOfMonth, s.NthBusinessDay, s.Shift, s.Calendar, s.SaturdayIsBusinessDay, s.Paused, next);
}
