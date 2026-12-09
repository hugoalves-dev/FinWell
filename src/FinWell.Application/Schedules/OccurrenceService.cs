using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Calendar;
using FinWell.Application.Cards;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Application.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Schedules;

public sealed record ConfirmOccurrenceRequest(long? AmountCents = null, DateOnly? PostedOn = null, Guid? AccountId = null);

public sealed record UpdateOccurrenceRequest(long AmountCents, DateOnly ExpectedOn);

public sealed record OccurrenceDto(
    Guid Id, Guid ScheduleId, string Name, ScheduleKind Kind, DateOnly KeyDate, DateOnly ExpectedOn, long AmountCents,
    OccurrenceStatus Status, bool IsEstimate, bool Overdue, bool Overridden, Guid AccountId, Guid? CategoryId,
    Guid? TransactionId, Guid? PurchaseId);

/// <summary>
/// Expected occurrences of recurrence rules. Generation is idempotent (unique schedule + key date) and never
/// recreates confirmed or skipped occurrences. Confirming posts the real transaction exactly once.
/// </summary>
public sealed class OccurrenceService(
    IFinWellDb db, CalendarService calendar, TransactionService transactions, CardService cards, AuditService audit, IClock clock)
{
    public const int HorizonMonths = 12;
    private const int LookbackDays = 90;

    public DateOnly DefaultHorizon() => clock.Today.AddMonths(HorizonMonths);

    public async Task<int> GenerateAsync(DateOnly horizonEnd, CancellationToken ct = default)
    {
        var schedules = await db.Schedules.AsNoTracking().Where(s => !s.Paused).ToListAsync(ct);
        var created = 0;
        foreach (var s in schedules) created += await GenerateForAsync(s, horizonEnd, ct);
        return created;
    }

    public async Task<int> GenerateForAsync(Schedule schedule, DateOnly horizonEnd, CancellationToken ct = default)
    {
        if (schedule.Paused) return 0;
        var from = Max(schedule.StartDate, clock.Today.AddDays(-LookbackDays));
        if (from > horizonEnd) return 0;
        var holidays = await calendar.HolidaysAsync(schedule.Calendar, from, horizonEnd, ct);
        var existing = (await db.Occurrences.AsNoTracking().Where(o => o.ScheduleId == schedule.Id).Select(o => o.KeyDate).ToListAsync(ct)).ToHashSet();
        var created = 0;
        foreach (var date in schedule.ToRule().Occurrences(from, horizonEnd, holidays))
        {
            if (!existing.Add(date.Key)) continue;
            db.Occurrences.Add(new Occurrence
            {
                WorkspaceId = schedule.WorkspaceId,
                ScheduleId = schedule.Id,
                KeyDate = date.Key,
                ExpectedOn = date.Date,
                AmountCents = schedule.AmountCents,
                Status = OccurrenceStatus.Expected,
            });
            created++;
        }
        if (created == 0) return 0;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (db.IsUniqueViolation(e))
        {
            // A concurrent run generated the same occurrences: nothing to do.
            db.ClearChanges();
            return 0;
        }
        return created;
    }

    /// <summary>Drops expected (never confirmed, not manually edited) occurrences from a date on. Does not save.</summary>
    public async Task RemoveExpectedAsync(Guid scheduleId, DateOnly from, CancellationToken ct)
    {
        var rows = await db.Occurrences.Where(o => o.ScheduleId == scheduleId && o.Status == OccurrenceStatus.Expected && !o.Overridden && o.KeyDate >= from).ToListAsync(ct);
        db.Occurrences.RemoveRange(rows);
    }

    public async Task<IReadOnlyList<OccurrenceDto>> ListAsync(DateOnly start, DateOnly end, OccurrenceStatus? status, CancellationToken ct = default)
    {
        var today = clock.Today;
        return await (from o in db.Occurrences.AsNoTracking()
                      join s in db.Schedules.AsNoTracking() on o.ScheduleId equals s.Id
                      where o.ExpectedOn >= start && o.ExpectedOn <= end && (status == null || o.Status == status)
                      orderby o.ExpectedOn, s.Name
                      select new OccurrenceDto(o.Id, o.ScheduleId, s.Name, s.Kind, o.KeyDate, o.ExpectedOn, o.AmountCents, o.Status,
                          s.IsEstimate, o.Status == OccurrenceStatus.Expected && o.ExpectedOn < today, o.Overridden, s.AccountId,
                          s.CategoryId, o.TransactionId, o.PurchaseId)).ToListAsync(ct);
    }

    public async Task<OccurrenceDto> ConfirmAsync(Guid id, ConfirmOccurrenceRequest req, EntrySource source = EntrySource.Schedule, CancellationToken ct = default)
    {
        var occurrence = await db.Occurrences.FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw AppException.NotFound("Ocorrência");
        if (occurrence.Status != OccurrenceStatus.Expected) throw AppException.Conflict("Ocorrência já confirmada ou ignorada.");
        var schedule = await db.Schedules.FirstAsync(s => s.Id == occurrence.ScheduleId, ct);
        var accountId = req.AccountId ?? schedule.AccountId;
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId, ct) ?? throw AppException.NotFound("Conta");
        var amount = req.AmountCents ?? occurrence.AmountCents;
        var date = req.PostedOn ?? occurrence.ExpectedOn;

        if (account.Kind == AccountKind.CreditCard)
        {
            var card = await db.CreditCards.FirstAsync(c => c.AccountId == account.Id, ct);
            var purchase = await cards.PurchaseAsync(card.Id,
                new PurchaseRequest(date, amount, 1, schedule.Name, schedule.CategoryId!.Value), source, ct);
            occurrence.PurchaseId = purchase.Id;
        }
        else
        {
            var tx = await transactions.AddAsync(new CreateTransactionRequest(
                schedule.Kind == ScheduleKind.Income ? TransactionKind.Income : TransactionKind.Expense,
                account.Id, amount, date, schedule.Name, CategoryId: schedule.CategoryId), source, ct);
            occurrence.TransactionId = tx.Id;
        }
        occurrence.Status = OccurrenceStatus.Confirmed;
        audit.Record("occurrence.confirm", nameof(Occurrence), occurrence.Id, new { amount, date });
        await db.SaveChangesAsync(ct);
        return (await ListAsync(occurrence.ExpectedOn, occurrence.ExpectedOn, null, ct)).Single(o => o.Id == id);
    }

    public async Task<OccurrenceDto> SkipAsync(Guid id, CancellationToken ct = default)
    {
        var occurrence = await db.Occurrences.FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw AppException.NotFound("Ocorrência");
        if (occurrence.Status != OccurrenceStatus.Expected) throw AppException.Conflict("Ocorrência já confirmada ou ignorada.");
        occurrence.Status = OccurrenceStatus.Skipped;
        audit.Record("occurrence.skip", nameof(Occurrence), id);
        await db.SaveChangesAsync(ct);
        return (await ListAsync(occurrence.ExpectedOn, occurrence.ExpectedOn, null, ct)).Single(o => o.Id == id);
    }

    /// <summary>Edits just this occurrence (amount or date); the rule stays as is.</summary>
    public async Task<OccurrenceDto> UpdateAsync(Guid id, UpdateOccurrenceRequest req, CancellationToken ct = default)
    {
        var occurrence = await db.Occurrences.FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw AppException.NotFound("Ocorrência");
        if (occurrence.Status != OccurrenceStatus.Expected) throw AppException.Conflict("Só ocorrências previstas podem ser editadas.");
        occurrence.AmountCents = Guard.Positive(req.AmountCents, "Valor");
        occurrence.ExpectedOn = req.ExpectedOn;
        occurrence.Overridden = true;
        audit.Record("occurrence.update", nameof(Occurrence), id, req);
        await db.SaveChangesAsync(ct);
        return (await ListAsync(occurrence.ExpectedOn, occurrence.ExpectedOn, null, ct)).Single(o => o.Id == id);
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
