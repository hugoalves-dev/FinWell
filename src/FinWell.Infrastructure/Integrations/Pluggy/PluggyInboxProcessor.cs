using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Infrastructure.Jobs;
using FinWell.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinWell.Infrastructure.Integrations.Pluggy;

/// <summary>
/// Processes webhook events from the inbox: fetches official data through the authenticated API, normalizes it
/// into external records awaiting review. Idempotent by (source, account, external id); never posts to the ledger.
/// </summary>
public sealed class PluggyInboxProcessor(IServiceScopeFactory scopes, IPluggyClient client, PluggyOptions options, IClock clock, ILogger<PluggyInboxProcessor> logger) : IGlobalJob
{
    public const string Provider = "pluggy";
    private const int MaxAttempts = 8;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    public string Name => "pluggy-inbox";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        for (var i = 0; i < 50; i++)
        {
            var message = await LeaseNextAsync(ct);
            if (message is null) return;
            await ProcessAsync(message, ct);
        }
    }

    private async Task<InboxMessage?> LeaseNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinWellDbContext>();
        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = await db.InboxMessages
            .FromSql($"""
                SELECT * FROM "InboxMessages"
                WHERE "Provider" = {Provider} AND "ProcessedAt" IS NULL AND NOT "DeadLetter"
                  AND ("LockedUntil" IS NULL OR "LockedUntil" < {now})
                ORDER BY "ReceivedAt" LIMIT 1 FOR UPDATE SKIP LOCKED
                """)
            .FirstOrDefaultAsync(ct);
        if (message is null) return null;
        message.LockedUntil = now + Lease;
        message.Attempts++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return message;
    }

    private async Task ProcessAsync(InboxMessage message, CancellationToken ct)
    {
        string? error = null;
        try
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            var itemId = payload.RootElement.TryGetProperty("itemId", out var item) ? item.GetString() : null;
            if (itemId is not null) await SyncItemAsync(itemId, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            error = e.GetType().Name;
            logger.LogWarning(e, "Pluggy inbox message {Id} failed (attempt {Attempt})", message.Id, message.Attempts);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinWellDbContext>();
        var row = await db.InboxMessages.FirstAsync(m => m.Id == message.Id, ct);
        row.LastError = error;
        if (error is null) row.ProcessedAt = clock.UtcNow;
        else
        {
            row.DeadLetter = row.Attempts >= MaxAttempts;
            // Exponential backoff through the lease.
            row.LockedUntil = clock.UtcNow + TimeSpan.FromMinutes(Math.Pow(2, Math.Min(row.Attempts, 10)));
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SyncItemAsync(string itemId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinWellDbContext>();
        var connection = await db.ExternalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Provider == Provider && c.ExternalItemId == itemId && c.Status != ConnectionStatus.Revoked, ct);
        if (connection is null) return; // Unknown or revoked item: nothing to do (webhooks are untrusted input).
        scope.ServiceProvider.GetRequiredService<RequestContext>().Set(connection.WorkspaceId, "job:pluggy", Channel.Job);

        var map = JsonSerializer.Deserialize<Dictionary<string, Guid>>(connection.AccountMapJson) ?? [];
        var since = connection.LastSyncAt is { } last
            ? DateOnly.FromDateTime(last.UtcDateTime).AddDays(-options.ResyncDays)
            : clock.Today.AddDays(-90);
        try
        {
            foreach (var (providerAccount, localAccount) in map)
            {
                var existing = (await db.ExternalRecords.Where(r => r.Source == Provider && r.AccountId == localAccount)
                    .Select(r => r.ExternalId).ToListAsync(ct)).ToHashSet();
                foreach (var t in await client.ListTransactionsAsync(providerAccount, since, ct))
                {
                    if (!existing.Add(t.Id)) continue;
                    db.ExternalRecords.Add(new ExternalRecord
                    {
                        Source = Provider,
                        ConnectionId = connection.Id,
                        AccountId = localAccount,
                        ExternalId = t.Id,
                        PostedOn = t.Date,
                        AmountCents = decimal.ToInt64(Math.Round(t.Amount * 100m, MidpointRounding.AwayFromZero)),
                        Description = t.Description.Length > 300 ? t.Description[..300] : t.Description,
                        Status = ExternalRecordStatus.PendingReview,
                        InstallmentNumber = t.InstallmentNumber,
                        InstallmentCount = t.TotalInstallments,
                    });
                }
            }
            connection.Status = ConnectionStatus.Active;
            connection.LastError = null;
            connection.LastSyncAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            var row = await db.ExternalConnections.IgnoreQueryFilters().FirstAsync(c => c.Id == connection.Id, ct);
            row.Status = ConnectionStatus.Error;
            row.LastError = e.GetType().Name;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
