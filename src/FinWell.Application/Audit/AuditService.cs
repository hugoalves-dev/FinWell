using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Model;

namespace FinWell.Application.Audit;

/// <summary>Adds append-only audit events to the current unit of work.</summary>
public sealed class AuditService(IFinWellDb db, RequestContext request)
{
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
