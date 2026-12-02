using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Goals;

public sealed record GoalRequest(string Name, GoalKind Kind, long TargetCents, DateOnly? TargetDate = null, long? PlannedMonthlyCents = null, bool Archived = false);

public sealed record GoalAmountRequest(long AmountCents);

/// <summary>ReservedCents is real money set aside; the plan (monthly contribution) is shown separately.</summary>
public sealed record GoalDto(
    Guid Id, string Name, GoalKind Kind, long TargetCents, DateOnly? TargetDate, long? PlannedMonthlyCents, bool Archived,
    long ReservedCents, decimal Progress, long RemainingCents, long? SuggestedMonthlyCents);

/// <summary>Goals hold real reserved cash; contributions are reservations, never bank expenses.</summary>
public sealed class GoalService(IFinWellDb db, ReservationService reservations, AuditService audit, IClock clock)
{
    public async Task<GoalDto> CreateAsync(GoalRequest req, CancellationToken ct = default)
    {
        var goal = new Goal { Name = Guard.Text(req.Name, "Nome", 120) };
        Apply(goal, req);
        db.Goals.Add(goal);
        var bucket = new ReservationBucket { Kind = BucketKind.Goal, TargetId = goal.Id, Name = goal.Name };
        db.ReservationBuckets.Add(bucket);
        goal.BucketId = bucket.Id;
        audit.Record("goal.create", nameof(Goal), goal.Id, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(goal.Id, ct);
    }

    public async Task<GoalDto> UpdateAsync(Guid id, GoalRequest req, CancellationToken ct = default)
    {
        var goal = await db.Goals.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw AppException.NotFound("Meta");
        goal.Name = Guard.Text(req.Name, "Nome", 120);
        Apply(goal, req);
        audit.Record("goal.update", nameof(Goal), id, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<GoalDto> ContributeAsync(Guid id, GoalAmountRequest req, CancellationToken ct = default)
    {
        await reservations.AllocateAsync(new AllocateRequest(BucketKind.Goal, id, req.AmountCents, clock.Today, "Aporte"), ct);
        return await GetAsync(id, ct);
    }

    public async Task<GoalDto> WithdrawAsync(Guid id, GoalAmountRequest req, CancellationToken ct = default)
    {
        await reservations.ReleaseAsync(new AllocateRequest(BucketKind.Goal, id, req.AmountCents, clock.Today, "Resgate"), ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<GoalDto>> ListAsync(CancellationToken ct = default)
    {
        var goals = await db.Goals.AsNoTracking().OrderBy(g => g.Archived).ThenBy(g => g.TargetDate).ThenBy(g => g.Name).ToListAsync(ct);
        var balances = await ReservationQueries.BalancesAsync(db, goals.Select(g => g.BucketId).ToList(), ct);
        return goals.Select(g => ToDto(g, balances[g.BucketId])).ToList();
    }

    public async Task<GoalDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var goal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw AppException.NotFound("Meta");
        var balance = (await ReservationQueries.BalancesAsync(db, [goal.BucketId], ct))[goal.BucketId];
        return ToDto(goal, balance);
    }

    private GoalDto ToDto(Goal g, long reserved)
    {
        var remaining = Math.Max(0, g.TargetCents - reserved);
        long? suggested = null;
        if (g.TargetDate is { } date && remaining > 0)
        {
            var today = clock.Today;
            var months = Math.Max(1, (date.Year - today.Year) * 12 + date.Month - today.Month);
            suggested = (remaining + months - 1) / months;
        }
        var progress = g.TargetCents > 0 ? Math.Min(1m, (decimal)reserved / g.TargetCents) : 0m;
        return new GoalDto(g.Id, g.Name, g.Kind, g.TargetCents, g.TargetDate, g.PlannedMonthlyCents, g.Archived, reserved,
            Math.Round(progress, 4), remaining, suggested);
    }

    private static void Apply(Goal goal, GoalRequest req)
    {
        goal.Kind = req.Kind;
        goal.TargetCents = Guard.Positive(req.TargetCents, "Valor alvo");
        goal.TargetDate = req.TargetDate;
        goal.PlannedMonthlyCents = req.PlannedMonthlyCents;
        goal.Archived = req.Archived;
    }
}
