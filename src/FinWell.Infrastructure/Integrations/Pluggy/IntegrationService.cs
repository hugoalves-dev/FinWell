using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Infrastructure.Integrations.Pluggy;

public sealed record CreateConnectionRequest(string ItemId, Dictionary<string, Guid> AccountMap);

public sealed record ConnectionDto(Guid Id, string Provider, string ExternalItemId, ConnectionStatus Status, DateTimeOffset? LastSyncAt, string? LastError, IReadOnlyDictionary<string, Guid> AccountMap, int PendingReview);

public sealed record IntegrationsDto(bool PluggyConfigured, IReadOnlyList<ConnectionDto> Connections, int InboxBacklog, int DeadLetters);

/// <summary>User-consented bank connections (Pluggy). Consent happens in the provider widget; we store only ids.</summary>
public sealed class IntegrationService(IFinWellDb db, IPluggyClient client, PluggyOptions options, AuditService audit, IClock clock)
{
    public async Task<IntegrationsDto> ListAsync(CancellationToken ct = default)
    {
        var connections = await db.ExternalConnections.AsNoTracking().OrderBy(c => c.CreatedAt).ToListAsync(ct);
        var pending = await db.ExternalRecords.AsNoTracking().Where(r => r.Status == ExternalRecordStatus.PendingReview && r.ConnectionId != null)
            .GroupBy(r => r.ConnectionId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var backlog = await db.InboxMessages.CountAsync(m => m.ProcessedAt == null && !m.DeadLetter, ct);
        var dead = await db.InboxMessages.CountAsync(m => m.DeadLetter, ct);
        return new IntegrationsDto(options.IsConfigured,
            connections.Select(c => ToDto(c, pending.GetValueOrDefault(c.Id))).ToList(), backlog, dead);
    }

    public async Task<string> ConnectTokenAsync(string? itemId, CancellationToken ct = default)
    {
        if (!options.IsConfigured) throw AppException.Invalid("Integração Pluggy não configurada no servidor.");
        return await client.CreateConnectTokenAsync(itemId, ct);
    }

    public async Task<ConnectionDto> CreateAsync(CreateConnectionRequest req, CancellationToken ct = default)
    {
        var itemId = Guard.Text(req.ItemId, "Item", 100);
        if (req.AccountMap.Count == 0) throw AppException.Invalid("Selecione ao menos uma conta.");
        var ids = req.AccountMap.Values.ToList();
        if (await db.Accounts.CountAsync(a => ids.Contains(a.Id), ct) != ids.Distinct().Count()) throw AppException.NotFound("Conta");
        var connection = new ExternalConnection
        {
            Provider = PluggyInboxProcessor.Provider,
            ExternalItemId = itemId,
            Status = ConnectionStatus.Active,
            AccountMapJson = JsonSerializer.Serialize(req.AccountMap),
        };
        db.ExternalConnections.Add(connection);
        audit.Record("integration.connect", nameof(ExternalConnection), connection.Id, new { provider = connection.Provider, accounts = ids.Count });
        await db.SaveChangesAsync(ct);
        await EnqueueSyncAsync(connection.Id, ct);
        return ToDto(connection, 0);
    }

    /// <summary>Queues a manual sync through the same inbox used by webhooks.</summary>
    public async Task EnqueueSyncAsync(Guid connectionId, CancellationToken ct = default)
    {
        var connection = await db.ExternalConnections.FirstOrDefaultAsync(c => c.Id == connectionId, ct) ?? throw AppException.NotFound("Conexão");
        if (connection.Status == ConnectionStatus.Revoked) throw AppException.Invalid("Conexão revogada.");
        db.InboxMessages.Add(new InboxMessage
        {
            Provider = connection.Provider,
            EventId = $"manual:{Guid.NewGuid():N}",
            PayloadJson = JsonSerializer.Serialize(new { @event = "manual/sync", itemId = connection.ExternalItemId }),
            ReceivedAt = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task RevokeAsync(Guid connectionId, CancellationToken ct = default)
    {
        var connection = await db.ExternalConnections.FirstOrDefaultAsync(c => c.Id == connectionId, ct) ?? throw AppException.NotFound("Conexão");
        if (options.IsConfigured) await client.DeleteItemAsync(connection.ExternalItemId, ct);
        connection.Status = ConnectionStatus.Revoked;
        audit.Record("integration.revoke", nameof(ExternalConnection), connection.Id);
        await db.SaveChangesAsync(ct);
    }

    private static ConnectionDto ToDto(ExternalConnection c, int pending) => new(
        c.Id, c.Provider, c.ExternalItemId, c.Status, c.LastSyncAt, c.LastError,
        JsonSerializer.Deserialize<Dictionary<string, Guid>>(c.AccountMapJson) ?? [], pending);
}
