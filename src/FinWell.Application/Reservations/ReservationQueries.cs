using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Reservations;

public static class ReservationQueries
{
    /// <summary>Balance of each bucket = money moved in − money moved out (allocation, moves, releases, consumption).</summary>
    public static async Task<Dictionary<Guid, long>> BalancesAsync(IFinWellDb db, IReadOnlyCollection<Guid> bucketIds, CancellationToken ct)
    {
        var inflow = await db.ReservationMovements.Where(m => m.ToBucketId != null && bucketIds.Contains(m.ToBucketId.Value))
            .GroupBy(m => m.ToBucketId!.Value).Select(g => new { g.Key, Sum = g.Sum(m => m.AmountCents) }).ToListAsync(ct);
        var outflow = await db.ReservationMovements.Where(m => m.FromBucketId != null && bucketIds.Contains(m.FromBucketId.Value))
            .GroupBy(m => m.FromBucketId!.Value).Select(g => new { g.Key, Sum = g.Sum(m => m.AmountCents) }).ToListAsync(ct);
        var result = bucketIds.Distinct().ToDictionary(id => id, _ => 0L);
        foreach (var r in inflow) result[r.Key] += r.Sum;
        foreach (var r in outflow) result[r.Key] -= r.Sum;
        return result;
    }

    /// <summary>Reserved balance per target (category, goal or statement) of a bucket kind.</summary>
    public static async Task<Dictionary<Guid, long>> BalancesByTargetAsync(IFinWellDb db, BucketKind kind, IReadOnlyCollection<Guid>? targetIds, CancellationToken ct)
    {
        var buckets = await db.ReservationBuckets.AsNoTracking()
            .Where(b => b.Kind == kind && (targetIds == null || targetIds.Contains(b.TargetId)))
            .Select(b => new { b.Id, b.TargetId }).ToListAsync(ct);
        var balances = await BalancesAsync(db, buckets.Select(b => b.Id).ToList(), ct);
        return buckets.ToDictionary(b => b.TargetId, b => balances[b.Id]);
    }
}
