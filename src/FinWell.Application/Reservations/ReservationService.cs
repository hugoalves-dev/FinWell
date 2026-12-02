using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Reservations;

public sealed record BucketTarget(BucketKind Kind, Guid TargetId);

public sealed record AllocateRequest(BucketKind Kind, Guid TargetId, long AmountCents, DateOnly? On = null, string? Reason = null);

public sealed record MoveReservationRequest(BucketTarget From, BucketTarget To, long AmountCents, DateOnly? On = null, string? Reason = null);

public sealed record BucketDto(Guid Id, BucketKind Kind, Guid TargetId, string Name, long BalanceCents);

public sealed record ReservationsDto(IReadOnlyList<BucketDto> Buckets, long TotalReservedCents);

/// <summary>
/// Reserved money is a claim on real free cash; it never changes bank balances.
/// FreeCashAfterReservations = free cash − all reserves (each reserve counted once).
/// </summary>
public sealed record FreeCashDto(DateOnly AsOf, long FreeCashCents, long ReservedCents, long FreeCashAfterReservationsCents, bool ReservationAboveCash);

public sealed class ReservationService(IFinWellDb db, AccountService accounts, AuditService audit, IClock clock)
{
    public async Task<ReservationsDto> ListAsync(CancellationToken ct = default)
    {
        var buckets = await db.ReservationBuckets.AsNoTracking().OrderBy(b => b.Kind).ThenBy(b => b.Name).ToListAsync(ct);
        var balances = await ReservationQueries.BalancesAsync(db, buckets.Select(b => b.Id).ToList(), ct);
        var dtos = buckets.Select(b => new BucketDto(b.Id, b.Kind, b.TargetId, b.Name, balances[b.Id])).ToList();
        return new ReservationsDto(dtos, dtos.Sum(b => b.BalanceCents));
    }

    public async Task<FreeCashDto> FreeCashAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var cash = await accounts.CashPositionAsync(asOf, ct);
        var reserved = await TotalReservedAsync(ct);
        return new FreeCashDto(asOf, cash.FreeCashCents, reserved, cash.FreeCashCents - reserved, reserved > cash.FreeCashCents);
    }

    public async Task<long> TotalReservedAsync(CancellationToken ct = default)
    {
        var inflow = await db.ReservationMovements.Where(m => m.ToBucketId != null).SumAsync(m => (long?)m.AmountCents, ct) ?? 0;
        var outflow = await db.ReservationMovements.Where(m => m.FromBucketId != null).SumAsync(m => (long?)m.AmountCents, ct) ?? 0;
        return inflow - outflow;
    }

    public async Task<BucketDto> AllocateAsync(AllocateRequest req, CancellationToken ct = default)
    {
        var amount = Guard.Positive(req.AmountCents, "Valor");
        var bucket = await GetOrCreateBucketAsync(new BucketTarget(req.Kind, req.TargetId), ct);
        Add(null, bucket.Id, amount, MovementKind.Allocate, req.On, req.Reason, null);
        audit.Record("reservation.allocate", nameof(ReservationBucket), bucket.Id, new { amount });
        await db.SaveChangesAsync(ct);
        return await GetAsync(bucket.Id, ct);
    }

    public async Task<BucketDto> ReleaseAsync(AllocateRequest req, CancellationToken ct = default)
    {
        var amount = Guard.Positive(req.AmountCents, "Valor");
        var bucket = await GetOrCreateBucketAsync(new BucketTarget(req.Kind, req.TargetId), ct);
        await EnsureBalanceAsync(bucket, amount, ct);
        Add(bucket.Id, null, amount, MovementKind.Release, req.On, req.Reason, null);
        audit.Record("reservation.release", nameof(ReservationBucket), bucket.Id, new { amount });
        await db.SaveChangesAsync(ct);
        return await GetAsync(bucket.Id, ct);
    }

    /// <summary>Atomically moves reserved money between buckets (e.g. category → statement coverage).</summary>
    public async Task<ReservationsDto> MoveAsync(MoveReservationRequest req, CancellationToken ct = default)
    {
        var amount = Guard.Positive(req.AmountCents, "Valor");
        if (req.From == req.To) throw AppException.Invalid("Origem e destino devem ser diferentes.");
        var from = await GetOrCreateBucketAsync(req.From, ct);
        var to = await GetOrCreateBucketAsync(req.To, ct);
        await EnsureBalanceAsync(from, amount, ct);
        Add(from.Id, to.Id, amount, MovementKind.Move, req.On, req.Reason, null);
        audit.Record("reservation.move", nameof(ReservationBucket), from.Id, new { amount, to = to.Id });
        await db.SaveChangesAsync(ct);
        return await ListAsync(ct);
    }

    /// <summary>Moves up to <paramref name="maxAmount"/> (bounded by the source balance) without saving. Returns the amount moved.</summary>
    public async Task<long> MoveAvailableAsync(BucketTarget from, BucketTarget to, long maxAmount, DateOnly on, string reason, Guid? relatedId, CancellationToken ct)
    {
        var source = await FindBucketAsync(from, ct);
        if (source is null || maxAmount <= 0) return 0;
        var amount = Math.Min(maxAmount, await BalanceAsync(source.Id, ct));
        if (amount <= 0) return 0;
        var target = await GetOrCreateBucketAsync(to, ct);
        Add(source.Id, target.Id, amount, MovementKind.Move, on, reason, relatedId);
        return amount;
    }

    /// <summary>Consumes up to <paramref name="maxAmount"/> of a reserve because the money was actually spent. Does not save.</summary>
    public async Task<long> ConsumeAvailableAsync(BucketTarget target, long maxAmount, DateOnly on, string reason, Guid? relatedId, CancellationToken ct)
    {
        var bucket = await FindBucketAsync(target, ct);
        if (bucket is null || maxAmount <= 0) return 0;
        var amount = Math.Min(maxAmount, await BalanceAsync(bucket.Id, ct));
        if (amount <= 0) return 0;
        Add(bucket.Id, null, amount, MovementKind.Consume, on, reason, relatedId);
        return amount;
    }

    public async Task<ReservationBucket> GetOrCreateBucketAsync(BucketTarget target, CancellationToken ct)
    {
        var existing = await FindBucketAsync(target, ct);
        if (existing is not null) return existing;
        var name = target.Kind switch
        {
            BucketKind.Category => (await db.Categories.FirstOrDefaultAsync(c => c.Id == target.TargetId, ct) ?? throw AppException.NotFound("Categoria")).Name,
            BucketKind.Goal => (await db.Goals.FirstOrDefaultAsync(g => g.Id == target.TargetId, ct) ?? throw AppException.NotFound("Meta")).Name,
            BucketKind.Statement => await StatementNameAsync(target.TargetId, ct),
            _ => throw AppException.Invalid("Tipo de reserva inválido."),
        };
        var bucket = new ReservationBucket { Kind = target.Kind, TargetId = target.TargetId, Name = name };
        db.ReservationBuckets.Add(bucket);
        return bucket;
    }

    private async Task<string> StatementNameAsync(Guid statementId, CancellationToken ct)
    {
        var row = await (from s in db.Statements
                         join c in db.CreditCards on s.CardId equals c.Id
                         where s.Id == statementId
                         select new { c.Name, s.Month }).FirstOrDefaultAsync(ct)
            ?? (db.Statements.Local.FirstOrDefault(s => s.Id == statementId) is { } local
                ? new { Name = (await db.CreditCards.FirstAsync(c => c.Id == local.CardId, ct)).Name, local.Month }
                : throw AppException.NotFound("Fatura"));
        return $"Fatura {row.Name} {Domain.YearMonth.From(row.Month)}";
    }

    private async Task<ReservationBucket?> FindBucketAsync(BucketTarget target, CancellationToken ct) =>
        db.ReservationBuckets.Local.FirstOrDefault(b => b.Kind == target.Kind && b.TargetId == target.TargetId)
        ?? await db.ReservationBuckets.FirstOrDefaultAsync(b => b.Kind == target.Kind && b.TargetId == target.TargetId, ct);

    private async Task<long> BalanceAsync(Guid bucketId, CancellationToken ct)
    {
        var persisted = (await ReservationQueries.BalancesAsync(db, [bucketId], ct))[bucketId];
        var pending = db.ReservationMovements.Local
            .Where(m => db.ReservationMovements.Entry(m).State == EntityState.Added)
            .Sum(m => (m.ToBucketId == bucketId ? m.AmountCents : 0) - (m.FromBucketId == bucketId ? m.AmountCents : 0));
        return persisted + pending;
    }

    private async Task EnsureBalanceAsync(ReservationBucket bucket, long amount, CancellationToken ct)
    {
        var balance = await BalanceAsync(bucket.Id, ct);
        if (amount > balance) throw AppException.Invalid($"Reserva insuficiente em '{bucket.Name}'.");
    }

    private void Add(Guid? from, Guid? to, long amount, MovementKind kind, DateOnly? on, string? reason, Guid? relatedId) =>
        db.ReservationMovements.Add(new ReservationMovement
        {
            FromBucketId = from,
            ToBucketId = to,
            AmountCents = amount,
            Kind = kind,
            On = on ?? clock.Today,
            Reason = reason,
            RelatedId = relatedId,
        });

    private async Task<BucketDto> GetAsync(Guid bucketId, CancellationToken ct)
    {
        var b = await db.ReservationBuckets.AsNoTracking().FirstAsync(x => x.Id == bucketId, ct);
        return new BucketDto(b.Id, b.Kind, b.TargetId, b.Name, await BalanceAsync(b.Id, ct));
    }
}
