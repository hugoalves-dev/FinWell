using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Audit;

public sealed record AuditEntryDto(DateTimeOffset At, string Actor, string Operation, string EntityType, Guid? EntityId);

/// <summary>Adds append-only audit events to the current unit of work and lists recent ones.</summary>
public sealed class AuditService(IFinWellDb db, RequestContext request)
{
    /// <summary>Latest audit entries (metadata only; payloads stay in the database).</summary>
    public async Task<IReadOnlyList<AuditEntryDto>> ListAsync(int take, CancellationToken ct = default) =>
        await db.AuditEvents.AsNoTracking().OrderByDescending(a => a.CreatedAt).Take(Math.Clamp(take, 1, 200))
            .Select(a => new AuditEntryDto(a.CreatedAt, a.Actor, a.Operation, a.EntityType, a.EntityId)).ToListAsync(ct);

    public void Record(string operation, string entityType, Guid? entityId, object? data = null) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Actor = $"{request.Channel.ToString().ToLowerInvariant()}:{request.Actor}",
            Operation = operation,
            EntityType = entityType,
            EntityId = entityId,
            DataJson = data is null ? null : JsonSerializer.Serialize(data, JsonDefaults.Options),
        });
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}
